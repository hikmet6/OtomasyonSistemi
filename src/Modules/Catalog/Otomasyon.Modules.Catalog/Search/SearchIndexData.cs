using System.Globalization;
using System.Text;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>An alternative code of a card as the index keeps it.</summary>
internal sealed record CardAltCode(string Code, string NormalizedCode, AltCodeKind Kind);

/// <summary>
/// One card as the search index keeps it (issue 08). <see cref="Classes"/> are the determining classes of its affixes
/// (from the key; for a Belirsiz card, from the affixes the dictionary knows); <see cref="TentativeKeys"/> are the keys of
/// a Belirsiz card whose full code reads two ways (S3: "Olası"). Stock is never kept here.
/// </summary>
internal sealed record CardRow(
    Guid Id,
    string InternalCode,
    string Designation,
    string NormalizedDesignation,
    string Name,
    string NameKey,
    Guid BrandId,
    Guid CategoryId,
    Guid? RootId,
    Guid? BaseCodeId,
    string? EquivalenceBase,
    string? EquivalenceKey,
    IReadOnlyList<string> Classes,
    ParseStatus ParseStatus,
    Guid? GroupId,
    bool IsActive,
    IReadOnlyList<string> Barcodes,
    IReadOnlyList<CardAltCode> AltCodes,
    Guid UnitId,
    decimal? ListPrice,
    string? Currency,
    IReadOnlyList<string> TentativeKeys,
    long KeyVersion,
    DateTimeOffset? UpdatedAt)
{
    public string InternalKey { get; } = IdentifierKeys.InternalCode(InternalCode);

    /// <summary>A canonical line for comparing two indexes (<see cref="SearchIndexData.Describe"/>).</summary>
    public string Describe() => string.Join(
        '¦',
        Id, InternalCode, Designation, NormalizedDesignation, Name, NameKey, BrandId, CategoryId, RootId, BaseCodeId, EquivalenceBase,
        EquivalenceKey, string.Join(',', Classes), ParseStatus, GroupId, IsActive, string.Join(',', Barcodes.Order(StringComparer.Ordinal)),
        string.Join(',', AltCodes.Select(a => $"{a.Code}:{a.NormalizedCode}:{a.Kind}").Order(StringComparer.Ordinal)), UnitId,
        ListPrice?.ToString(CultureInfo.InvariantCulture), Currency, string.Join(',', TentativeKeys), KeyVersion, UpdatedAt?.UtcTicks);
}

/// <summary>
/// A base code as the index keeps it: its sizes by role (<see cref="AttributeSizeRole"/>) rounded to a hundredth, and for a
/// belt its profile and reference length.
/// </summary>
internal sealed record BaseRow(
    Guid Id, Guid CategoryId, string Code, string CanonicalCode, decimal? Bore, decimal? Outer, decimal? Width, Guid? BeltProfileId, int? BeltLengthMm)
{
    public string Describe() => string.Join(
        '¦', Id, CategoryId, Code, CanonicalCode, Bore?.ToString(CultureInfo.InvariantCulture), Outer?.ToString(CultureInfo.InvariantCulture),
        Width?.ToString(CultureInfo.InvariantCulture), BeltProfileId, BeltLengthMm);
}

/// <summary>A category as the search shows and reads it.</summary>
internal sealed record CategoryInfo(Guid Id, Guid? ParentId, string Name, EquivalenceMode Mode, CodeScheme Scheme);

/// <summary>A brand as the search shows it.</summary>
internal sealed record BrandInfo(Guid Id, string Name, bool IsActive);

/// <summary>A card exception (Kart istisnası) between two cards.</summary>
internal sealed record OverrideRow(Guid ProductA, Guid ProductB, EquivalenceOverrideKind Kind);

/// <summary>
/// What the drift check compares with the database: the card count, the latest card change, the sum of the key
/// versions, the base code count and the dictionary version.
/// </summary>
internal sealed record IndexSignature(int Cards, DateTimeOffset? LatestChange, long KeyVersions, int BaseCodes, long DictionaryVersion);

