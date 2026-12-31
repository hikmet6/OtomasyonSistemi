using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Catalog.Writing;

/// <summary>
/// What a card names (category, brand, units, supplier, base code, barcodes, locations), looked up for the card rules of
/// <see cref="ProductWriter"/>. A card from the screen asks the database (<see cref="QueriedReferences"/>); an import has read
/// it for all its cards (<see cref="PreloadedReferences"/>). The rules and their words are the writer's; this only answers.
/// </summary>
internal interface ICardReferences
{
    /// <summary>The category of a base code, null when there is no such base code.</summary>
    Task<Guid?> CategoryOfBaseCodeAsync(Guid baseCodeId, CancellationToken cancellationToken);

    Task<bool> CategoryExistsAsync(Guid categoryId, CancellationToken cancellationToken);

    /// <summary>Whether the card may have the brand: an active one, or the one it has (<paramref name="currentBrandId"/>), passive or not.</summary>
    Task<bool> BrandAllowedAsync(Guid brandId, Guid currentBrandId, CancellationToken cancellationToken);

    Task<bool> UnitExistsAsync(Guid unitId, CancellationToken cancellationToken);

    /// <summary>Whether every one of these different units exists.</summary>
    Task<bool> UnitsExistAsync(IReadOnlyList<Guid> unitIds, CancellationToken cancellationToken);

    Task<PartyReference?> SupplierAsync(Guid supplierId, CancellationToken cancellationToken);

    /// <summary>The full code as the equivalence dictionary reads it, and the dictionary's version.</summary>
    Task<(DesignationParse Parse, long Version)> ParseAsync(string designation, Guid categoryId, Guid brandId, CancellationToken cancellationToken);

    /// <summary>The base code of the category with this canonical code.</summary>
    Task<Guid?> FindBaseCodeAsync(Guid categoryId, string canonicalCode, CancellationToken cancellationToken);

    /// <summary>The first of the card's barcodes that is taken, by the database's own comparison (<see cref="BarcodeSpellings"/>); null when they are free.</summary>
    Task<HeldBarcode?> BarcodeOwnerAsync(IReadOnlyList<string> barcodes, Guid productId, CancellationToken cancellationToken);

    Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken);

    /// <summary>Tells that the card opens a base code, which is saved with it.</summary>
    void BaseCodeOpened(Guid baseCodeId, OpenedBaseCode opened);
}

/// <summary>A barcode that is taken, and by whom.</summary>
internal sealed record HeldBarcode(string Barcode, BarcodeHolder Holder);

internal enum BarcodeHolder
{
    /// <summary>Another card in the database.</summary>
    AnotherCard,

    /// <summary>Another card of the same import.</summary>
    AnotherCardOfTheFile,

    /// <summary>The card itself, which names it twice in two spellings.</summary>
    TheCardItself,
}

