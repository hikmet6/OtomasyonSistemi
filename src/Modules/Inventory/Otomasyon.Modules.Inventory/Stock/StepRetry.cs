using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Runs a count or receipt step that writes no movement, and so has no posting to start it over (SOLID-10 B-bug-4). The lock
/// order keeps deadlocks away (ADR 0010, 0015); this is for the one that comes all the same.
/// </summary>
internal static class StepRetry
{
    /// <summary>
    /// The step opens its own transaction, commits it, and builds every row it adds itself. One that lost a deadlock was rolled
    /// back whole, so it runs again from a clean context, with the posting engine's limit; after that the answer is
    /// <paramref name="busy"/>, which carries <see cref="StockPosting.BusyMessage"/>. Reads for the answer stay out of the
    /// step: a step that was committed must not run again.
    /// </summary>
    public static async Task<T> RunAsync<T>(InventoryDbContext db, Func<Task<T>> stepAsync, T busy, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= StockPosting.MaxAttempts; attempt++)
        {
            try
            {
                return await stepAsync();
            }
            catch (Exception exception) when (StockPosting.IsDeadlock(exception))
            {
                db.ChangeTracker.Clear();
            }

            if (attempt < StockPosting.MaxAttempts)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
            }
        }

        return busy;
    }
}