/// <summary>
/// The search index's data (issue 08): the cards, the base codes and the definitions, with the lookups the search reads.
/// Not thread-safe: <see cref="CatalogSearchIndex"/> guards it with its lock. A card change touches only its own entries,
/// so one save costs a few dictionary operations, never a copy of the whole index.
/// </summary>
internal sealed class SearchIndexData
{
    private readonly Dictionary<Guid, CardRow> cards = [];
    private readonly Dictionary<Guid, long> tickets = [];
    private readonly Dictionary<string, Guid> barcodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Guid> internalCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Guid>> altCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<Guid>> designations = new(StringComparer.Ordinal);
    private readonly Dictionary<(Guid Root, string Key), HashSet<Guid>> keys = [];
    private readonly Dictionary<(Guid Root, string Key), HashSet<Guid>> tentative = [];
    private readonly Dictionary<(Guid Root, string Base), HashSet<Guid>> bases = [];
    private readonly Dictionary<Guid, HashSet<Guid>> byBaseCode = [];
    private readonly Dictionary<Guid, HashSet<Guid>> byGroup = [];
    private readonly Dictionary<Guid, int> perCategory = [];
    private readonly Dictionary<Guid, BaseRow> baseRows = [];
    private readonly Dictionary<(decimal Bore, decimal Outer), HashSet<Guid>> sizes = [];
    private readonly Dictionary<string, HashSet<Guid>> baseCodes = new(StringComparer.Ordinal);
    private readonly Dictionary<(Guid Profile, int Length), HashSet<Guid>> belts = [];
    private readonly Dictionary<Guid, List<(Guid Other, EquivalenceOverrideKind Kind)>> overrides = [];
    private DateTimeOffset? latestChange;
    private long keyVersions;

    public SearchIndexData(EquivalenceDictionary dictionary) => Dictionary = dictionary;

    public EquivalenceDictionary Dictionary { get; private set; }

    public IReadOnlyDictionary<Guid, CategoryInfo> Categories { get; private set; } = new Dictionary<Guid, CategoryInfo>();

    public IReadOnlyDictionary<Guid, BrandInfo> Brands { get; private set; } = new Dictionary<Guid, BrandInfo>();

    public IReadOnlyDictionary<Guid, string> Units { get; private set; } = new Dictionary<Guid, string>();

    public IReadOnlyDictionary<Guid, string> Groups { get; private set; } = new Dictionary<Guid, string>();

    public IReadOnlyCollection<CardRow> Cards => cards.Values;

    public IReadOnlyCollection<BaseRow> BaseRows => baseRows.Values;

    public int CardCount => cards.Count;

    public CardRow? Card(Guid id) => cards.GetValueOrDefault(id);

    public BaseRow? Base(Guid id) => baseRows.GetValueOrDefault(id);

    public Guid? ByBarcode(string key) => barcodes.TryGetValue(key, out var id) ? id : null;

    public Guid? ByInternalCode(string key) => internalCodes.TryGetValue(key, out var id) ? id : null;

    public IReadOnlyCollection<Guid> ByAltCode(string key) => altCodes.GetValueOrDefault(key) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByDesignation(string normalized) => designations.GetValueOrDefault(normalized) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByKey(Guid root, string key) => keys.GetValueOrDefault((root, key)) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByTentativeKey(Guid root, string key) => tentative.GetValueOrDefault((root, key)) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByBase(Guid root, string canonicalBase) => bases.GetValueOrDefault((root, canonicalBase)) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByBaseCode(Guid baseCodeId) => byBaseCode.GetValueOrDefault(baseCodeId) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> ByGroup(Guid groupId) => byGroup.GetValueOrDefault(groupId) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> BasesByCode(string canonicalCode) => baseCodes.GetValueOrDefault(canonicalCode) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> BasesBySize(decimal bore, decimal outer) => sizes.GetValueOrDefault((bore, outer)) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyCollection<Guid> BasesByBelt(Guid profileId, int lengthMm) => belts.GetValueOrDefault((profileId, lengthMm)) ?? (IReadOnlyCollection<Guid>)[];

    public IReadOnlyList<(Guid Other, EquivalenceOverrideKind Kind)> Overrides(Guid cardId) => overrides.GetValueOrDefault(cardId) ?? [];

    /// <summary>Whether a category has cards of its own (a context the search text is read in).</summary>
    public bool HasCards(Guid categoryId) => perCategory.GetValueOrDefault(categoryId) > 0;

    public IReadOnlyCollection<Guid> CategoriesWithCards => perCategory.Where(p => p.Value > 0).Select(p => p.Key).ToList();

    /// <summary>
    /// Puts a card read with <paramref name="ticket"/> in. A card read earlier than the one in the index (a smaller
    /// ticket) is older and is skipped: of two refreshes of one card, the one that read later wins.
    /// </summary>
    public bool Upsert(CardRow row, long ticket)
    {
        if (tickets.TryGetValue(row.Id, out var current) && current > ticket)
        {
            return false;
        }

        tickets[row.Id] = ticket;
        if (cards.TryGetValue(row.Id, out var old))
        {
            Unlink(old);
        }

        cards[row.Id] = row;
        Link(row);
        return true;
    }

