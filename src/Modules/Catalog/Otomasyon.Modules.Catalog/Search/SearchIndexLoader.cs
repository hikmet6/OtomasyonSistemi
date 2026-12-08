using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>
/// Reads what the search index keeps from the catalog tables: every row (the build) or the rows of some ids (a
/// refresh), one flat query per table so 50,000 cards read in one pass (<c>AsNoTracking</c>).
/// </summary>
internal static class SearchIndexLoader
{
    public static async Task<List<CardRow>> CardsAsync(
        CatalogDbContext db, IReadOnlyCollection<Guid>? ids, EquivalenceDictionary dictionary, CancellationToken cancellationToken)
    {
        var products = db.Products.AsNoTracking();
        if (ids is not null)
        {
            products = products.Where(p => ids.Contains(p.Id));
        }

        var flat = await products.Select(p => new
        {
            p.Id, p.InternalCode, p.Designation, p.NormalizedDesignation, p.Name, p.NameSearchKey, p.BrandId, p.CategoryId,
            p.EquivalenceRootCategoryId, p.BaseCodeId, p.EquivalenceBase, p.EquivalenceKey, p.ParseStatus, p.EquivalenceGroupId,
            p.IsActive, p.UnitId, p.ListPrice, p.Currency, p.KeyVersion, p.UpdatedAt,
        }).ToListAsync(cancellationToken);

        var barcodes = (await products.SelectMany(p => p.Barcodes.Select(b => new { p.Id, b.Barcode })).ToListAsync(cancellationToken))
            .ToLookup(b => b.Id, b => b.Barcode);
        var altCodes = (await products.SelectMany(p => p.AltCodes.Select(a => new { p.Id, a.Code, a.NormalizedCode, a.Kind })).ToListAsync(cancellationToken))
            .ToLookup(a => a.Id, a => new CardAltCode(a.Code, a.NormalizedCode, a.Kind));

        return
        [
            .. flat.Select(p =>
            {
                var (classes, tentative) = Read(p.Designation, p.CategoryId, p.BrandId, p.ParseStatus, p.EquivalenceKey, dictionary);
                return new CardRow(
                    p.Id, p.InternalCode, p.Designation, p.NormalizedDesignation, p.Name, p.NameSearchKey, p.BrandId, p.CategoryId,
                    p.EquivalenceRootCategoryId, p.BaseCodeId, p.EquivalenceBase, p.EquivalenceKey, classes, p.ParseStatus, p.EquivalenceGroupId,
                    p.IsActive, [.. barcodes[p.Id]], [.. altCodes[p.Id]], p.UnitId, p.ListPrice, p.Currency, tentative, p.KeyVersion, p.UpdatedAt)
                {
                    ReadWith = dictionary,
                };
            }),
        ];
    }

    /// <summary>A card's classes and Olası keys read again with another dictionary (pure).</summary>
    public static CardRow ReadAgain(CardRow row, EquivalenceDictionary dictionary)
    {
        var (classes, tentative) = Read(row.Designation, row.CategoryId, row.BrandId, row.ParseStatus, row.EquivalenceKey, dictionary);
        return row with { Classes = classes, TentativeKeys = tentative, ReadWith = dictionary };
    }

    /// <summary>The dictionary, the reference data, the exceptions, the groups and their members, as one refresh reads them.</summary>
    public static async Task<IndexDefinitions> AllDefinitionsAsync(CatalogDbContext db, EquivalenceDictionary dictionary, CancellationToken cancellationToken)
    {
        var (categories, brands, units) = await ReferenceAsync(db, cancellationToken);
        var (overrides, groups, members) = await DefinitionsAsync(db, cancellationToken);
        return new IndexDefinitions(dictionary, categories, brands, units, overrides, groups, members);
    }

