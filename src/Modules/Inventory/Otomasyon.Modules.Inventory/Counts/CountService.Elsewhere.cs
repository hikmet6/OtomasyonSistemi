using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    /// <summary>
    /// Where else the count's location has these products (T2-10, K13), over every storage condition: the shelves in walking order, then
    /// the areas. Goods held for a document are where that document wants them, so they are not named. One query, none without a product.
    /// </summary>
    private async Task<ILookup<Guid, CountElsewhere>> ElsewhereAsync(CountSession count, Guid[] productIds, CancellationToken cancellationToken)
    {
        if (productIds.Length == 0)
        {
            return Array.Empty<Guid>().ToLookup(id => id, _ => new CountElsewhere(string.Empty, 0));
        }

        var rows = await (
            from held in db.StockQuants
                .Where(q => q.BranchId == count.BranchId && q.BinId != count.BinId && q.DocumentKind == DocumentKind.None && q.Quantity > 0
                    && productIds.Contains(q.ProductId))
                .GroupBy(q => new { q.ProductId, q.BinId })
                .Select(g => new { g.Key.ProductId, g.Key.BinId, Quantity = g.Sum(q => q.Quantity) })
            join bin in db.Bins on held.BinId equals bin.Id
            orderby bin.Kind == BinKind.Shelf ? 0 : 1, bin.SortKey, bin.Code
            select new { held.ProductId, bin.Code, held.Quantity })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(r => r.ProductId, r => new CountElsewhere(r.Code, r.Quantity));
    }
}
