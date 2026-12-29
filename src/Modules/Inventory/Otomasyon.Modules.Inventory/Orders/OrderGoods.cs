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

    /// <summary>
    /// What transfers bound to the order are to bring (Bağlı, T2-08, K4): allocated or picked at the sender, or on the way. No
    /// part of <see cref="Held"/>: it is the order's when it is taken over.
    /// </summary>
    public decimal Coming { get; init; }
}

/// <summary>Goods a transfer is to bring to its order, allocated at the sender and not picked yet (<paramref name="IsAllocated"/>) or on their way.</summary>
internal sealed record ComingGoods(Guid OrderId, Guid TransferId, Guid ProductId, decimal Quantity, bool IsAllocated);

/// <summary>Reads the goods of orders. The one place that tells delivered and held, for the screens, the engine and the order operations alike.</summary>
internal static class OrderGoods
{
    /// <summary>
    /// The goods of <paramref name="orderIds"/> per order and product. A reversal counts as the signed opposite of the
    /// movement it reverses, so the totals stay true (issue 15). A fixed number of queries, whatever the number of orders.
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

            foreach (var row in await ComingAsync(db, chunk, cancellationToken))
            {
                var current = goods.GetValueOrDefault((row.OrderId, row.ProductId));
                goods[(row.OrderId, row.ProductId)] = current with { Coming = current.Coming + row.Quantity };
            }
        }

        return goods;
    }

    /// <summary>
    /// What each transfer bound to one of the orders is still to bring, per product. Its lines have something allocated only
    /// while it is prepared, and all its balance is on the way to the order: in the sender's Gidecekler or Yoldaki, until it is
    /// taken over or the sender decided about what did not come.
    /// </summary>
    public static async Task<List<ComingGoods>> ComingAsync(InventoryDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        // Named here: an expression cannot use the context's own names for the transfer tables.
        IQueryable<Transfer> bound = db.Transfers.AsNoTracking().Where(t => t.OrderId != null && orderIds.Contains(t.OrderId.Value));
        var allocated = await (
            from t in bound
            join l in db.TransferLines on t.Id equals l.TransferId
            where l.AllocatedQuantity > 0
            select new ComingGoods(t.OrderId!.Value, t.Id, l.ProductId, l.AllocatedQuantity, true))
            .ToListAsync(cancellationToken);
        var moving = await (
            from t in bound
            join q in db.StockQuants on t.Id equals q.DocumentId
            where q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0
            group q.Quantity by new { t.OrderId, t.Id, q.ProductId } into g
            select new ComingGoods(g.Key.OrderId!.Value, g.Key.Id, g.Key.ProductId, g.Sum(), false))
            .ToListAsync(cancellationToken);
        return [.. allocated, .. moving];
    }

    /// <summary>The goods of one order by product.</summary>
    public static async Task<Dictionary<Guid, ProductGoods>> ReadAsync(InventoryDbContext db, Guid orderId, CancellationToken cancellationToken) =>
        (await ReadAsync(db, [orderId], cancellationToken)).ToDictionary(g => g.Key.ProductId, g => g.Value);
}