/// <summary>A card from the screen: every answer is a query, so it is as the database has it now.</summary>
internal sealed class QueriedReferences(
    CatalogDbContext db, IBranchDirectory branches, IPartyDirectory parties, ProductEquivalence equivalence, EquivalenceSnapshots snapshots) : ICardReferences
{
    /// <summary>The same for a phase of an import, read beforehand. <paramref name="pendingBrands"/> are brands the caller will open before writing.</summary>
    public Task<PreloadedReferences> PreloadAsync(IReadOnlySet<Guid> pendingBrands, bool writing, CancellationToken cancellationToken) =>
        PreloadedReferences.LoadAsync(db, parties, snapshots, this, pendingBrands, writing, cancellationToken);

    public Task<Guid?> CategoryOfBaseCodeAsync(Guid baseCodeId, CancellationToken cancellationToken) =>
        db.BaseCodes.AsNoTracking().Where(b => b.Id == baseCodeId).Select(b => (Guid?)b.CategoryId).SingleOrDefaultAsync(cancellationToken);

    public Task<bool> CategoryExistsAsync(Guid categoryId, CancellationToken cancellationToken) =>
        db.Categories.AnyAsync(c => c.Id == categoryId, cancellationToken);

    public Task<bool> BrandAllowedAsync(Guid brandId, Guid currentBrandId, CancellationToken cancellationToken) =>
        db.Brands.AnyAsync(b => b.Id == brandId && (b.IsActive || b.Id == currentBrandId), cancellationToken);

    public Task<bool> UnitExistsAsync(Guid unitId, CancellationToken cancellationToken) =>
        db.Units.AnyAsync(u => u.Id == unitId, cancellationToken);

    public async Task<bool> UnitsExistAsync(IReadOnlyList<Guid> unitIds, CancellationToken cancellationToken) =>
        await db.Units.CountAsync(u => unitIds.Contains(u.Id), cancellationToken) == unitIds.Count;

    public Task<PartyReference?> SupplierAsync(Guid supplierId, CancellationToken cancellationToken) =>
        parties.FindAsync(supplierId, cancellationToken);

    public Task<(DesignationParse Parse, long Version)> ParseAsync(string designation, Guid categoryId, Guid brandId, CancellationToken cancellationToken) =>
        equivalence.ReadAsync(designation, categoryId, brandId, cancellationToken);

    public Task<Guid?> FindBaseCodeAsync(Guid categoryId, string canonicalCode, CancellationToken cancellationToken) =>
        db.BaseCodes.AsNoTracking()
            .Where(b => b.CategoryId == categoryId && b.CanonicalCode == canonicalCode).Select(b => (Guid?)b.Id).SingleOrDefaultAsync(cancellationToken);

    public async Task<HeldBarcode?> BarcodeOwnerAsync(IReadOnlyList<string> barcodes, Guid productId, CancellationToken cancellationToken)
    {
        if (barcodes.Count > 1 && (await BarcodeSpellings.LoadAsync(db, barcodes, cancellationToken)).RepeatedIn(barcodes) is { } repeated)
        {
            return new HeldBarcode(repeated, BarcodeHolder.TheCardItself);
        }

        return await db.Set<ProductBarcode>().Where(b => barcodes.Contains(b.Barcode) && b.ProductId != productId)
            .Select(b => b.Barcode).FirstOrDefaultAsync(cancellationToken) is { } taken ? new HeldBarcode(taken, BarcodeHolder.AnotherCard) : null;
    }

    public Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken) => branches.ExistsAsync(branchId, cancellationToken);

    /// <summary>Nothing to remember: the next card of the screen is another request.</summary>
    public void BaseCodeOpened(Guid baseCodeId, OpenedBaseCode opened)
    {
    }
}

/// <summary>
/// The cards of one phase of an import (its check, or its write): the small reference tables read once, what the cards of the
/// current call name read in a few queries (<see cref="LoadForAsync"/>), and what the import has seen so far. A new phase takes
/// a new one, so the write reads the tables again and knows no base code the dry run would have opened. Within one phase the
/// tables are not read again: a brand, unit or supplier deactivated while a long write runs is still accepted for its later
/// parts (the same as a screen save that started before the change).
/// </summary>
internal sealed class PreloadedReferences : ICardReferences
{
    private readonly CatalogDbContext db;
    private readonly IPartyDirectory parties;
    private readonly EquivalenceSnapshots snapshots;
    private readonly QueriedReferences queried;

    /// <summary>The code prefix of every category.</summary>
    private readonly Dictionary<Guid, string> categories;
    private readonly Dictionary<Guid, bool> activeByBrand;
    private readonly HashSet<Guid> units;

    private readonly Dictionary<Guid, Dictionary<string, Guid>> baseCodes = [];
    private readonly List<OpenedBaseCode> opened = [];
    private readonly Dictionary<string, Guid> fileBarcodes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Who holds each barcode of the current call in the database (read per call: another card may take one meanwhile).</summary>
    private readonly Dictionary<string, Guid> takenBarcodes = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Which barcodes of the current call, of the file so far and of the cards that have them are one in two spellings.</summary>
    private BarcodeSpellings spellings = BarcodeSpellings.None;

    /// <summary>The suppliers named so far, read once per phase of the import.</summary>
    private readonly Dictionary<Guid, PartyReference> suppliers = [];

    /// <summary>The category of each base code the cards of the current call name (an update carries its card's base code).</summary>
    private readonly Dictionary<Guid, Guid> chosenBaseCodes = [];
    private readonly Dictionary<Guid, bool> knownBranches = [];
    private EquivalenceDictionary? dictionary;

