using System.Globalization;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// One search (<c>GET /api/search</c>). <see cref="Layer"/> and <see cref="Group"/> narrow the answer to one layer (of one
/// group) for "Daha fazla göster"; <see cref="Skip"/> and <see cref="Take"/> page it.
/// </summary>
internal sealed record SearchRequest(
    string? Query,
    Guid? BranchId = null,
    Guid? CategoryId = null,
    Guid? BrandId = null,
    IReadOnlyList<string>? Classes = null,
    decimal? Bore = null,
    decimal? Outer = null,
    decimal? Width = null,
    SearchLayer? Layer = null,
    int? Group = null,
    int Skip = 0,
    int Take = SearchEngine.DefaultTake);

/// <summary>What the caller may see: stock (<c>Inventory.Stock.View</c>) and prices (<c>Inventory.Price.View</c>).</summary>
internal sealed record SearchViewer(bool StockVisible, bool PriceVisible);

/// <summary>
/// The layered search of issue 08 over the in-memory index. The candidates are found and ordered by everything but
/// stock under the index's read lock (no I/O there), at most <see cref="MaxCandidates"/> per layer; then the stock of
/// every candidate is read with one call, and each layer is ordered with the stock tier first and paged.
/// <list type="number">
/// <item>Identifiers: barcode, internal code, alternative code; the card's own reading follows as its group.</item>
/// <item>The text read by <see cref="QueryReader"/>: per reading, the layers Exact, Conditional, SameBaseWithQuery,
/// SameBaseOther and SameSize; belt codes read in each length type.</item>
/// <item>A size (<see cref="SizeQueryParser"/>): bearing and belt size groups, which stand in for the text search when
/// they find cards.</item>
/// <item>The text group: the text inside full codes, internal codes, names and alternative codes (at most 50).</item>
/// </list>
/// Order inside a layer: stock tier (in stock at the chosen location, elsewhere, none), active first, the brand written
/// first, the layer's own rule, the full code, the internal code.
/// </summary>
internal static class SearchEngine
{
    public const int MaxCandidates = 1000;
    public const int DefaultTake = 30;
    public const int MaxTake = 200;
    /// <summary>Up to this many candidates their stock levels are read in one call; past it, the products in stock are asked.</summary>
    public const int StockBatch = 2 * MaxCandidates;
    public const int MinLength = 2;
    public const int MaxLength = 100;

    public const string TooShort = "En az iki karakter yazın.";
    public const string NoSizes = "Bu ana kodun ölçüsü girilmemiş.";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    private static readonly IReadOnlyDictionary<Guid, ProductStockLevels> NoLevels = new Dictionary<Guid, ProductStockLevels>();

    /// <summary>
    /// The search over an index (the unit tests hand one over without a lock). The text is read by
    /// <see cref="QueryReader"/> outside the index's lock, on the dictionary snapshot of the moment, so a long parse
    /// never holds a writer (and every search queued behind it) back (review 08 I1); the candidates are then found under
    /// one short read.
    /// </summary>
    internal static async Task<SearchResponse> SearchAsync(
        SearchRequest request,
        SearchViewer viewer,
        ISearchIndexReader index,
        IStockAvailability stock,
        CancellationToken cancellationToken)
    {
        var started = System.Diagnostics.Stopwatch.StartNew();
        var reading = index.Read(data => Prepare(data, request)) is { } prepared
            ? QueryReader.Read(prepared.Text, prepared.Contexts, prepared.Dictionary, (category, canonical) => index.Read(d => Owns(d, category, canonical)))
            : null;
        var plan = index.Read(data => Plan(data, request, reading));

        // The stock tier orders each layer before it is cut, so a card in stock is never out of paging's reach (review 08
        // I2): the levels of every candidate in one call, or, past that, which products are in stock at all.
        IReadOnlyDictionary<Guid, ProductStockLevels> levels = NoLevels;
        Func<Guid, int> tier = _ => 2;
        StockedProducts? stocked = null;
        var ids = plan.CandidateIds(request);
        if (viewer.StockVisible && ids.Count > 0)
        {
            if (ids.Count <= StockBatch)
            {
                var all = levels = await stock.GetAsync(ids, cancellationToken);
                tier = id => Tier(id, all, request.BranchId);
            }
            else
            {
                var found = stocked = await stock.GetStockedAsync(request.BranchId, cancellationToken);
                tier = id => Tier(id, found, request.BranchId);
            }
        }

        var pages = Pages(plan, request, tier);
        if (stocked is not null)
        {
            var shown = pages.SelectMany(g => g.Layers).SelectMany(l => l.Page).Concat(plan.Resolved).Select(c => c.Card.Id).Distinct().ToList();
            levels = shown.Count > 0 ? await stock.GetAsync(shown, cancellationToken) : NoLevels;
        }

        return Finish(plan, pages, viewer, levels, started.ElapsedMilliseconds);
    }

    /// <summary>What <see cref="QueryReader"/> needs, taken under the lock: null when the text is not read (too short, an identifier).</summary>
    private static ReadingInput? Prepare(SearchIndexData data, SearchRequest request)
    {
        var (text, typed) = Texts(request);
        if (text.Length < MinLength || IsIdentifier(data, text) || SizeQueryParser.Parse(text) is not null)
        {
            return null;
        }

        return new ReadingInput(typed, Contexts(data, request.CategoryId), data.Dictionary);
    }

    /// <summary>
    /// The text trimmed (identifiers, sizes, the text group) and the text as typed, blanks in front taken off: a blank at
    /// the end ends the token being typed, so the reader must see it (review 08 M2).
    /// </summary>
    private static (string Text, string Typed) Texts(SearchRequest request)
    {
        var typed = (request.Query ?? string.Empty).TrimStart();
        if (typed.Length > MaxLength)
        {
            typed = typed[..MaxLength];
        }

        return (typed.TrimEnd(), typed);
    }