    /// <summary>
    /// The classes of a card and, for a Belirsiz card whose full code reads two ways, the key of each reading (S3). A
    /// parsed card's classes are its key's; a Belirsiz card's are those of the affixes the dictionary knows.
    /// </summary>
    public static (IReadOnlyList<string> Classes, IReadOnlyList<string> Tentative) Read(
        string designation, Guid categoryId, Guid brandId, ParseStatus status, string? key, EquivalenceDictionary dictionary)
    {
        if (status == ParseStatus.Parsed && key is not null)
        {
            return (EquivalenceKeyBuilder.TryRead(key, out _, out var classes) ? classes : [], []);
        }

        if (status != ParseStatus.Ambiguous)
        {
            return ([], []);
        }

        var parse = DesignationParser.ParseReadings(designation, categoryId, brandId, dictionary);
        IReadOnlyList<string> known = [.. parse.Affixes.Where(a => a.Entry is not null).SelectMany(a => a.Entry!.KeyClasses).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        IReadOnlyList<string> tentative = parse.Readings is { } readings
            ? [.. readings.Where(r => r is { Status: ParseStatus.Parsed, Key: not null }).Select(r => r.Key!).Distinct(StringComparer.Ordinal)]
            : [];
        return (known, tentative);
    }

    public static async Task<List<BaseRow>> BasesAsync(CatalogDbContext db, IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken)
    {
        var baseCodes = db.BaseCodes.AsNoTracking();
        var values = db.BaseCodeValues.AsNoTracking().Where(v => v.NumberValue != null);
        if (ids is not null)
        {
            baseCodes = baseCodes.Where(b => ids.Contains(b.Id));
            values = values.Where(v => ids.Contains(v.BaseCodeId));
        }

        var rows = await baseCodes
            .Select(b => new { b.Id, b.CategoryId, b.Code, b.CanonicalCode, ProfileId = (Guid?)b.Belt!.ProfileId, Length = (int?)b.Belt!.ReferenceLengthMm })
            .ToListAsync(cancellationToken);
        var sizes = (await values
                .Join(db.AttributeDefinitions.AsNoTracking().Where(a => a.SizeRole != AttributeSizeRole.None), v => v.AttributeId, a => a.Id, (v, a) => new { v.BaseCodeId, a.SizeRole, v.NumberValue })
                .ToListAsync(cancellationToken))
            .ToLookup(v => v.BaseCodeId);

        return
        [
            .. rows.Select(b =>
            {
                decimal? Size(AttributeSizeRole role) =>
                    sizes[b.Id].FirstOrDefault(s => s.SizeRole == role)?.NumberValue is { } value ? SizeQueryParser.Round(value) : null;
                return new BaseRow(b.Id, b.CategoryId, b.Code, b.CanonicalCode, Size(AttributeSizeRole.Bore), Size(AttributeSizeRole.Outer), Size(AttributeSizeRole.Width), b.ProfileId, b.Length);
            }),
        ];
    }

    public static async Task<(Dictionary<Guid, CategoryInfo> Categories, Dictionary<Guid, BrandInfo> Brands, Dictionary<Guid, string> Units)> ReferenceAsync(
        CatalogDbContext db, CancellationToken cancellationToken)
    {
        var categories = await db.Categories.AsNoTracking()
            .Select(c => new CategoryInfo(c.Id, c.ParentId, c.Name, c.EquivalenceMode, c.CodeScheme)).ToDictionaryAsync(c => c.Id, cancellationToken);
        var brands = await db.Brands.AsNoTracking().Select(b => new BrandInfo(b.Id, b.Name, b.IsActive)).ToDictionaryAsync(b => b.Id, cancellationToken);
        var units = await db.Units.AsNoTracking().ToDictionaryAsync(u => u.Id, u => u.Symbol, cancellationToken);
        return (categories, brands, units);
    }

    public static async Task<(List<OverrideRow> Overrides, Dictionary<Guid, string> Groups, Dictionary<Guid, Guid> Members)> DefinitionsAsync(
        CatalogDbContext db, CancellationToken cancellationToken)
    {
        var overrides = await db.EquivalenceOverrides.AsNoTracking().Select(o => new OverrideRow(o.ProductAId, o.ProductBId, o.Kind)).ToListAsync(cancellationToken);
        var groups = await db.EquivalenceGroups.AsNoTracking().ToDictionaryAsync(g => g.Id, g => g.Name, cancellationToken);
        var members = await db.Products.AsNoTracking().Where(p => p.EquivalenceGroupId != null)
            .ToDictionaryAsync(p => p.Id, p => p.EquivalenceGroupId!.Value, cancellationToken);
        return (overrides, groups, members);
    }

    /// <summary>The drift signature as the database has it now.</summary>
    public static async Task<IndexSignature> SignatureAsync(CatalogDbContext db, CancellationToken cancellationToken)
    {
        var cards = await db.Products.AsNoTracking().GroupBy(_ => 1)
            .Select(g => new { Count = g.Count(), Latest = g.Max(p => p.UpdatedAt), Sum = g.Sum(p => p.KeyVersion) })
            .SingleOrDefaultAsync(cancellationToken);
        var bases = await db.BaseCodes.AsNoTracking().CountAsync(cancellationToken);
        var version = await db.EquivalenceStates.AsNoTracking().Where(s => s.Id == EquivalenceState.SingleId).Select(s => s.Version).SingleAsync(cancellationToken);
        var barcodes = await db.Products.AsNoTracking().SelectMany(p => p.Barcodes).CountAsync(cancellationToken);
        var altCodes = await db.Products.AsNoTracking().SelectMany(p => p.AltCodes).CountAsync(cancellationToken);
        return new IndexSignature(cards?.Count ?? 0, cards?.Latest, cards?.Sum ?? 0, bases, version, barcodes, altCodes, 0);
    }
}
