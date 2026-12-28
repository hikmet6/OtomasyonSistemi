using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>A product an open order waits for: how much, and how much of it is free at the order's location.</summary>
internal readonly record struct WaitingProduct(Guid OrderId, Guid ProductId, decimal Waiting, decimal Free)
{
    /// <summary>"Mal geldi" (K17): it waits, and there are goods nobody has allocated.</summary>
    public bool HasArrived => Free > 0;
}

/// <summary>What open orders wait for (T2-03, K17), read when asked; nothing of it is stored.</summary>
internal static class OrderWaiting
{
    /// <summary>
    /// The waiting products of the open orders in <paramref name="scope"/>; only those with free goods when
    /// <paramref name="arrivedOnly"/>, only of <paramref name="products"/> when given. Three queries whatever the scope holds.
    /// </summary>
    public static async Task<List<WaitingProduct>> ReadAsync(
        InventoryDbContext db, IQueryable<CustomerOrder> scope, bool arrivedOnly, CancellationToken cancellationToken, IReadOnlyCollection<Guid>? products = null)
    {
        Expression<Func<CustomerOrderLine, bool>> wanted = products is null ? _ => true : l => products.Contains(l.ProductId);
        // Named here: an expression cannot use the context's own names for the order tables.
        IQueryable<ProductAllocation> totals = db.ProductAllocations;
        var rows = await (
            from l in db.OrderLines.AsNoTracking().Where(wanted)
            join o in scope on l.OrderId equals o.Id
            where o.Type == CustomerOrderType.Order && o.ClosedAt == null && o.CancelledAt == null && l.Quantity != null && l.Quantity > l.AllocatedQuantity
            select new
            {
                l.OrderId,
                l.ProductId,
                l.Quantity,
                l.AllocatedQuantity,
                Stock = db.StockQuants
                    .Where(q => q.ProductId == l.ProductId && q.BranchId == o.BranchId && q.Quantity > 0
                        && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
                    .Sum(q => (decimal?)q.Quantity) ?? 0m,
                Allocated = totals.Where(a => a.ProductId == l.ProductId && a.BranchId == o.BranchId).Sum(a => (decimal?)a.Quantity) ?? 0m,
            })
            .Where(r => !arrivedOnly || r.Stock > r.Allocated)
            .ToListAsync(cancellationToken);
        var goods = await OrderGoods.ReadAsync(db, [.. rows.Select(r => r.OrderId).Distinct()], cancellationToken);
        return [.. rows
            .Select(r => (Row: r, Goods: goods.GetValueOrDefault((r.OrderId, r.ProductId))))
            .Select(r => new WaitingProduct(
                r.Row.OrderId, r.Row.ProductId,
                OrderRules.Waiting(r.Row.Quantity, r.Goods.Delivered, r.Goods.Held, r.Row.AllocatedQuantity, r.Goods.Coming),
                OrderRules.Free(r.Row.Stock, r.Row.Allocated)))
            .Where(w => w.Waiting > 0)];
    }
}