    private PreloadedReferences(
        CatalogDbContext db, IPartyDirectory parties, EquivalenceSnapshots snapshots, QueriedReferences queried,
        Dictionary<Guid, string> categories, Dictionary<Guid, bool> activeByBrand, HashSet<Guid> units, IReadOnlySet<Guid> pendingBrands, bool writing)
    {
        this.db = db;
        this.parties = parties;
        this.snapshots = snapshots;
        this.queried = queried;
        this.categories = categories;
        this.activeByBrand = activeByBrand;
        this.units = units;
        PendingBrands = pendingBrands;
        Writing = writing;
    }

    /// <summary>Whether this is the write's; the check has its own.</summary>
    public bool Writing { get; }

    /// <summary>The brands the caller opens before it writes: allowed although no table has them yet.</summary>
    public IReadOnlySet<Guid> PendingBrands { get; set; }

    /// <summary>The base codes the cards opened (or would open), as written, in order.</summary>
    public IReadOnlyList<OpenedBaseCode> Opened => opened;

    /// <summary>Loads the small reference tables, so a card costs no query for its category, brand or unit.</summary>
    public static async Task<PreloadedReferences> LoadAsync(
        CatalogDbContext db, IPartyDirectory parties, EquivalenceSnapshots snapshots, QueriedReferences queried,
        IReadOnlySet<Guid> pendingBrands, bool writing, CancellationToken cancellationToken)
    {
        var brands = await db.Brands.AsNoTracking().Select(b => new { b.Id, b.IsActive }).ToListAsync(cancellationToken);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.CodePrefix, cancellationToken);
        var units = await db.Units.AsNoTracking().Select(u => u.Id).ToListAsync(cancellationToken);
        return new PreloadedReferences(
            db, parties, snapshots, queried, categories, brands.ToDictionary(b => b.Id, b => b.IsActive), [.. units], pendingBrands, writing);
    }

    /// <summary>
    /// The barcodes, base codes and suppliers the cards of one call name, read in a few queries (1000 values each) instead of
    /// one per card: who holds each barcode now, and each named supplier (issue 13 fix round, engine I-4).
    /// </summary>
    public async Task LoadForAsync(IReadOnlyList<BulkCard> cards, CancellationToken cancellationToken)
    {
        takenBarcodes.Clear();
        var barcodes = cards.SelectMany(c => c.Request.Barcodes ?? []).Select(b => b?.Trim() ?? string.Empty)
            .Where(b => b.Length is > 0 and <= ProductRules.BarcodeLength).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        foreach (var chunk in barcodes.Chunk(1000))
        {
            var rows = await db.Set<ProductBarcode>().AsNoTracking().Where(b => chunk.Contains(b.Barcode))
                .Select(b => new { b.Barcode, b.ProductId }).ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                takenBarcodes.TryAdd(row.Barcode, row.ProductId);
            }
        }

        spellings = await BarcodeSpellings.LoadAsync(db, [.. barcodes, .. takenBarcodes.Keys, .. fileBarcodes.Keys], cancellationToken);

        chosenBaseCodes.Clear();
        var chosen = cards.Select(c => c.Request.BaseCodeId).OfType<Guid>().Distinct().ToList();
        foreach (var chunk in chosen.Chunk(1000))
        {
            foreach (var row in await db.BaseCodes.AsNoTracking().Where(b => chunk.Contains(b.Id)).Select(b => new { b.Id, b.CategoryId }).ToListAsync(cancellationToken))
            {
                chosenBaseCodes[row.Id] = row.CategoryId;
            }
        }

        var named = cards.Select(c => c.Request.PreferredSupplierId).OfType<Guid>().Where(id => !suppliers.ContainsKey(id)).Distinct().ToList();
        if (named.Count > 0)
        {
            foreach (var (id, supplier) in await parties.FindManyAsync(named, cancellationToken))
            {
                suppliers[id] = supplier;
            }
        }
    }

    public string CodePrefixOf(Guid categoryId) => categories[categoryId];

    /// <summary>Before a part is written: the barcodes of the parts before it are in the database, and are read from there.</summary>
    public void ForgetFileBarcodes() => fileBarcodes.Clear();

    /// <summary>Forgets the base codes opened since <paramref name="count"/>: their save did not happen.</summary>
    public void ForgetOpenedAfter(int count)
    {
        foreach (var lost in opened.Skip(count))
        {
            baseCodes[lost.CategoryId].Remove(lost.CanonicalCode);
        }

        opened.RemoveRange(count, opened.Count - count);
    }

    public Task<Guid?> CategoryOfBaseCodeAsync(Guid baseCodeId, CancellationToken cancellationToken) =>
        chosenBaseCodes.TryGetValue(baseCodeId, out var categoryId)
            ? Task.FromResult<Guid?>(categoryId)
            : queried.CategoryOfBaseCodeAsync(baseCodeId, cancellationToken);

    public Task<bool> CategoryExistsAsync(Guid categoryId, CancellationToken cancellationToken) => Task.FromResult(categories.ContainsKey(categoryId));

    public Task<bool> BrandAllowedAsync(Guid brandId, Guid currentBrandId, CancellationToken cancellationToken) =>
        Task.FromResult(PendingBrands.Contains(brandId) || (activeByBrand.TryGetValue(brandId, out var active) && (active || brandId == currentBrandId)));

    public Task<bool> UnitExistsAsync(Guid unitId, CancellationToken cancellationToken) => Task.FromResult(units.Contains(unitId));

    public Task<bool> UnitsExistAsync(IReadOnlyList<Guid> unitIds, CancellationToken cancellationToken) => Task.FromResult(unitIds.All(units.Contains));

    public Task<PartyReference?> SupplierAsync(Guid supplierId, CancellationToken cancellationToken) =>
        Task.FromResult(suppliers.GetValueOrDefault(supplierId));

    /// <summary>The parse with one dictionary for the whole import, read again only when a card names a category or brand it lacks.</summary>
    public async Task<(DesignationParse Parse, long Version)> ParseAsync(string designation, Guid categoryId, Guid brandId, CancellationToken cancellationToken)
    {
        if (dictionary is not { } known || known.Category(categoryId) is null
            || (!known.BrandNames.ContainsKey(brandId) && !PendingBrands.Contains(brandId)))
        {
            dictionary = known = await snapshots.GetAsync(db, categoryId, PendingBrands.Contains(brandId) ? null : brandId, cancellationToken);
        }

        return (DesignationParser.Parse(designation, categoryId, brandId, known), known.Version);
    }

    /// <summary>The category's base codes, read once per import; those opened by the import are added as they open.</summary>
    public async Task<Guid?> FindBaseCodeAsync(Guid categoryId, string canonicalCode, CancellationToken cancellationToken)
    {
        if (!baseCodes.TryGetValue(categoryId, out var codes))
        {
            codes = await db.BaseCodes.AsNoTracking().Where(b => b.CategoryId == categoryId).ToDictionaryAsync(b => b.CanonicalCode, b => b.Id, StringComparer.Ordinal, cancellationToken);
            baseCodes[categoryId] = codes;
        }

        return codes.TryGetValue(canonicalCode, out var id) ? id : null;
    }

    /// <summary>The import's own cards are looked at first; the card's barcodes are its own from then on, also when it is refused.</summary>
    public Task<HeldBarcode?> BarcodeOwnerAsync(IReadOnlyList<string> barcodes, Guid productId, CancellationToken cancellationToken)
    {
        if (spellings.RepeatedIn(barcodes) is { } repeated)
        {
            return Task.FromResult<HeldBarcode?>(new HeldBarcode(repeated, BarcodeHolder.TheCardItself));
        }

        if (HeldIn(fileBarcodes) is { } twice)
        {
            return Task.FromResult<HeldBarcode?>(new HeldBarcode(twice, BarcodeHolder.AnotherCardOfTheFile));
        }

        foreach (var barcode in barcodes)
        {
            fileBarcodes[barcode] = productId;
        }

        return Task.FromResult(HeldIn(takenBarcodes) is { } taken ? new HeldBarcode(taken, BarcodeHolder.AnotherCard) : null);

        string? HeldIn(Dictionary<string, Guid> owners) =>
            barcodes.FirstOrDefault(b => spellings.Of(b).Any(s => owners.TryGetValue(s, out var owner) && owner != productId));
    }

    public async Task<bool> BranchExistsAsync(Guid branchId, CancellationToken cancellationToken)
    {
        if (!knownBranches.TryGetValue(branchId, out var exists))
        {
            exists = await queried.BranchExistsAsync(branchId, cancellationToken);
            knownBranches[branchId] = exists;
        }

        return exists;
    }

    public void BaseCodeOpened(Guid baseCodeId, OpenedBaseCode opened)
    {
        baseCodes[opened.CategoryId][opened.CanonicalCode] = baseCodeId;
        this.opened.Add(opened);
    }
}
