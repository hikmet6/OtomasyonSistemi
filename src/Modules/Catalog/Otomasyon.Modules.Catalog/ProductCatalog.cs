using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog;

/// <summary>The read side of the catalog for other modules (ADR 0001).</summary>
internal sealed class ProductCatalog(CatalogDbContext db) : IProductCatalog
{
    public async Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken = default) =>
        (await FindManyAsync([productId], cancellationToken)).GetValueOrDefault(productId);

    public async Task<IReadOnlyDictionary<Guid, ProductInfo>> FindManyAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, ProductInfo>();
        }

        var ids = productIds.Distinct().ToList();
        var found = new Dictionary<Guid, ProductInfo>(ids.Count);
        // Chunks keep the parameter count of one query well under SQL Server's limit.
        foreach (var chunk in ids.Chunk(1000))
        {
            var rows = await (
                    from p in db.Products.AsNoTracking()
                    where chunk.Contains(p.Id)
                    join c in db.Categories on p.CategoryId equals c.Id
                    join u in db.Units on p.UnitId equals u.Id
                    select new ProductInfo(
                        p.Id, p.InternalCode, p.Designation, p.Name, p.BrandId, p.UnitId, p.TrackingType, p.IsActive,
                        p.CategoryId, c.TracksStorageCondition, u.AllowsFraction, c.AllowsLotNumber))
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                found[row.Id] = row;
            }
        }

        return found;
    }

    public async Task<IReadOnlyList<ProductInfo>> FindByCodeAsync(string code, CancellationToken cancellationToken = default)
    {
        var normalized = CodeNormalizer.Normalize(code);
        var upper = CodeNormalizer.UpperTrimmed(code);
        if (normalized.Length == 0)
        {
            return [];
        }

        var ids = await db.Products.AsNoTracking()
            .Where(p => p.InternalCode == upper || p.NormalizedDesignation == normalized)
            .Select(p => p.Id)
            .ToListAsync(cancellationToken);
        var found = await FindManyAsync(ids, cancellationToken);
        return [.. found.Values.OrderBy(p => p.InternalCode, StringComparer.Ordinal)];
    }

    public Task<bool> IsActiveAsync(Guid productId, CancellationToken cancellationToken = default) =>
        db.Products.AnyAsync(p => p.Id == productId && p.IsActive, cancellationToken);

    public async Task<decimal?> GetUnitFactorAsync(Guid productId, Guid unitId, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new { p.UnitId, Extra = p.Units.Where(u => u.UnitId == unitId).Select(u => (decimal?)u.Factor).FirstOrDefault() })
            .SingleOrDefaultAsync(cancellationToken);
        if (product is null)
        {
            return null;
        }

        return product.UnitId == unitId ? 1m : product.Extra;
    }

    public async Task<IReadOnlyDictionary<Guid, IReadOnlyDictionary<Guid, decimal>>> GetUnitFactorsAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0)
        {
            return new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>();
        }

        var ids = productIds.Distinct().ToList();
        var units = await db.Products.AsNoTracking()
            .Where(p => ids.Contains(p.Id))
            .SelectMany(p => p.Units.Select(u => new { ProductId = p.Id, u.UnitId, u.Factor }))
            .ToListAsync(cancellationToken);
        return units.GroupBy(u => u.ProductId).ToDictionary(
            g => g.Key, IReadOnlyDictionary<Guid, decimal> (g) => g.ToDictionary(u => u.UnitId, u => u.Factor));
    }

    public async Task<IReadOnlyList<ProductUnitInfo>> GetUnitsAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        var product = await db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new { p.UnitId, Extra = p.Units.Select(u => new { u.UnitId, u.Factor }).ToList() })
            .SingleOrDefaultAsync(cancellationToken);
        if (product is null)
        {
            return [];
        }

        var ids = product.Extra.Select(e => e.UnitId).Append(product.UnitId).Distinct().ToList();
        var names = await db.Units.AsNoTracking().Where(u => ids.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);
        return
        [
            new ProductUnitInfo(product.UnitId, names.GetValueOrDefault(product.UnitId) ?? string.Empty, 1m, true),
            .. product.Extra
                .OrderBy(e => e.Factor)
                .Select(e => new ProductUnitInfo(e.UnitId, names.GetValueOrDefault(e.UnitId) ?? string.Empty, e.Factor, false)),
        ];
    }

    public async Task<IReadOnlyDictionary<Guid, string>> GetUnitNamesAsync(IReadOnlyCollection<Guid> unitIds, CancellationToken cancellationToken = default) =>
        unitIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Units.AsNoTracking().Where(u => unitIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.Name, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetBrandNamesAsync(IReadOnlyCollection<Guid> brandIds, CancellationToken cancellationToken = default) =>
        brandIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.Brands.AsNoTracking().Where(b => brandIds.Contains(b.Id)).ToDictionaryAsync(b => b.Id, b => b.Name, cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, CategoryReference>> GetCategoriesAsync(CancellationToken cancellationToken = default) =>
        await db.Categories.AsNoTracking().Select(c => new { c.Id, c.Name, c.ParentId })
            .ToDictionaryAsync(c => c.Id, c => new CategoryReference(c.Name, c.ParentId), cancellationToken);

    public async Task<IReadOnlyDictionary<Guid, string>> GetEquivalenceGroupNamesAsync(IReadOnlyCollection<Guid> groupIds, CancellationToken cancellationToken = default) =>
        groupIds.Count == 0
            ? new Dictionary<Guid, string>()
            : await db.EquivalenceGroups.AsNoTracking().Where(g => groupIds.Contains(g.Id)).ToDictionaryAsync(g => g.Id, g => g.Name, cancellationToken);

    public async Task<IReadOnlyList<ProductLevel>> ListLocationLevelsAsync(
        IReadOnlyCollection<Guid> branchIds, string? text, CancellationToken cancellationToken = default)
    {
        if (branchIds.Count == 0)
        {
            return [];
        }

        var cards = db.Products.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(text))
        {
            var normalized = CodeNormalizer.Normalize(text);
            var upper = CodeNormalizer.UpperTrimmed(text);
            cards = normalized.Length == 0
                ? cards.Where(p => p.InternalCode.Contains(upper))
                : cards.Where(p => p.InternalCode.Contains(upper) || p.NormalizedDesignation.Contains(normalized));
        }

        return await cards
            .SelectMany(p => p.LocationLevels.Where(l => branchIds.Contains(l.BranchId)), (p, l) => new ProductLevel(p.Id, l.BranchId, l.Min, l.Max))
            .ToListAsync(cancellationToken);
    }
}
