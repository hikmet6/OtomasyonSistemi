using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>
/// Closes distribution lists (T2-09, K7), inside a transaction of the caller. The list row is the last lock of the one lock order
/// (<see cref="Orders.AllocationStore"/>, step 9): whoever holds it takes nothing more than the list's own rows, reads without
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