    /// <summary>Finds and pre-orders the candidates; runs under the index's read lock. <paramref name="read"/> is the text as read outside it.</summary>
    internal static SearchPlan Plan(SearchIndexData data, SearchRequest request, QueryRead? read = null)
    {
        var plan = new SearchPlan(data);
        var (text, typed) = Texts(request);
        plan.Query = text;
        var filter = new CandidateFilter(data, request);
        var hasSizeFilter = request.Bore is not null || request.Outer is not null || request.Width is not null;
        if (text.Length == 0)
        {
            if (hasSizeFilter || request.CategoryId is not null || request.BrandId is not null)
            {
                plan.Kind = SearchKind.Filter;
                plan.Groups.Add(new GroupPlan(null, [Layer(hasSizeFilter ?SearchLayer.Dimension : SearchLayer.Filter, FilterCandidates(data, request, filter))]));
            }

            return plan.Done(request);
        }

        if (text.Length < MinLength)
        {
            plan.Notices.Add(TooShort);
            return plan;
        }

        if (Identify(data, text, filter, plan))
        {
            plan.Kind = SearchKind.Identifier;
            return plan.Done(request);
        }

        // A size (20x47x14) is not read as a code: it would read as base code 20 with an unknown affix (review 08 M1).
        var size = SizeQueryParser.Parse(text);
        read = size is not null
            ? new QueryRead(null, null, text, [], [])
            : read ?? QueryReader.Read(typed, Contexts(data, request.CategoryId), data.Dictionary, (category, canonical) => Owns(data, category, canonical));
        plan.PreferredBrand = read.BrandId;
        plan.Notices.AddRange(read.Notices);
        plan.NormalizedText = CodeNormalizer.Normalize(read.Text);

        var order = 0;
        foreach (var reading in read.Readings)
        {
            foreach (var spec in Specs(reading))
            {
                plan.Groups.Add(ReadingGroup(data, spec, filter, plan, order++));
            }
        }

        // No reading is a text search (a brand alone too), even when no group finds a card (review 08 N1).
        plan.Kind = read.Readings.Any(r => r.Belt is not null) ? SearchKind.Belt : read.Readings.Count > 0 ? SearchKind.Designation : SearchKind.Text;

        var sizeFound = false;
        if (size is not null)
        {
            var sizeGroups = SizeGroups(data, size, filter);
            if (sizeGroups.Any(g => g.Layers[0].All.Count > 0))
            {
                sizeFound = true;
                plan.Kind = SearchKind.Size;
                plan.Groups.AddRange(sizeGroups.Where(g => g.Layers[0].All.Count > 0));
            }
        }

        if (!sizeFound)
        {
            var taken = plan.Groups.SelectMany(g => g.Layers).SelectMany(l => l.All).Select(c => c.Card.Id).ToHashSet();
            var textGroup = TextGroup(data, text, read, filter, taken);
            if (textGroup.Layers[0].All.Count > 0)
            {
                plan.Groups.Add(textGroup);
            }
        }

        return plan.Done(request);
    }

    /// <summary>The page of each layer asked for, ordered with the stock tier first; runs outside the lock.</summary>
    internal static List<GroupPage> Pages(SearchPlan plan, SearchRequest request, Func<Guid, int> tier)
    {
        var take = Math.Clamp(request.Take <= 0 ? DefaultTake : request.Take, 1, MaxTake);
        var skip = Math.Max(0, request.Skip);
        var order = new CandidateOrder(plan.PreferredBrand, c => tier(c.Card.Id));
        var groups = new List<GroupPage>();
        foreach (var (group, layers) in plan.Wanted(request))
        {
            groups.Add(new GroupPage(group, [.. layers.Select(layer =>
            {
                var reach = Math.Min(layer.Kept, skip + take);
                var first = LayerPlan.First(layer.Matched, reach, order);
                return new LayerPage(layer, [.. first.Skip(skip).Take(take)]);
            })]));
        }

        return groups;
    }

    /// <summary>The answer: each page's cards with their stock (the caller's view) and prices (when the caller may see them).</summary>
    internal static SearchResponse Finish(
        SearchPlan plan, IReadOnlyList<GroupPage> pages, SearchViewer viewer, IReadOnlyDictionary<Guid, ProductStockLevels> levels, long elapsedMs)
    {
        var groups = pages.Select(g => new SearchGroup(
            g.Group.Reading,
            [.. g.Layers.Select(l => new SearchLayerResult(
                l.Layer.Layer, l.Layer.Total, l.Layer.Truncated, [.. l.Page.Select(c => Card(plan, c, viewer, levels))], l.Layer.Kept))])).ToList();
        var resolved = plan.ResolvedBy is { } by
            ? new SearchResolved(by, [.. plan.Resolved.Select(c => Card(plan, c, viewer, levels))])
            : null;
        return new SearchResponse(
            plan.Query, plan.Kind, resolved, groups, plan.ClassFacets, plan.BrandFacets, [.. plan.Notices.Distinct()], viewer.StockVisible, elapsedMs);
    }

    /// <summary>The tier of a product from the products in stock (a search with more candidates than one levels call reads).</summary>
    internal static int Tier(Guid id, StockedProducts stocked, Guid? branchId) =>
        branchId is not null && stocked.Here.Contains(id) ? 0
        : stocked.Anywhere.Contains(id) ? (branchId is null ? 0 : 1)
        : 2;

    /// <summary>0: in stock at the chosen location; 1: in stock at another location the caller sees; 2: none (or no location chosen and none anywhere).</summary>
    internal static int Tier(Guid id, IReadOnlyDictionary<Guid, ProductStockLevels> levels, Guid? branchId)
    {
        if (!levels.TryGetValue(id, out var level))
        {
            return 2;
        }

        if (branchId is { } branch && level.Branches.Any(b => b.BranchId == branch && b.Available > 0))
        {
            return 0;
        }

        return level.Branches.Any(b => b.Available > 0) ? (branchId is null ? 0 : 1) : 2;
    }

