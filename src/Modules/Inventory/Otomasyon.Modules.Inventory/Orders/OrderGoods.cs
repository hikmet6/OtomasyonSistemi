using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>
/// What the ledger and the balances say of one product of an order, in base units: set aside, delivered and taken back
/// over its life, and what lies in its areas now, Ayrılanlar and Gidecekler (Ayrılan). None of it is stored with the order.
/// </summary>
internal readonly record struct ProductGoods(decimal Reserved, decimal Delivered, decimal Returned, decimal Held)
{
    /// <summary>What was picked into Gidecekler over the order's life (T2-04).</summary>
    public decimal Picked { get; init; }

    /// <summary>The part of <see cref="Held"/> that lies in Gidecekler.</summary>
    public decimal InOutgoing { get; init; }
}

/// <summary>Reads the goods of orders. The one place that tells delivered and held, for the screens, the engine and the order operations alike.</summary>
internal static class OrderGoods
{
    /// <summary>
    /// The goods of <paramref name="orderIds"/> per order and product. A reversal counts as the signed opposite of the
    /// movement it reverses, so the totals stay true (issue 15). Two queries, whatever the number of orders.
    /// </summary>
    public static async Task<Dictionary<(Guid OrderId, Guid ProductId), ProductGoods>> ReadAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var goods = new Dictionary<(Guid, Guid), ProductGoods>();
        foreach (var chunk in orderIds.Chunk(1000))
        {
            // The kinds stay literals in every predicate over a document's balances: the filtered index is matched only to
            // constants (review 11 fix round, R6).
            var moved = await (
                from l in db.StockMovementLines.AsNoTracking()
                join m in db.StockMovements on l.MovementId equals m.Id
                join o in db.StockMovements on m.ReversesMovementId equals (Guid?)o.Id into originals
                from o in originals.DefaultIfEmpty()
                where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder) && chunk.Contains(m.DocumentId)
                group l.Quantity by new { m.DocumentId, l.ProductId, m.Kind, Reversed = (MovementKind?)o.Kind } into g
                select new { g.Key.DocumentId, g.Key.ProductId, g.Key.Kind, g.Key.Reversed, Quantity = g.Sum() })
                .ToListAsync(cancellationToken);
            foreach (var row in moved)
            {
                var quantity = row.Reversed is null ? row.Quantity : -row.Quantity;
                var current = goods.GetValueOrDefault((row.DocumentId, row.ProductId));
                goods[(row.DocumentId, row.ProductId)] = (row.Reversed ?? row.Kind) switch
                {
                    MovementKind.Reserve => current with { Reserved = current.Reserved + quantity },
                    MovementKind.Deliver => current with { Delivered = current.Delivered + quantity },
                    MovementKind.Pick => current with { Picked = current.Picked + quantity },
                    MovementKind.Unreserve => current with { Returned = current.Returned + quantity },
                    _ => current,
                };
            }

            var held = await db.StockQuants.AsNoTracking()
                .Where(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
                    && chunk.Contains(q.DocumentId) && q.Quantity > 0)
                .GroupBy(q => new { q.DocumentId, q.ProductId })
                .Select(g => new
                {
                    g.Key.DocumentId, g.Key.ProductId, Quantity = g.Sum(q => q.Quantity), Outgoing = g.Sum(q => q.BinKind == BinKind.Outgoing ? q.Quantity : 0m),
                })
                .ToListAsync(cancellationToken);
            foreach (var row in held)
            {
                goods[(row.DocumentId, row.ProductId)] = goods.GetValueOrDefault((row.DocumentId, row.ProductId)) with { Held = row.Quantity, InOutgoing = row.Outgoing };
            }
        }

        return goods;
    }

    /// <summary>The goods of one order by product.</summary>
    public static async Task<Dictionary<Guid, ProductGoods>> ReadAsync(InventoryDbContext db, Guid orderId, CancellationToken cancellationToken) =>
        (await ReadAsync(db, [orderId], cancellationToken)).ToDictionary(g => g.Key.ProductId, g => g.Value);
}
