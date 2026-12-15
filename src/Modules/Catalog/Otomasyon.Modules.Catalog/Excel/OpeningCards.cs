using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Excel;

/// <summary>
/// The catalog's side of the opening stock import (issue 14, ADR 0012): cards found by (Marka, Tam kod) through
/// <see cref="CardLookup"/>, the key of the Ürün kartları template, and missing ones opened through
/// <see cref="ProductWriter"/>'s bulk path with the screen's rules. A card that exists is never changed. A new card is
/// remembered for the whole import by its key, so a card named in several parts (two locations) is planned and opened
/// once, with the category and unit of the row that named it first; a later row with another unit is refused.
/// </summary>
internal sealed class OpeningCards(
    CatalogDbContext db, ProductWriter writer, CardLookup lookup, IProductCatalog catalog, EquivalenceSnapshots snapshots) : IOpeningCards
{
    /// <summary>The new cards of the import by key: category, unit and the first row's full code, and the writer's verdict.</summary>
    private readonly Dictionary<string, NewCard> planned = new(StringComparer.Ordinal);

    /// <summary>The base code and undefined affixes read from each card's full code, by key.</summary>
    private readonly Dictionary<string, (string? BaseCode, IReadOnlyList<string> Undefined)> readings = new(StringComparer.Ordinal);

    private Dictionary<Guid, bool>? unitFractions;
    private Dictionary<Guid, bool>? categoryTracks;

    public IReadOnlyList<string> NewBrands => [.. lookup.NewBrands.Select(b => b.Name)];

    public int OpenedCards { get; private set; }

    public async Task<IReadOnlyList<OpeningCardPlan>> PlanAsync(IReadOnlyList<OpeningCardRequest> requests, CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        var named = Name(requests);
        var found = await FindAsync(named, writing: false, cancellationToken);
        var infos = await catalog.FindManyAsync([.. found.Values.Distinct()], cancellationToken);
        var factors = await catalog.GetUnitFactorsAsync([.. infos.Keys], cancellationToken);

        var plans = new OpeningCardPlan?[requests.Count];
        var fresh = new List<NewCard>();
        var waiting = new List<(Named Row, NewCard Card)>();
        foreach (var row in named)
        {
            if (row.Problem is not null)
            {
                plans[row.Index] = OpeningCardPlan.Refused(row.Field!.Value, row.Problem);
                continue;
            }

            if (found.TryGetValue(row.CardKey, out var id) && infos.TryGetValue(id, out var info))
            {
                var (unit, unitProblem) = Unit(row.Request.Unit);
                decimal? factor = unit is null ? null
                    : unit.Id == info.BaseUnitId ? 1m
                    : factors.GetValueOrDefault(id)?.GetValueOrDefault(unit.Id) is { } extra and > 0 ? extra : null;
                plans[row.Index] = unitProblem is not null ? OpeningCardPlan.Refused(OpeningCardField.Unit, unitProblem)
                    : factor is null ? OpeningCardPlan.Refused(OpeningCardField.Unit, OtherUnit(UnitName(info.BaseUnitId), row.Request.Unit))
                    : new OpeningCardPlan(row.CardKey, info, unit!.Id, factor, info.BaseUnitAllowsFraction, info.TracksStorageCondition, null, []);
                continue;
            }

            if (planned.TryGetValue(row.CardKey, out var card))
            {
                var (unit, unitProblem) = Unit(row.Request.Unit);
                if (unitProblem is not null || unit!.Id != card.UnitId)
                {
                    plans[row.Index] = OpeningCardPlan.Refused(OpeningCardField.Unit, unitProblem ?? OtherUnit(UnitName(card.UnitId), row.Request.Unit));
                    continue;
                }
            }
            else
            {
                var (category, categoryProblem) = Category(row.Request.Category);
                var (unit, unitProblem) = Unit(row.Request.Unit);
                if (categoryProblem is not null || unitProblem is not null)
                {
                    plans[row.Index] = categoryProblem is not null
                        ? OpeningCardPlan.Refused(OpeningCardField.Category, categoryProblem)
                        : OpeningCardPlan.Refused(OpeningCardField.Unit, unitProblem!);
                    continue;
                }

                card = new NewCard(category!.Id, unit!.Id, row.Request.Designation.Trim(), row.BrandId!.Value);
                planned[row.CardKey] = card;
                fresh.Add(card);
            }

            waiting.Add((row, card));
        }

        // Every new card through the writer's checks once (writes nothing, takes no number; ProductWriter.ValidateManyAsync).
        if (fresh.Count > 0)
        {
            var checks = await writer.ValidateManyAsync([.. fresh.Select(c => new BulkCard(c.Request()))], canSetPrice: false, lookup.NewBrandIds, cancellationToken);
            foreach (var (card, check) in fresh.Zip(checks))
            {
                if (check.Error is { } error)
                {
                    card.Refusal = (FieldOf(error.Field), error.Message ?? "Kart açılamaz.");
                }
            }
        }

        var dictionary = await DictionaryAsync(infos.Values.Select(i => i.CategoryId).Concat(waiting.Select(w => w.Card.CategoryId)), cancellationToken);
        foreach (var row in named.Where(r => plans[r.Index] is { Problem: null }))
        {
            var info = plans[row.Index]!.Existing!;
            var (baseCode, undefined) = Read(dictionary, row.CardKey, info.Designation, info.CategoryId, info.BrandId);
            plans[row.Index] = plans[row.Index]! with { DerivedBaseCode = baseCode, UndefinedAffixes = undefined };
        }

        foreach (var (row, card) in waiting)
        {
            if (card.Refusal is { } refusal)
            {
                plans[row.Index] = OpeningCardPlan.Refused(refusal.Field, refusal.Message);
                continue;
            }

            var (baseCode, undefined) = Read(dictionary, row.CardKey, card.Designation, card.CategoryId, row.BrandId);

            // B1: the base code this card would open, so the caller counts it only for the rows it will write.
            var opens = baseCode is null ? null
                : writer.OpenedBaseCodes.FirstOrDefault(o => o.CategoryId == card.CategoryId && CodeNormalizer.Normalize(o.Code) == baseCode);
            plans[row.Index] = new OpeningCardPlan(
                row.CardKey, null, card.UnitId, 1m, unitFractions!.GetValueOrDefault(card.UnitId), categoryTracks!.GetValueOrDefault(card.CategoryId),
                baseCode, undefined, NewBaseCode: opens is null ? null : new OpeningBaseCode(opens.CategoryId, opens.Code));
        }

        // K5: the file's Ana kod is only a check against the base code read from the full code.
        foreach (var row in named)
        {
            if (plans[row.Index] is { Problem: null, DerivedBaseCode: { } derived } plan
                && !string.IsNullOrWhiteSpace(row.Request.BaseCode)
                && CodeNormalizer.Normalize(row.Request.BaseCode) != derived)
            {
                plans[row.Index] = plan with { BaseCodeDiffers = true };
            }
        }

        return [.. plans.Select(p => p!)];
    }

    public async Task<IReadOnlyList<OpeningCardResult>> OpenAsync(IReadOnlyList<OpeningCardRequest> requests, CancellationToken cancellationToken = default)
    {
        await LoadAsync(cancellationToken);
        if (!lookup.BrandsOpened)
        {
            // S2: the file's new brands are opened once, before its first card (the names are read again with them).
            await lookup.OpenBrandsAsync(cancellationToken);
        }

        var named = Name(requests);
        var found = await FindAsync(named, writing: true, cancellationToken);
        var results = new OpeningCardResult?[requests.Count];
        var create = new Dictionary<string, SaveProductRequest>(StringComparer.Ordinal);
        foreach (var row in named)
        {
            if (row.Problem is not null)
            {
                results[row.Index] = new OpeningCardResult(null, row.Problem, row.Field);
                continue;
            }

            if (found.TryGetValue(row.CardKey, out var id))
            {
                results[row.Index] = new OpeningCardResult(id);
                continue;
            }

            if (create.ContainsKey(row.CardKey))
            {
                continue;
            }

            if (!planned.TryGetValue(row.CardKey, out var card))
            {
                var (category, categoryProblem) = Category(row.Request.Category);
                var (unit, unitProblem) = Unit(row.Request.Unit);
                if (categoryProblem is not null || unitProblem is not null)
                {
                    results[row.Index] = categoryProblem is not null
                        ? new OpeningCardResult(null, categoryProblem, OpeningCardField.Category)
                        : new OpeningCardResult(null, unitProblem, OpeningCardField.Unit);
                    continue;
                }

                card = new NewCard(category!.Id, unit!.Id, row.Request.Designation.Trim(), row.BrandId!.Value);
                planned[row.CardKey] = card;
            }

            // The brand as opened now (a brand another user opened meanwhile has that user's id).
            create[row.CardKey] = card.Request() with { BrandId = row.BrandId!.Value };
        }

        if (results.Any(r => r is { Problem: not null }))
        {
            return Refuse(results, null);
        }

        if (create.Count > 0)
        {
            var keys = create.Keys.ToList();
            var written = await writer.CreateManyAsync([.. create.Values], canSetPrice: false, cancellationToken);
            if (written.FirstOrDefault(w => w.Error is not null)?.Error is { } error)
            {
                return Refuse(results, new OpeningCardResult(null, error.Message ?? "Kart açılamadı.", FieldOf(error.Field)));
            }

            var opened = new Dictionary<string, Guid>(StringComparer.Ordinal);
            var taken = new List<string>();
            foreach (var (key, result) in keys.Zip(written))
            {
                if (result.Product is { } product && !result.Exists)
                {
                    opened[key] = product.Id;
                    OpenedCards++;
                }
                else
                {
                    taken.Add(key);
                }
            }

            // Another user opened the same card after the check: it is that card.
            if (taken.Count > 0)
            {
                var again = await writer.FindByKeysAsync(taken.Select(k => (create[k].BrandId, CodeNormalizer.Normalize(create[k].Designation))), cancellationToken);
                foreach (var key in taken)
                {
                    if (again.TryGetValue((create[key].BrandId, CodeNormalizer.Normalize(create[key].Designation)), out var other))
                    {
                        opened[key] = other;
                    }
                }
            }

            foreach (var row in named.Where(r => results[r.Index] is null))
            {
                results[row.Index] = opened.TryGetValue(row.CardKey, out var id)
                    ? new OpeningCardResult(id)
                    : new OpeningCardResult(null, "Kart açılamadı; yeniden deneyin.", OpeningCardField.Designation);
            }
        }

        return [.. results.Select(r => r!)];
    }

    public Task FinishedAsync(CancellationToken cancellationToken = default) => writer.BulkFinishedAsync(cancellationToken);

    /// <summary>A refused call: the rows that have their own problem keep it; every other row gets <paramref name="other"/>.</summary>
    private static List<OpeningCardResult> Refuse(OpeningCardResult?[] results, OpeningCardResult? other) =>
        [.. results.Select(r => r is { Problem: not null } ? r
            : other ?? new OpeningCardResult(null, "Aynı parçadaki başka bir kart açılamadı; hiçbir kart açılmadı.", OpeningCardField.Designation))];

    private sealed record Named(int Index, OpeningCardRequest Request, Guid? BrandId, string CardKey, string Key, string? Belt, string? Problem, OpeningCardField? Field);

    /// <summary>A new card of the import: what the row that named it first said, and the writer's refusal if any.</summary>
    private sealed class NewCard(Guid categoryId, Guid unitId, string designation, Guid brandId)
    {
        public Guid CategoryId { get; } = categoryId;

        public Guid UnitId { get; } = unitId;

        public string Designation { get; } = designation;

        public (OpeningCardField Field, string Message)? Refusal { get; set; }

        /// <summary>The card as the screen would save it: tracking Yok, name = full code (left blank), active, nothing else.</summary>
        public SaveProductRequest Request() => new(CategoryId, null, brandId, Designation, null, UnitId);
    }

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        await lookup.LoadAsync(cancellationToken);
        unitFractions ??= await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.AllowsFraction, cancellationToken);
        categoryTracks ??= await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.TracksStorageCondition, cancellationToken);
    }

    /// <summary>Brand and key of each request. The card key is the folded brand text and the key code: one per card, new or not.</summary>
    private List<Named> Name(IReadOnlyList<OpeningCardRequest> requests)
    {
        var named = new List<Named>(requests.Count);
        for (var i = 0; i < requests.Count; i++)
        {
            var request = requests[i];
            if (string.IsNullOrWhiteSpace(request.Brand))
            {
                named.Add(new Named(i, request, null, string.Empty, string.Empty, null, "Marka gerekli.", OpeningCardField.Brand));
                continue;
            }

            if (CodeNormalizer.Normalize(request.Designation).Length == 0)
            {
                named.Add(new Named(i, request, null, string.Empty, string.Empty, null, "Tam kod gerekli.", OpeningCardField.Designation));
                continue;
            }

            var (brandId, problem) = lookup.Brand(request.Brand);
            if (problem is not null)
            {
                named.Add(new Named(i, request, null, string.Empty, string.Empty, null, problem, OpeningCardField.Brand));
                continue;
            }

            var (key, belt) = lookup.KeyDesignation(request.Designation, request.Category ?? string.Empty);
            var cardKey = $"{SearchText.Fold(request.Brand)}|{(belt is null ? "K:" + key : "B:" + belt)}";
            named.Add(new Named(i, request, brandId, cardKey, key, belt, null, null));
        }

        return named;
    }

    /// <summary>The cards there are for the requests: card key → id (one query per brand and 1000 codes; belt keys once per phase).</summary>
    private async Task<Dictionary<string, Guid>> FindAsync(List<Named> named, bool writing, CancellationToken cancellationToken)
    {
        var pending = lookup.NewBrandIds;
        var known = named.Where(n => n.Problem is null && (lookup.BrandsOpened || !pending.Contains(n.BrandId!.Value))).ToList();
        var byKey = await writer.FindByKeysAsync(known.Where(n => n.Belt is null).Select(n => (n.BrandId!.Value, n.Key)), cancellationToken);
        var belts = await lookup.BeltCardsAsync([.. known.Where(n => n.Belt is not null).Select(n => n.BrandId!.Value).Distinct()], writing, cancellationToken);
        var found = new Dictionary<string, Guid>(StringComparer.Ordinal);
        foreach (var row in known)
        {
            if (row.Belt is { } belt ? belts.TryGetValue((row.BrandId!.Value, belt), out var id) : byKey.TryGetValue((row.BrandId!.Value, row.Key), out id))
            {
                found[row.CardKey] = id;
            }
        }

        return found;
    }

    private (CategoryName? Category, string? Problem) Category(string? text) =>
        string.IsNullOrWhiteSpace(text) ? (null, "Yeni kartta kategori gerekli.") : lookup.Names.Category(text);

    private (DefinitionName? Unit, string? Problem) Unit(string? text) =>
        string.IsNullOrWhiteSpace(text) ? (null, "Birim gerekli.") : lookup.Names.Unit(text);

    private string UnitName(Guid unitId) => lookup.Names.UnitNamesById.GetValueOrDefault(unitId, "?");

    private static string OtherUnit(string cardUnit, string written) => $"Kartın birimi {cardUnit}; dosyada {written.Trim()}.";

    /// <summary>The dictionary snapshot, read again when it does not know one of the categories (a category opened meanwhile).</summary>
    private async Task<EquivalenceDictionary> DictionaryAsync(IEnumerable<Guid> categoryIds, CancellationToken cancellationToken)
    {
        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        foreach (var categoryId in categoryIds.Distinct())
        {
            if (dictionary.Category(categoryId) is null)
            {
                dictionary = await snapshots.GetAsync(db, categoryId, null, cancellationToken);
            }
        }

        return dictionary;
    }

    /// <summary>
    /// The base code read from a full code (normalized, only when the card's base code may be taken from it) and the
    /// affixes the dictionary has no entry for, which a card keeps as undefined (Tanımsız Ekler).
    /// </summary>
    private (string? BaseCode, IReadOnlyList<string> Undefined) Read(EquivalenceDictionary dictionary, string cardKey, string designation, Guid categoryId, Guid? brandId)
    {
        if (readings.TryGetValue(cardKey, out var reading))
        {
            return reading;
        }

        var brand = brandId is { } id && dictionary.BrandNames.ContainsKey(id) ? id : (Guid?)null;
        var parse = DesignationParser.Parse(designation, categoryId, brand, dictionary);
        var code = parse.BaseCodeDerivable ? parse.BeltCode ?? parse.BaseCode : null;
        reading = (code is null ? null : CodeNormalizer.Normalize(code),
            [.. parse.Affixes.Where(a => a.Entry is null).Select(a => a.Token).Distinct(StringComparer.Ordinal)]);
        readings[cardKey] = reading;
        return reading;
    }

    private static OpeningCardField FieldOf(string? field) => field switch
    {
        "brandId" => OpeningCardField.Brand,
        "categoryId" => OpeningCardField.Category,
        "unitId" or "units" => OpeningCardField.Unit,
        _ => OpeningCardField.Designation,
    };
}
