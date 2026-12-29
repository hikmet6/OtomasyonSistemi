using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>
/// Which open orders somebody waits for (T2-09), read when asked. <see cref="Finished"/>: nothing of them is wanted any more, though
/// goods to be put back keep them open; the cancelled are not in it, they say so themselves. <see cref="Overdue"/>: past their delivery
/// date with something still wanted. The one place of both, for the list, its order, the counts and the header.
/// </summary>
internal sealed record OrderStanding(IReadOnlySet<Guid> Finished, IReadOnlySet<Guid> Overdue)
{
    public bool OnlyPutBack(CustomerOrder order) => order.ClosedAt is null && (order.CancelledAt is not null || Finished.Contains(order.Id));

    /// <summary>The orders in <paramref name="scope"/>; a fixed number of queries for any count of them.</summary>
    public static async Task<OrderStanding> ReadAsync(InventoryDbContext db, IQueryable<CustomerOrder> scope, DateOnly today, CancellationToken cancellationToken)
    {
        var finished = await FinishedAsync(db, scope, cancellationToken);
        var late = await Wanted(scope).Where(o => o.DeliveryDate < today).Select(o => o.Id).ToListAsync(cancellationToken);
        return new OrderStanding(finished, late.Where(id => !finished.Contains(id)).ToHashSet());
    }

    /// <summary>Only an order that holds goods can be open with nothing wanted (<see cref="OrderClosure"/>), so no other is looked at.</summary>
    public static async Task<HashSet<Guid>> FinishedAsync(InventoryDbContext db, IQueryable<CustomerOrder> scope, CancellationToken cancellationToken)
    {
        // The kinds and "Quantity > 0" stay literals: the filtered index matches constants only.
        var holding = await Wanted(scope)
            .Where(o => db.StockQuants.Any(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
                && q.DocumentId == o.Id && q.Quantity > 0))
            .Select(o => o.Id).ToListAsync(cancellationToken);
        if (holding.Count == 0)
        {
            return [];
        }

        var goods = await OrderGoods.ReadAsync(db, holding, cancellationToken);
        var finished = holding.ToHashSet();
        foreach (var chunk in holding.Chunk(1000))
        {
            foreach (var line in await db.OrderLines.AsNoTracking().Where(l => chunk.Contains(l.OrderId))
                .Select(l => new { l.OrderId, l.ProductId, l.Quantity }).ToListAsync(cancellationToken))
            {
                if (line.Quantity > goods.GetValueOrDefault((line.OrderId, line.ProductId)).Delivered)
                {
                    finished.Remove(line.OrderId);
                }
            }
        }

        return finished;
    }

    private static IQueryable<CustomerOrder> Wanted(IQueryable<CustomerOrder> scope) =>
        scope.Where(o => o.Type == CustomerOrderType.Order && o.ClosedAt == null && o.CancelledAt == null);
}
