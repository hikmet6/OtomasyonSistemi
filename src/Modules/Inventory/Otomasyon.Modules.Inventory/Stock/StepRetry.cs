using System.Data;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Runs a step that writes no movement, and so has no posting to start it over: of a count, a receipt, a distribution list, a pick
/// list, a transfer or an order, and the writes of a shelf or a storage condition (SOLID-10 B-bug-4, SOLID-09 A4). The lock order
/// keeps deadlocks away (ADR 0010, 0015); this is for the one that comes all the same.
/// </summary>
internal static class StepRetry
{
    /// <summary>
    /// The step opens its own transaction and commits it, or is a single write, and reads or builds every row it writes itself.
    /// One that lost a deadlock was rolled back whole, so it runs again from a clean context, with the posting engine's limit;
    /// after that the answer is <paramref name="busy"/>, which carries <see cref="StockPosting.BusyMessage"/> or the like of it.
    /// Reads for the answer stay out of the step: a step that was committed must not run again.
    /// </summary>
    /// <param name="db">The context the step writes on.</param>
    /// <param name="stepAsync">The step.</param>
    /// <param name="busy">The answer when no attempt is left.</param>
    /// <param name="cancellationToken">Ends the wait between two attempts.</param>
    /// <param name="startsOver">What else than a deadlock makes the step run again; it counts as an attempt like one.</param>
    /// <param name="overtaken">
    /// What makes it run again because somebody else committed first. That is counted apart, up to
    /// <see cref="StockPosting.MaxMovedAttempts"/>, so it does not use up the few attempts meant for deadlocks (ADR 0026).
    /// </param>
    public static async Task<T> RunAsync<T>(
        InventoryDbContext db, Func<Task<T>> stepAsync, T busy, CancellationToken cancellationToken,
        Func<Exception, bool>? startsOver = null, Func<Exception, bool>? overtaken = null)
    {
        var (attempts, moved) = (0, 0);
        while (true)
        {
            try
            {
                return await stepAsync();
            }
            catch (Exception exception) when (StockPosting.IsDeadlock(exception) || startsOver?.Invoke(exception) == true)
            {
                attempts++;
            }
            catch (Exception exception) when (overtaken?.Invoke(exception) == true)
            {
                moved++;
            }

            db.ChangeTracker.Clear();
            if (attempts == StockPosting.MaxAttempts || moved == StockPosting.MaxMovedAttempts)
            {
                return busy;
            }

            await Task.Delay(
                TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * Math.Min(attempts + moved, StockPosting.MaxAttempts)), cancellationToken);
        }
    }

    /// <summary>
    /// The same for a step that is one transaction and says why it refuses: it is committed when <paramref name="writeAsync"/>
    /// answers null, and rolled back with a refusal. Every attempt begins with a clean context, and none of its rows stay behind.
    /// </summary>
    public static Task<TRefusal?> RunAsync<TRefusal>(
        InventoryDbContext db, Func<CancellationToken, Task<TRefusal?>> writeAsync, TRefusal busy, CancellationToken cancellationToken,
        Func<Exception, bool>? startsOver = null)
        where TRefusal : class =>
        RunAsync<TRefusal?>(
            db,
            async () =>
            {
                db.ChangeTracker.Clear();
                await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, cancellationToken);
                var refused = await writeAsync(cancellationToken);
                if (refused is null)
                {
                    await transaction.CommitAsync(cancellationToken);
                }

                db.ChangeTracker.Clear();
                return refused;
            },
            busy, cancellationToken, startsOver);
}