    private static SearchCard Card(SearchPlan plan, Candidate candidate, SearchViewer viewer, IReadOnlyDictionary<Guid, ProductStockLevels> levels)
    {
        var card = candidate.Card;
        SearchStock? stock = null;
        if (viewer.StockVisible && levels.TryGetValue(card.Id, out var level))
        {
            stock = new SearchStock([.. level.Branches.Select(b => new SearchBranchStock(
                b.BranchId, b.Available, b.Incoming, b.Reserved, b.Outgoing, b.InTransit, b.Damaged,
                [.. b.AvailableByCondition.Select(c => new SearchConditionQuantity(c.ConditionId, c.Name, c.Priority, c.Quantity))])
            {
                Allocated = b.Allocated,
            })]);
        }

        return new SearchCard(
            card.Id,
            card.InternalCode,
            card.Designation,
            card.Name,
            card.BrandId,
            plan.Brands.GetValueOrDefault(card.BrandId)?.Name ?? string.Empty,
            card.CategoryId,
            plan.Categories.GetValueOrDefault(card.CategoryId)?.Name ?? string.Empty,
            candidate.BaseCode,
            plan.Units.GetValueOrDefault(card.UnitId) ?? string.Empty,
            card.IsActive,
            card.ParseStatus,
            card.Classes,
            candidate.Reason,
            candidate.Match,
            candidate.Tentative,
            plan.NormalizedText is { Length: > 0 } written && card.NormalizedDesignation == written,
            viewer.PriceVisible ? card.ListPrice : null,
            viewer.PriceVisible ? card.Currency : null,
            stock);
    }

    /// <summary>A barcode, an internal code, an alternative code: the first kind that names a card wins.</summary>
    private static bool IsIdentifier(SearchIndexData data, string text) => Identified(data, text) is not null;

    /// <summary>The cards a barcode, an internal code or an alternative code names; null when none does.</summary>
    private static (List<CardRow> Cards, SearchMatch By)? Identified(SearchIndexData data, string text)
    {
        if (data.ByBarcode(IdentifierKeys.Barcode(text)) is { } barcode && data.Card(barcode) is { } byBarcode)
        {
            return ([byBarcode], SearchMatch.Barcode);
        }

        if (data.ByInternalCode(IdentifierKeys.InternalCode(text)) is { } internalId && data.Card(internalId) is { } byInternal)
        {
            return ([byInternal], SearchMatch.InternalCode);
        }

        if (AltCodeCards(data, text) is { Count: > 0 } alt)
        {
            return ([.. alt.Select(data.Card).OfType<CardRow>().OrderBy(c => c.InternalCode, StringComparer.Ordinal)], SearchMatch.AltCode);
        }

        return null;
    }

    /// <summary>
    /// The cards an alternative code names, unless the text is also a card's full code: a supplier or OEM code is often
    /// another brand's designation, and the code as written is then read (review 08 M4).
    /// </summary>
    internal static IReadOnlyCollection<Guid> AltCodeCards(SearchIndexData data, string text)
    {
        var alt = data.ByAltCode(IdentifierKeys.AltCode(text));
        return alt.Count > 0 && data.ByDesignation(CodeNormalizer.Normalize(text)).Count == 0 ? alt : [];
    }

    private static bool Identify(SearchIndexData data, string text, CandidateFilter filter, SearchPlan plan)
    {
        if (Identified(data, text) is not var (cards, by))
        {
            return false;
        }

        plan.ResolvedBy = by;
        // The category chosen narrows the cards named too, as it does their groups (review 08 N5).
        plan.Resolved.AddRange(cards.Where(filter.Category).Select(c => new Candidate(c, by, null, BaseCodeOf(data, c))));
        var order = 0;
        foreach (var anchor in cards.DistinctBy(c => (c.RootId, c.EquivalenceKey ?? c.Id.ToString(), c.EquivalenceBase)))
        {
            foreach (var spec in AnchorSpecs(data, anchor))
            {
                plan.Groups.Add(ReadingGroup(data, spec, filter, plan, order++));
            }
        }

        return true;
    }

    /// <summary>
    /// The readings of a card an identifier named: its own key, or, for a Belirsiz card whose full code reads two ways,
    /// one labelled reading per way, as typing the code gives (review 08 M5).
    /// </summary>
    private static IEnumerable<ReadingSpec> AnchorSpecs(SearchIndexData data, CardRow anchor)
    {
        var root = anchor.RootId ?? anchor.CategoryId;
        if (anchor is { ParseStatus: ParseStatus.Ambiguous, TentativeKeys.Count: > 0 }
            && DesignationParser.ParseReadings(anchor.Designation, anchor.CategoryId, anchor.BrandId, data.Dictionary).Readings is { } cuts
            && cuts.Where(r => r is { Status: ParseStatus.Parsed, Key: not null, CanonicalBase: not null }).ToList() is { Count: > 0 } parsed)
        {
            foreach (var cut in parsed)
            {
                IReadOnlyList<string> classes = EquivalenceKeyBuilder.TryRead(cut.Key!, out _, out var keyClasses) ? keyClasses : [];
                yield return new ReadingSpec(
                    parsed.Count > 1 ? cut.Label : null, root, anchor.CategoryId, cut.BaseCode, cut.CanonicalBase, [cut.Key!], classes,
                    ParseStatus.Parsed, false, anchor);
            }

            yield break;
        }

        yield return new ReadingSpec(
            null,
            root,
            anchor.CategoryId,
            anchor.EquivalenceBase ?? string.Empty,
            anchor.EquivalenceBase,
            anchor is { ParseStatus: ParseStatus.Parsed, EquivalenceKey: { } key } ? [key] : [],
            anchor.Classes,
            anchor.ParseStatus,
            false,
            anchor);
    }

    /// <summary>
    /// The automatic categories that have cards, and every belt category: where the text is read; with a category chosen,
    /// only those of its tree.
    /// </summary>
    private static List<Guid> Contexts(SearchIndexData data, Guid? chosen)
    {
        var dictionary = data.Dictionary;
        var root = chosen is { } category ? dictionary.Root(category) ?? category : (Guid?)null;
        return
        [
            .. data.Categories.Values
                .Where(c => dictionary.Category(c.Id) is not null && !dictionary.IsManual(c.Id)
                    && (c.Scheme == CodeScheme.Belt || data.HasCards(c.Id))
                    && (root is null || dictionary.Root(c.Id) == root))
                .OrderBy(c => dictionary.Chain(c.Id).Count)
                .ThenBy(c => c.Name, StringComparer.Ordinal)
                .Select(c => c.Id),
        ];
    }

