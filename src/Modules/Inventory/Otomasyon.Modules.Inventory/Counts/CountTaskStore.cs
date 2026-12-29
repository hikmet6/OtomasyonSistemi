using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// The count tasks inside a transaction (T2-05, K17). Whoever opens, joins or closes one, and every step of a count, takes the
/// shelf's row first (<see cref="HoldShelfAsync"/>), then the count, then the task, then its marks; so of two at once the
/// second sees what the first left.
/// </summary>
internal static class CountTaskStore
{
    /// <summary>
    /// Takes the shelf's row exclusively for the transaction: it waits for postings that share-lock it and holds new ones
    /// off, so the shelf does not change while a count step compares or closes, or while goods are marked as not found on it.
    /// </summary>
    public static async Task HoldShelfAsync(InventoryDbContext context, Guid binId, CancellationToken cancellationToken) =>
        await context.Database.SqlQueryRaw<Guid>(
            "SELECT Id AS [Value] FROM inventory.Bins WITH (XLOCK, ROWLOCK, HOLDLOCK) WHERE Id = {0}", binId).ToListAsync(cancellationToken);

    /// <summary>
    /// Closes the shelf's open task, if it has one. The shelf's row must be held. A count that looked at the place earlier (an
    /// area's, finished before its approval) answers only what was asked until then: with <paramref name="answeredUntil"/> a
    /// task opened later stays open, and so does one that got a mark later.
    /// </summary>
    public static Task<int> CloseAsync(
        InventoryDbContext context, Guid binId, CountTaskCloseKind kind, Guid? countId, Guid? by, DateTimeOffset at, CancellationToken cancellationToken,
        DateTimeOffset? answeredUntil = null)
    {
        var misses = context.ShelfMisses;
        return context.CountTasks.Where(t => t.BinId == binId && t.ClosedAt == null
            && (answeredUntil == null || (t.CreatedAt < answeredUntil
                && !misses.Any(m => m.TaskId == t.Id && m.WithdrawnAt == null && m.CreatedAt >= answeredUntil)))).ExecuteUpdateAsync(
            set => set
                .SetProperty(t => t.ClosedAt, at)
                .SetProperty(t => t.ClosedBy, by)
                .SetProperty(t => t.CloseKind, kind)
                .SetProperty(t => t.CountId, countId),
            cancellationToken);
    }
}