    /// <summary>Takes a card out that the database no longer has.</summary>
    public void Remove(Guid id, long ticket)
    {
        if (tickets.TryGetValue(id, out var current) && current > ticket)
        {
            return;
        }

        tickets[id] = ticket;
        if (cards.Remove(id, out var old))
        {
            Unlink(old);
        }
    }

    public void SetBase(BaseRow row)
    {
        RemoveBase(row.Id);
        baseRows[row.Id] = row;
        Add(baseCodes, row.CanonicalCode, row.Id);
        if (row is { Bore: { } bore, Outer: { } outer })
        {
            Add(sizes, (bore, outer), row.Id);
        }

        if (row is { BeltProfileId: { } profile, BeltLengthMm: { } length })
        {
            Add(belts, (profile, length), row.Id);
        }
    }

    public void RemoveBase(Guid id)
    {
        if (!baseRows.Remove(id, out var old))
        {
            return;
        }

        Drop(baseCodes, old.CanonicalCode, id);

        if (old is { Bore: { } bore, Outer: { } outer })
        {
            Drop(sizes, (bore, outer), id);
        }

        if (old is { BeltProfileId: { } profile, BeltLengthMm: { } length })
        {
            Drop(belts, (profile, length), id);
        }
    }

    /// <summary>Replaces every base code (the size roles or the attribute values changed).</summary>
    public void SetBases(IEnumerable<BaseRow> rows)
    {
        baseRows.Clear();
        baseCodes.Clear();
        sizes.Clear();
        belts.Clear();
        foreach (var row in rows)
        {
            SetBase(row);
        }
    }

    public void SetReference(
        IReadOnlyDictionary<Guid, CategoryInfo> categories, IReadOnlyDictionary<Guid, BrandInfo> brands, IReadOnlyDictionary<Guid, string> units)
    {
        Categories = categories;
        Brands = brands;
        Units = units;
    }

    /// <summary>The dictionary snapshot, the card exceptions and the group names; the group of each card comes with <see cref="SetGroups"/>.</summary>
    public void SetDefinitions(EquivalenceDictionary dictionary, IEnumerable<OverrideRow> rows, IReadOnlyDictionary<Guid, string> groups)
    {
        Dictionary = dictionary;
        Groups = groups;
        overrides.Clear();
        foreach (var row in rows)
        {
            Pair(row.ProductA, row.ProductB, row.Kind);
            Pair(row.ProductB, row.ProductA, row.Kind);
        }

        void Pair(Guid card, Guid other, EquivalenceOverrideKind kind)
        {
            if (!overrides.TryGetValue(card, out var list))
            {
                overrides[card] = list = [];
            }

            list.Add((other, kind));
        }
    }

    /// <summary>The group of every card (the group endpoints write it without a card save).</summary>
    public void SetGroups(IReadOnlyDictionary<Guid, Guid> members)
    {
        foreach (var row in cards.Values.ToList())
        {
            var id = row.Id;
            Guid? group = members.TryGetValue(id, out var g) ? g : null;
            if (row.GroupId == group)
            {
                continue;
            }

            Unlink(row);
            var moved = row with { GroupId = group };
            cards[id] = moved;
            Link(moved);
        }
    }

    public IndexSignature Signature() => new(cards.Count, latestChange, keyVersions, baseRows.Count, Dictionary.Version);

    /// <summary>
    /// Every card, base code and lookup entry as sorted text lines: two indexes with the same lines answer every search
    /// alike (the property test of issue 08 compares an updated index with one built from scratch).
    /// </summary>
    public IReadOnlyList<string> Describe()
    {
        var lines = new List<string>();
        lines.AddRange(cards.Values.Select(c => "card " + c.Describe()));
        lines.AddRange(baseRows.Values.Select(b => "base " + b.Describe()));
        lines.AddRange(barcodes.Select(b => $"barcode {b.Key} {b.Value}"));
        lines.AddRange(internalCodes.Select(b => $"internal {b.Key} {b.Value}"));
        Lines("alt", altCodes, k => k);
        Lines("designation", designations, k => k);
        Lines("key", keys, k => $"{k.Root} {k.Key}");
        Lines("tentative", tentative, k => $"{k.Root} {k.Key}");
        Lines("base", bases, k => $"{k.Root} {k.Base}");
        Lines("baseCode", byBaseCode, k => k.ToString());
        Lines("group", byGroup, k => k.ToString());
        Lines("baseCodeByCode", baseCodes, k => k);
        Lines("size", sizes, k => string.Create(CultureInfo.InvariantCulture, $"{k.Bore}x{k.Outer}"));
        Lines("belt", belts, k => $"{k.Profile} {k.Length}");
        lines.AddRange(perCategory.Where(p => p.Value > 0).Select(p => $"category {p.Key} {p.Value}"));
        lines.Add($"signature {Signature()}");
        lines.Sort(StringComparer.Ordinal);
        return lines;

        void Lines<TKey>(string name, Dictionary<TKey, HashSet<Guid>> map, Func<TKey, string> key)
            where TKey : notnull =>
            lines.AddRange(map.Where(m => m.Value.Count > 0).Select(m => $"{name} {key(m.Key)} {string.Join(',', m.Value.Order())}"));
    }