    private static bool Owns(SearchIndexData data, Guid category, string canonical) =>
        data.Dictionary.Root(category) is { } root && data.ByBase(root, canonical).Any(id => data.Card(id)?.CategoryId == category);

    /// <summary>A reading as one or more groups: a belt code typed without a length type reads in each type.</summary>
    private static IEnumerable<ReadingSpec> Specs(QueryReading reading)
    {
        if (reading.Belt is { } belt)
        {
            var classes = reading.Keys.Count > 0 && EquivalenceKeyBuilder.TryRead(reading.Keys[0], out _, out var keyClasses) ? keyClasses : [];
            foreach (var option in BeltReadings.For(belt))
            {
                yield return new ReadingSpec(
                    option.Label, reading.RootCategoryId, reading.CategoryId, option.CanonicalCode, option.CanonicalCode,
                    [EquivalenceKeyBuilder.Build(option.CanonicalCode, classes)], classes, ParseStatus.Parsed, true, null);
            }

            yield break;
        }

        IReadOnlyList<string> readingClasses = reading.Keys.Count == 1 && EquivalenceKeyBuilder.TryRead(reading.Keys[0], out _, out var single)
            ? single
            : reading.Keys.Count > 1
                ? [.. reading.Keys.Select(k => EquivalenceKeyBuilder.TryRead(k, out _, out var c) ? c : []).Aggregate((a, b) => [.. a.Intersect(b, StringComparer.Ordinal)])]
                : [.. reading.Affixes.Where(a => a.Entry is not null).SelectMany(a => a.Entry!.KeyClasses).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        yield return new ReadingSpec(
            reading.Label, reading.RootCategoryId, reading.CategoryId, reading.BaseCode, reading.CanonicalBase, reading.Keys, readingClasses,
            reading.Status, false, null);
    }

    private static GroupPlan ReadingGroup(SearchIndexData data, ReadingSpec spec, CandidateFilter filter, SearchPlan plan, int order)
    {
        var root = spec.Root;
        var dictionary = data.Dictionary;
        var taken = new HashSet<Guid>();
        if (spec.Anchor is { } anchorCard)
        {
            taken.Add(anchorCard.Id);
        }

        var not = new HashSet<Guid>();
        var exact = new List<Candidate>();
        var conditional = new List<Candidate>();
        var anchor = spec.Anchor;
        var manual = anchor is not null && dictionary.Category(anchor.CategoryId) is not null && dictionary.IsManual(anchor.CategoryId);

        if (anchor is not null)
        {
            foreach (var (other, kind) in data.Overrides(anchor.Id))
            {
                if (kind == EquivalenceOverrideKind.NotEquivalent)
                {
                    not.Add(other);
                }
            }

            if (anchor.GroupId is { } groupId)
            {
                var name = data.Groups.GetValueOrDefault(groupId) ?? string.Empty;
                Add(exact, data.ByGroup(groupId), SearchMatch.Group, $"Grup: {name}");
            }

            foreach (var (other, kind) in data.Overrides(anchor.Id))
            {
                if (kind == EquivalenceOverrideKind.Equivalent)
                {
                    Add(exact, [other], SearchMatch.Exception, "Kart istisnası");
                }
            }
        }

        if (!manual)
        {
            foreach (var key in spec.Keys)
            {
                Add(exact, data.ByKey(root, key), SearchMatch.Key, null);
            }

            foreach (var key in spec.Keys)
            {
                foreach (var id in data.ByTentativeKey(root, key))
                {
                    if (!taken.Contains(id) && !not.Contains(id) && data.Card(id) is { } card && filter.Category(card))
                    {
                        taken.Add(id);
                        exact.Add(new Candidate(card, SearchMatch.Key, "Olası: tam kodu bu biçimde de okunuyor", BaseCodeOf(data, card)) { Tentative = true, Super = 1 });
                    }
                }
            }

            var conditionalKeys = spec.Keys
                .SelectMany(k => ConditionalKeys.For(k, dictionary.ClassRelations, dictionary.ConditionalAliasesUnder(root)))
                .Where(k => !spec.Keys.Contains(k.Key, StringComparer.Ordinal))
                .DistinctBy(k => k.Key, StringComparer.Ordinal)
                .ToList();
            foreach (var conditionalKey in conditionalKeys)
            {
                Add(conditional, data.ByKey(root, conditionalKey.Key), SearchMatch.Conditional, conditionalKey.Reason, conditionalKey.Swaps);
            }

            // A Belirsiz card one of whose readings has a conditional key, after the keyed ones (review 08 M5).
            foreach (var conditionalKey in conditionalKeys)
            {
                foreach (var id in data.ByTentativeKey(root, conditionalKey.Key))
                {
                    if (!taken.Contains(id) && !not.Contains(id) && data.Card(id) is { } card && filter.Category(card))
                    {
                        taken.Add(id);
                        conditional.Add(new Candidate(card, SearchMatch.Conditional, $"Olası: {conditionalKey.Reason}", BaseCodeOf(data, card))
                        {
                            Tentative = true, Super = 1, Rule = conditionalKey.Swaps,
                        });
                    }
                }
            }
        }

        if (anchor is not null)
        {
            foreach (var (other, kind) in data.Overrides(anchor.Id))
            {
                if (kind == EquivalenceOverrideKind.Conditional && !not.Contains(other))
                {
                    Add(conditional, [other], SearchMatch.Exception, "Kart istisnası (koşullu)");
                }
            }
        }

        var withQuery = new List<Candidate>();
        var otherVariants = new List<Candidate>();
        var sameSize = new List<Candidate>();
        if (!manual && spec.CanonicalBase is { Length: > 0 } canonical)
        {
            var keyClasses = spec.Keys.Count > 0
                ? spec.Keys.Select(k => EquivalenceKeyBuilder.TryRead(k, out _, out var c) ? c : []).ToList()
                : [spec.Classes];
            foreach (var id in data.ByBase(root, canonical))
            {
                if (taken.Contains(id) || data.Card(id) is not { } card || !filter.Category(card))
                {
                    continue;
                }

                taken.Add(id);
                var extra = card.ParseStatus == ParseStatus.Parsed
                    ? keyClasses.Where(k => k.Count < card.Classes.Count && k.All(c => card.Classes.Contains(c, StringComparer.Ordinal)))
                        .Select(k => card.Classes.Count - k.Count).DefaultIfEmpty(-1).Min()
                    : -1;
                if (extra > 0)
                {
                    withQuery.Add(new Candidate(card, SearchMatch.BaseCode, null, BaseCodeOf(data, card)) { Rule = extra });
                }
                else
                {
                    otherVariants.Add(new Candidate(card, SearchMatch.BaseCode, card.ParseStatus == ParseStatus.Parsed ? null : "Belirsiz: ek kodu okunamadı", BaseCodeOf(data, card)));
                }
            }

            // A Belirsiz card one of whose readings has this base code (6082RS for 608 and for 6082), with the classes of
            // that reading, after the cards read for sure (review 08 M5).
            foreach (var id in data.ByTentativeBase(root, canonical))
            {
                if (taken.Contains(id) || data.Card(id) is not { } card || !filter.Category(card))
                {
                    continue;
                }

                taken.Add(id);
                var classes = card.TentativeKeys
                    .Select(k => EquivalenceKeyBuilder.TryRead(k, out var cardBase, out var c) && cardBase == canonical ? c : null)
                    .OfType<IReadOnlyList<string>>()
                    .FirstOrDefault() ?? [];
                var extra = keyClasses.Where(k => k.Count < classes.Count && k.All(c => classes.Contains(c, StringComparer.Ordinal)))
                    .Select(k => classes.Count - k.Count).DefaultIfEmpty(-1).Min();
                var candidate = new Candidate(card, SearchMatch.BaseCode, "Olası: tam kodu bu ana kodla da okunuyor", BaseCodeOf(data, card))
                {
                    Tentative = true, Super = 1, Rule = Math.Max(extra, 0),
                };
                (extra > 0 ? withQuery : otherVariants).Add(candidate);
            }

            if (!spec.IsBelt)
            {
                sameSize = SameSize(data, spec, canonical, taken, filter, plan);
            }
        }

        var reading = new SearchReading(
            spec.Label,
            spec.BaseCode.Length > 0 ? spec.BaseCode : null,
            spec.CanonicalBase,
            spec.Keys.Count == 1 ? spec.Keys[0] : null,
            spec.Classes,
            spec.Status,
            data.Categories.GetValueOrDefault(spec.Category)?.Name,
            spec.Keys.Count > 1 ? spec.Keys : null);
        List<LayerPlan> layers =
        [
            Layer(SearchLayer.Exact, exact),
            Layer(SearchLayer.Conditional, conditional),
            Layer(SearchLayer.SameBaseWithQuery, withQuery),
            Layer(SearchLayer.SameBaseOther, otherVariants),
        ];
        if (!spec.IsBelt)
        {
            layers.Add(Layer(SearchLayer.SameSize, sameSize));
        }

        // Only a sure card proves the base code is in the catalog: an Olası card listed under it (review 08 M5) may be read
        // wrongly, so it does not count (review 08 fix round R2, kept on purpose).
        var hasBase = spec.CanonicalBase is { Length: > 0 } b && data.ByBase(root, b).Count > 0;
        return new GroupPlan(reading, layers) { Labelled = spec.Label is not null, HasBase = hasBase, Order = order };

        void Add(List<Candidate> layer, IEnumerable<Guid> ids, SearchMatch match, string? reason, int rule = 0)
        {
            foreach (var id in ids)
            {
                if (taken.Contains(id) || not.Contains(id) || data.Card(id) is not { } card || !filter.Category(card))
                {
                    continue;
                }

                taken.Add(id);
                layer.Add(new Candidate(card, match, reason, BaseCodeOf(data, card)) { Rule = rule });
            }
        }
    }

    /// <summary>
    /// Layer 5: the cards of other base codes with the reading's d and D (and B when the reading's base code has one); the
    /// cards that carry the reading's classes first. Without the sizes of the reading's base code the layer is empty and
    /// the answer says so.
    /// </summary>
    private static List<Candidate> SameSize(SearchIndexData data, ReadingSpec spec, string canonical, HashSet<Guid> taken, CandidateFilter filter, SearchPlan plan)
    {
        var own = data.ByBase(spec.Root, canonical).Select(id => data.Card(id)?.BaseCodeId).OfType<Guid>()
            .Concat(data.BasesByCode(canonical)).Concat(data.BasesByCode(CodeNormalizer.Normalize(spec.BaseCode)))
            .Select(data.Base).OfType<BaseRow>()
            .Where(b => data.Dictionary.Root(b.CategoryId) == spec.Root)
            .FirstOrDefault(b => b is { Bore: not null, Outer: not null });
        if (own is null)
        {
            if (data.ByBase(spec.Root, canonical).Count > 0)
            {
                plan.Notices.Add(NoSizes);
            }

            return [];
        }

        var result = new List<Candidate>();
        foreach (var baseId in data.BasesBySize(own.Bore!.Value, own.Outer!.Value))
        {
            if (data.Base(baseId) is not { } size || (own.Width is { } width && size.Width != width) || data.Dictionary.Root(size.CategoryId) != spec.Root)
            {
                continue;
            }

            foreach (var id in data.ByBaseCode(baseId))
            {
                if (taken.Contains(id) || data.Card(id) is not { } card || card.EquivalenceBase == canonical || card.ParseStatus == ParseStatus.Manual || !filter.Category(card))
                {
                    continue;
                }

                taken.Add(id);
                var carries = spec.Classes.All(c => card.Classes.Contains(c, StringComparer.Ordinal));
                result.Add(new Candidate(card, SearchMatch.Size, null, size.Code) { Rule = carries ? 0 : 1 });
            }
        }

        return result;
    }

    /// <summary>The size groups: bearings with d × D [× B], belts with top width × length; labelled when both find cards.</summary>
    private static List<GroupPlan> SizeGroups(SearchIndexData data, SizeQuery size, CandidateFilter filter)
    {
        var bearing = BearingSize(data, size.Bore, size.Outer, size.Width, filter);
        var belt = new List<Candidate>();
        if (size.Belt is { } beltSize)
        {
            var taken = new HashSet<Guid>();
            foreach (var profile in data.Dictionary.BeltProfiles.Where(p => p.Kind is BeltKind.Classic or BeltKind.Narrow && p.TopWidthMm == beltSize.TopWidthMm))
            {
                foreach (var baseId in data.BasesByBelt(profile.Id, beltSize.LengthMm))
                {
                    var row = data.Base(baseId);
                    foreach (var id in data.ByBaseCode(baseId))
                    {
                        if (taken.Add(id) && data.Card(id) is { } card && filter.Category(card))
                        {
                            // Sorted by the canonical base code, as the bearing group is (review 08 N7).
                            belt.Add(new Candidate(card, SearchMatch.Size, null, row?.Code) { SuperText = row?.CanonicalCode ?? string.Empty, Super = card.Classes.Count });
                        }
                    }
                }
            }
        }

        var both = bearing.Count > 0 && belt.Count > 0;
        var numbers = size.Width is { } w ? $"{Number(size.Bore)} × {Number(size.Outer)} × {Number(w)}" : $"{Number(size.Bore)} × {Number(size.Outer)}";
        var groups = new List<GroupPlan>();
        if (belt.Count > 0 || size.Belt is not null)
        {
            groups.Add(new GroupPlan(both ? new SearchReading($"Kayış {numbers}", null, null, null, [], ParseStatus.Parsed, null) : null, [Layer(SearchLayer.Dimension, belt)]));
        }

        groups.Add(new GroupPlan(both ? new SearchReading($"Rulman {numbers}", null, null, null, [], ParseStatus.Parsed, null) : null, [Layer(SearchLayer.Dimension, bearing)]));
        return groups;
    }

    private static List<Candidate> BearingSize(SearchIndexData data, decimal? bore, decimal? outer, decimal? width, CandidateFilter filter)
    {
        IEnumerable<BaseRow> bases = bore is { } d && outer is { } dd
            ? data.BasesBySize(SizeQueryParser.Round(d), SizeQueryParser.Round(dd)).Select(data.Base).OfType<BaseRow>()
            : data.BaseRows.Where(b => (bore is null || b.Bore == SizeQueryParser.Round(bore.Value)) && (outer is null || b.Outer == SizeQueryParser.Round(outer.Value)));
        var result = new List<Candidate>();
        foreach (var row in bases.Where(b => b.Bore is not null || b.Outer is not null || b.Width is not null))
        {
            if (width is { } b && row.Width != SizeQueryParser.Round(b))
            {
                continue;
            }

            foreach (var id in data.ByBaseCode(row.Id))
            {
                if (data.Card(id) is { } card && filter.Category(card))
                {
                    result.Add(new Candidate(card, SearchMatch.Size, null, row.Code) { SuperText = row.CanonicalCode, Super = card.Classes.Count });
                }
            }
        }

        return result;
    }

    /// <summary>
    /// No text: the size filters, or every card of the chosen category or brand; the brand is applied while the cards are
    /// collected, so a brand alone does not gather the whole catalog (review 08 M8).
    /// </summary>
    private static List<Candidate> FilterCandidates(SearchIndexData data, SearchRequest request, CandidateFilter filter)
    {
        if (request.Bore is not null || request.Outer is not null || request.Width is not null)
        {
            return BearingSize(data, request.Bore, request.Outer, request.Width, filter);
        }

        return [.. data.Cards.Where(c => filter.Category(c) && (request.BrandId is not { } brand || c.BrandId == brand)).Select(c => new Candidate(c, SearchMatch.Text, null, BaseCodeOf(data, c)))];
    }

    /// <summary>
    /// The text inside a full code, an internal code, a name or an alternative code (as the admin list matches), the
    /// cards of the layered groups left out; full codes that start with the text first. A brand written in
    /// front also finds the brand's cards with the rest of the text; a brand alone finds the brand's cards.
    /// </summary>
    private static GroupPlan TextGroup(SearchIndexData data, string text, QueryRead read, CandidateFilter filter, HashSet<Guid> taken)
    {
        var normalized = CodeNormalizer.Normalize(text);
        var upper = text.ToUpperInvariant();
        var folded = SearchText.Fold(text);
        var size = BeltSearch.SizeText(text);
        var sizeCode = size is null ? null : CodeNormalizer.Normalize(size);
        var rest = read.BrandId is not null ? CodeNormalizer.Normalize(read.Text) : null;
        var restFolded = read.BrandId is not null ? SearchText.Fold(read.Text) : null;
        var found = new List<Candidate>();
        if (folded.Length == 0)
        {
            return new GroupPlan(null, [Layer(SearchLayer.Text, found)]);
        }

        foreach (var card in data.Cards)
        {
            if (taken.Contains(card.Id) || !filter.Category(card))
            {
                continue;
            }

            var match = Matches(card, normalized, upper, folded, size, sizeCode)
                || (read.BrandOnly == card.BrandId)
                || (read.BrandId == card.BrandId && Matches(card, rest!, upper, restFolded!, null, null));
            if (match)
            {
                var prefix = normalized.Length > 0 && card.NormalizedDesignation.StartsWith(normalized, StringComparison.Ordinal)
                    || (rest is { Length: > 0 } && card.NormalizedDesignation.StartsWith(rest, StringComparison.Ordinal));
                found.Add(new Candidate(card, SearchMatch.Text, null, BaseCodeOf(data, card)) { Super = prefix ? 0 : 1 });
            }
        }

        return new GroupPlan(null, [Layer(SearchLayer.Text, found)]);
    }

    private static bool Matches(CardRow card, string normalized, string upper, string folded, string? size, string? sizeCode) =>
        (normalized.Length > 0 && card.NormalizedDesignation.Contains(normalized, StringComparison.Ordinal))
        || card.InternalCode.Contains(upper, StringComparison.Ordinal)
        || (normalized.Length > 0 && card.InternalKey.Contains(normalized, StringComparison.Ordinal))
        || (folded.Length > 0 && card.NameKey.Contains(folded, StringComparison.Ordinal))
        || (normalized.Length > 0 && card.AltCodes.Any(a => a.NormalizedCode.Contains(normalized, StringComparison.Ordinal)))
        || (size is not null && card.NameKey.Replace(" ", string.Empty, StringComparison.Ordinal).Replace('*', 'X').Replace('×', 'X').Contains(size, StringComparison.Ordinal))
        || (sizeCode is not null && card.NormalizedDesignation.Replace('*', 'X').Replace('×', 'X').Contains(sizeCode, StringComparison.Ordinal));

    private static string? BaseCodeOf(SearchIndexData data, CardRow card) =>
        card.BaseCodeId is { } id && data.Base(id) is { } row ? row.Code : card.EquivalenceBase;

    private static string Number(decimal value) => value.ToString("0.##", Turkish);

    private static LayerPlan Layer(SearchLayer layer, List<Candidate> candidates, int limit = MaxCandidates) =>
        new(layer, candidates, limit);

    /// <summary>Category, brand and class filters; the brand and class chips narrow the layers but the chips count before them.</summary>
    private sealed class CandidateFilter(SearchIndexData data, SearchRequest request)
    {
        private readonly HashSet<Guid>? categories = request.CategoryId is { } root
            ? [.. data.Categories.Keys.Where(c => data.Dictionary.Chain(c).Contains(root) || c == root)]
            : null;

        public bool Category(CardRow card) => categories is null || categories.Contains(card.CategoryId);

        public bool Chips(CardRow card) =>
            (request.BrandId is not { } brand || card.BrandId == brand)
            && (request.Classes is not { Count: > 0 } classes || Carries(card.Classes, classes)
                || card.TentativeKeys.Any(k => EquivalenceKeyBuilder.TryRead(k, out _, out var tentative) && Carries(tentative, classes)));

        /// <summary>A Belirsiz card counts by the classes of any of its readings too (review 08 N9).</summary>
        private static bool Carries(IReadOnlyList<string> classes, IReadOnlyList<string> chips) =>
            chips.All(c => classes.Contains(c, StringComparer.OrdinalIgnoreCase));
    }

    /// <summary>The text and what it is read with, taken from the index under its lock and read outside it.</summary>
    private sealed record ReadingInput(string Text, IReadOnlyList<Guid> Contexts, EquivalenceDictionary Dictionary);

    /// <summary>A reading as the layers need it; <see cref="Anchor"/> is the card an identifier named.</summary>
    private sealed record ReadingSpec(
        string? Label,
        Guid Root,
        Guid Category,
        string BaseCode,
        string? CanonicalBase,
        IReadOnlyList<string> Keys,
        IReadOnlyList<string> Classes,
        ParseStatus Status,
        bool IsBelt,
        CardRow? Anchor);

    /// <summary>The order of a layer without the stock tier, or with it when <paramref name="tier"/> is given.</summary>
    private sealed class CandidateOrder(Guid? preferredBrand, Func<Candidate, int>? tier) : IComparer<Candidate>
    {
        public int Compare(Candidate? x, Candidate? y)
        {
            if (ReferenceEquals(x, y))
            {
                return 0;
            }

            if (x is null || y is null)
            {
                return x is null ? -1 : 1;
            }

            int result;
            if ((result = string.CompareOrdinal(x.SuperText, y.SuperText)) != 0 || (result = x.Super.CompareTo(y.Super)) != 0)
            {
                return result;
            }

            if (tier is not null && (result = tier(x).CompareTo(tier(y))) != 0)
            {
                return result;
            }

            if ((result = y.Card.IsActive.CompareTo(x.Card.IsActive)) != 0)
            {
                return result;
            }

            if (preferredBrand is { } brand && (result = (y.Card.BrandId == brand).CompareTo(x.Card.BrandId == brand)) != 0)
            {
                return result;
            }

            if ((result = x.Rule.CompareTo(y.Rule)) != 0
                || (result = string.CompareOrdinal(x.Card.NormalizedDesignation, y.Card.NormalizedDesignation)) != 0
                || (result = string.CompareOrdinal(x.Card.InternalCode, y.Card.InternalCode)) != 0)
            {
                return result;
            }

            return x.Card.Id.CompareTo(y.Card.Id);
        }
    }

    /// <summary>A card found for a layer, with why and how it sorts.</summary>
    internal sealed class Candidate(CardRow card, SearchMatch match, string? reason, string? baseCode)
    {
        public CardRow Card { get; } = card;

        public SearchMatch Match { get; } = match;

        public string? Reason { get; } = reason;

        public string? BaseCode { get; } = baseCode;

        public bool Tentative { get; init; }

        /// <summary>Sorts before the stock tier: tentative cards after the keyed ones, prefix matches first, the class count of a size match.</summary>
        public int Super { get; init; }

        /// <summary>Sorts before everything: the base code of a size match.</summary>
        public string SuperText { get; init; } = string.Empty;

        /// <summary>The layer's own rule: swaps away (conditional), extra classes (layer 3), carries the classes (layer 5).</summary>
        public int Rule { get; init; }
    }

    /// <summary>
    /// One layer's candidates: all found (<see cref="All"/>, the chips counted over them), and those the chips keep
    /// (<see cref="Matched"/>). Paging reaches the first <see cref="Kept"/> of them in the order with the stock tier.
    /// </summary>
    internal sealed class LayerPlan(SearchLayer layer, List<Candidate> all, int limit)
    {
        public SearchLayer Layer { get; } = layer;

        public List<Candidate> All { get; } = all;

        public int Limit { get; } = limit;

        public List<Candidate> Matched { get; private set; } = [];

        public int Total => Matched.Count;

        /// <summary>How many of the matches paging can reach: at most <see cref="Limit"/>.</summary>
        public int Kept => Math.Min(Total, Limit);

        public bool Truncated => Total > Limit;

        public void Keep(Func<CardRow, bool> chips) => Matched = [.. All.Where(c => chips(c.Card))];

        /// <summary>The first <paramref name="count"/> in order, without sorting them all when they are many (a name found in 50,000 cards).</summary>
        public static List<Candidate> First(List<Candidate> all, int count, IComparer<Candidate> order)
        {
            if (count <= 0)
            {
                return [];
            }

            if (all.Count <= count * 4)
            {
                var sorted = new List<Candidate>(all);
                sorted.Sort(order);
                return sorted.Count > count ? sorted[..count] : sorted;
            }

            // A max-heap of the best so far: the root is the worst kept, replaced when a better one comes.
            var heap = new PriorityQueue<Candidate, Candidate>(count + 1, Comparer<Candidate>.Create((x, y) => order.Compare(y, x)));
            foreach (var candidate in all)
            {
                if (heap.Count < count)
                {
                    heap.Enqueue(candidate, candidate);
                }
                else if (order.Compare(candidate, heap.Peek()) < 0)
                {
                    heap.EnqueueDequeue(candidate, candidate);
                }
            }

            var first = new List<Candidate>(heap.Count);
            while (heap.TryDequeue(out var candidate, out _))
            {
                first.Add(candidate);
            }

            first.Reverse();
            return first;
        }
    }

    /// <summary>A page of one layer.</summary>
    internal sealed record LayerPage(LayerPlan Layer, IReadOnlyList<Candidate> Page);

    /// <summary>The pages of a group's layers asked for.</summary>
    internal sealed record GroupPage(GroupPlan Group, IReadOnlyList<LayerPage> Layers);

    internal sealed class GroupPlan(SearchReading? reading, List<LayerPlan> layers)
    {
        public SearchReading? Reading { get; } = reading;

        public List<LayerPlan> Layers { get; } = layers;

        public bool Labelled { get; init; }

        public bool HasBase { get; init; }

        public int Order { get; init; }
    }

    /// <summary>What the read lock hands over: the candidates, and the name tables (replaced, never changed, by a refresh).</summary>
    internal sealed class SearchPlan(SearchIndexData data)
    {
        public IReadOnlyDictionary<Guid, CategoryInfo> Categories { get; } = data.Categories;

        public IReadOnlyDictionary<Guid, BrandInfo> Brands { get; } = data.Brands;

        public IReadOnlyDictionary<Guid, string> Units { get; } = data.Units;

        public string Query { get; set; } = string.Empty;

        public string? NormalizedText { get; set; }

        public SearchKind Kind { get; set; } = SearchKind.Empty;

        public Guid? PreferredBrand { get; set; }

        public SearchMatch? ResolvedBy { get; set; }

        public List<Candidate> Resolved { get; } = [];

        public List<GroupPlan> Groups { get; private set; } = [];

        public List<string> Notices { get; } = [];

        public IReadOnlyList<SearchClassFacet> ClassFacets { get; private set; } = [];

        public IReadOnlyList<SearchBrandFacet> BrandFacets { get; private set; } = [];

        /// <summary>
        /// Counts the chips over every candidate, applies the chips, drops the empty groups without a label, and orders the
        /// groups: those with exact matches first (an Olası card alone does not count, review 08 N4), then those whose base
        /// code the catalog has, then the engine's order. The layers are ordered and cut later, with the stock tier.
        /// </summary>
        public SearchPlan Done(SearchRequest request)
        {
            var cards = Groups.SelectMany(g => g.Layers).SelectMany(l => l.All).Select(c => c.Card).DistinctBy(c => c.Id).ToList();
            ClassFacets = [.. cards.SelectMany(c => c.Classes).GroupBy(c => c, StringComparer.Ordinal)
                .Select(g => new SearchClassFacet(g.Key, g.Count())).OrderByDescending(f => f.Count).ThenBy(f => f.Class, StringComparer.Ordinal)];
            BrandFacets = [.. cards.GroupBy(c => c.BrandId)
                .Select(g => new SearchBrandFacet(g.Key, Brands.GetValueOrDefault(g.Key)?.Name ?? string.Empty, g.Count()))
                .OrderByDescending(f => f.Count).ThenBy(f => f.Name, StringComparer.Ordinal)];

            var chips = new CandidateFilter(data, request);
            foreach (var layer in Groups.SelectMany(g => g.Layers))
            {
                layer.Keep(chips.Chips);
            }

            Groups = [.. Groups
                .Where(g => g.Labelled || g.Layers.Any(l => l.Total > 0))
                .Select((g, i) => (Group: g, Index: i))
                .OrderBy(x => x.Group.Reading is null ? 1 : 0)
                .ThenBy(x => x.Group.Layers.Any(l => l.Layer == SearchLayer.Exact && l.Matched.Any(c => !c.Tentative)) ? 0 : 1)
                .ThenBy(x => x.Group.HasBase ? 0 : 1)
                .ThenBy(x => x.Group.Reading is null ? x.Index : x.Group.Order)
                .Select(x => x.Group)];
            return this;
        }

        /// <summary>The groups and layers <paramref name="request"/> asks for: all, or one layer of one group ("Daha fazla göster").</summary>
        public IEnumerable<(GroupPlan Group, List<LayerPlan> Layers)> Wanted(SearchRequest request) =>
            Groups.Select((g, i) => (Group: g, Index: i))
                .Where(x => request.Group is not { } only || only == x.Index)
                .Select(x => (x.Group, x.Group.Layers.Where(l => request.Layer is not { } wanted || wanted == l.Layer).ToList()));

        /// <summary>The cards whose stock orders the answer: those of the layers asked for (review 08 N3), and the resolved ones.</summary>
        public IReadOnlyCollection<Guid> CandidateIds(SearchRequest request) =>
            [.. Wanted(request).SelectMany(w => w.Layers).SelectMany(l => l.Matched).Select(c => c.Card.Id).Concat(Resolved.Select(c => c.Card.Id)).Distinct()];
    }
}
