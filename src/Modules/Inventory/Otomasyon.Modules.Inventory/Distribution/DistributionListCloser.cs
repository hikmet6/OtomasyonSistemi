using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>
/// Closes distribution lists (T2-09, K7), inside a transaction of the caller. The list row is the last lock of the one lock order
/// (<see cref="AllocationStore"/>, step 9): whoever holds it takes nothing more than the list's own rows, reads without
/// locks (read committed snapshot) and commits. So nobody who waits for it holds something its holder still needs.
/// </summary>
internal static class DistributionListCloser
{
    /// <summary>The list row locked until the transaction ends, as last committed; null when there is none.</summary>
    public static Task<DistributionList?> LockAsync(InventoryDbContext db, Guid listId, CancellationToken cancellationToken) =>
        db.DistributionLists
            .FromSql($"SELECT * FROM inventory.DistributionLists WITH (UPDLOCK, ROWLOCK) WHERE Id = {listId}")
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

    /// <summary>
    /// After an order was delivered, lowered or cancelled, in the same transaction and with that already saved: closes the open list it
    /// is on when nothing of any of its orders is to come any more. An order on no list costs one index read. The list is locked before it
    /// is looked at, also when the order is not the last one: of two that settle the last two orders at the same moment the second
    /// waits, then reads what the first committed, and closes. It refuses nothing, so what called it is never refused by it.
    /// </summary>
    public static async Task CloseSettledAsync(InventoryDbContext db, Guid orderId, Guid? userId, TimeProvider clock, CancellationToken cancellationToken)
    {
        var on = await db.DistributionListOrders.AsNoTracking().Where(o => o.OrderId == orderId && o.IsOpen)
            .Select(o => (Guid?)o.ListId).SingleOrDefaultAsync(cancellationToken);
        if (on is not { } listId || await LockAsync(db, listId, cancellationToken) is not { ClosedAt: null } list)
        {
            return;
        }

        // An undo of another order's delivery that is still being written is not seen here: the delivery counts as standing, the
        // list closes, and once the undo commits the closed list shows that order as not delivered. Harmless: no figure is wrong,
        // and the goods lie in Gidecekler, free for a new list. No lock is taken on it, for the list row must stay the last one.
        var orders = await DistributionProgress.ReadAsync(db, [list], cancellationToken);
        if (!await AnyToComeAsync(db, orders[list.Id], cancellationToken))
        {
            await CloseAsync(db, list, orders[list.Id], userId, clock, cancellationToken);
        }
    }

    /// <summary>
    /// Whether an order still wants some of what the list has of it and did not give. An order lowered since to what it was given,
    /// over its whole life, is settled though the list has more: the rest goes back to a shelf (K1). Plain reads.
    /// </summary>
    private static async Task<bool> AnyToComeAsync(InventoryDbContext db, IReadOnlyList<ProgressOrder> orders, CancellationToken cancellationToken)
    {
        var waiting = orders.Where(o => !o.IsDone).ToList();
        if (waiting.Count == 0)
        {
            return false;
        }

        var ids = waiting.Select(o => o.OrderId).ToList();
        var goods = await OrderGoods.ReadAsync(db, ids, cancellationToken);
        var wanted = await db.OrderLines.AsNoTracking().Where(l => ids.Contains(l.OrderId))
            .ToDictionaryAsync(l => (l.OrderId, l.ProductId), l => l.Quantity ?? 0m, cancellationToken);
        return waiting.Any(o => o.Undelivered.Any(p => wanted.GetValueOrDefault((o.OrderId, p)) > goods.GetValueOrDefault((o.OrderId, p)).Delivered));
    }

    /// <summary>
    /// Closes a list this transaction has locked and frees its orders for another one. The time is the server's, taken under the lock:
    /// a delivery that is still being written took its own before, and is the list's. A clock that was set back meanwhile must not
    /// leave out what the list shows (<paramref name="orders"/>, read under the lock), so it closes no earlier than that.
    /// </summary>
    public static async Task CloseAsync(
        InventoryDbContext db, DistributionList list, IReadOnlyList<ProgressOrder> orders, Guid? userId, TimeProvider clock, CancellationToken cancellationToken)
    {
        var at = orders.Select(o => o.LastAt).Append(list.CreatedAt).Append(clock.GetUtcNow()).Max();
        await db.DistributionLists.Where(l => l.Id == list.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.ClosedAt, at).SetProperty(l => l.ClosedBy, userId), cancellationToken);
        await db.DistributionListOrders.Where(o => o.ListId == list.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(o => o.IsOpen, false), cancellationToken);
    }
}