    private void Link(CardRow row)
    {
        foreach (var barcode in row.Barcodes)
        {
            barcodes[IdentifierKeys.Barcode(barcode)] = row.Id;
        }

        internalCodes[row.InternalKey] = row.Id;
        foreach (var alt in row.AltCodes)
        {
            Add(altCodes, alt.NormalizedCode, row.Id);
        }

        Add(designations, row.NormalizedDesignation, row.Id);
        if (row.RootId is { } root)
        {
            if (row is { ParseStatus: ParseStatus.Parsed, EquivalenceKey: { } key })
            {
                Add(keys, (root, key), row.Id);
            }

            foreach (var tentativeKey in row.TentativeKeys)
            {
                Add(tentative, (root, tentativeKey), row.Id);
            }

            if (row.EquivalenceBase is { } canonical)
            {
                Add(bases, (root, canonical), row.Id);
            }
        }

        if (row.BaseCodeId is { } baseCode)
        {
            Add(byBaseCode, baseCode, row.Id);
        }

        if (row.GroupId is { } group)
        {
            Add(byGroup, group, row.Id);
        }

        perCategory[row.CategoryId] = perCategory.GetValueOrDefault(row.CategoryId) + 1;
        keyVersions += row.KeyVersion;
        if (row.UpdatedAt is { } updated && (latestChange is null || updated > latestChange))
        {
            latestChange = updated;
        }
    }

    private void Unlink(CardRow row)
    {
        foreach (var barcode in row.Barcodes)
        {
            var key = IdentifierKeys.Barcode(barcode);
            if (barcodes.TryGetValue(key, out var id) && id == row.Id)
            {
                barcodes.Remove(key);
            }
        }

        if (internalCodes.TryGetValue(row.InternalKey, out var internalId) && internalId == row.Id)
        {
            internalCodes.Remove(row.InternalKey);
        }

        foreach (var alt in row.AltCodes)
        {
            Drop(altCodes, alt.NormalizedCode, row.Id);
        }

        Drop(designations, row.NormalizedDesignation, row.Id);
        if (row.RootId is { } root)
        {
            if (row is { ParseStatus: ParseStatus.Parsed, EquivalenceKey: { } key })
            {
                Drop(keys, (root, key), row.Id);
            }

            foreach (var tentativeKey in row.TentativeKeys)
            {
                Drop(tentative, (root, tentativeKey), row.Id);
            }

            if (row.EquivalenceBase is { } canonical)
            {
                Drop(bases, (root, canonical), row.Id);
            }
        }

        if (row.BaseCodeId is { } baseCode)
        {
            Drop(byBaseCode, baseCode, row.Id);
        }

        if (row.GroupId is { } group)
        {
            Drop(byGroup, group, row.Id);
        }

        if (perCategory.TryGetValue(row.CategoryId, out var count))
        {
            if (count <= 1)
            {
                perCategory.Remove(row.CategoryId);
            }
            else
            {
                perCategory[row.CategoryId] = count - 1;
            }
        }

        keyVersions -= row.KeyVersion;

        // The latest change is left as it is: a card save stamps a later one, and cards are not deleted (a card the
        // database no longer has makes the signature differ, and the drift check rebuilds).
    }

    private static void Add<TKey>(Dictionary<TKey, HashSet<Guid>> map, TKey key, Guid id)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var set))
        {
            map[key] = set = [];
        }

        set.Add(id);
    }

    private static void Drop<TKey>(Dictionary<TKey, HashSet<Guid>> map, TKey key, Guid id)
        where TKey : notnull
    {
        if (map.TryGetValue(key, out var set) && set.Remove(id) && set.Count == 0)
        {
            map.Remove(key);
        }
    }
}
