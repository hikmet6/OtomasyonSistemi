using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog;

/// <summary>The read side of the catalog for other modules (ADR 0001).</summary>
internal sealed class ProductCatalog(CatalogDbContext db) : IProductCatalog
{
    public async Task<ProductInfo?> FindAsync(Guid productId, CancellationToken cancellationToken = default) =>
        await db.Products.AsNoTracking()
            .Where(p => p.Id == productId)
            .Select(p => new ProductInfo(p.Id, p.InternalCode, p.Designation, p.Name, p.BrandId, p.UnitId, p.TrackingType, p.IsActive))
            .SingleOrDefaultAsync(cancellationToken);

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
}
