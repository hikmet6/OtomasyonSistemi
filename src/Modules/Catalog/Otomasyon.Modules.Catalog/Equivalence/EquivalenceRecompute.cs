using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>Re-keys one batch of cards stamped with an older version than the dictionary's.</summary>
internal sealed class EquivalenceRecomputer(CatalogDbContext db, EquivalenceSnapshots snapshots, ICatalogChangeFeed feed)
{
    public const int BatchSize = 500;

    /// <summary>What one batch did: the cards re-keyed, or a card edited meanwhile (the batch is read again).</summary>
    public readonly record struct BatchResult(int Recomputed, bool Conflict);

    public async Task<BatchResult> RunBatchAsync(CancellationToken cancellationToken)
    {
        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        var products = await PendingAsync(cancellationToken);
        if (products.Count == 0)
        {
            await EquivalenceVersions.PruneAsync(db, cancellationToken);
            return new(0, false);
        }

        // A category or brand written straight to the database is not in the snapshot yet.
        if (products.Any(p => dictionary.Category(p.CategoryId) is null || !dictionary.BrandNames.ContainsKey(p.BrandId)))
        {
            snapshots.Invalidate();
            dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        }

        foreach (var product in products)
        {
            ProductEquivalence.Apply(product, DesignationParser.Parse(product.Designation, product.CategoryId, product.BrandId, dictionary), dictionary.Version, db);
        }

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A card was saved by hand meanwhile; that save wrote its own key, the rest are read again.
            db.ChangeTracker.Clear();
            return new(0, true);
        }

        db.ChangeTracker.Clear();
        feed.ProductsRecomputed(products.Select(p => p.Id).ToList());
        return new(products.Count, false);
    }

    private Task<List<Product>> PendingAsync(CancellationToken cancellationToken) =>
        EquivalenceVersions.Pending(db).Include(p => p.Affixes)
            .OrderBy(p => p.Id)
            .Take(BatchSize)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);
}

/// <summary>
/// The background recompute: wakes on <see cref="EquivalenceSignal"/>, once a minute and at start-up (cards written
/// before the engine are Bekliyor), and re-keys pending cards (<see cref="EquivalenceVersions.Pending"/>) in batches
/// until none is left. The change rows are the queue, so a crash or a lost signal only delays the work.
/// </summary>
internal sealed partial class EquivalenceRecomputeService(IServiceScopeFactory scopes, EquivalenceSignal signal, ILogger<EquivalenceRecomputeService> logger)
    : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(1);

    private const int MaxConflicts = 5;

    private readonly SemaphoreSlim running = new(1, 1);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await RunPendingAsync(stoppingToken);
                await signal.WaitAsync(Interval, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Failed(logger, exception);
                try
                {
                    await Task.Delay(Interval, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    return;
                }
            }
        }
    }

    /// <summary>Re-keys every pending card; one run at a time. Returns how many cards were re-keyed.</summary>
    internal async Task<int> RunPendingAsync(CancellationToken cancellationToken)
    {
        await running.WaitAsync(cancellationToken);
        try
        {
            var total = 0;
            var conflicts = 0;
            while (true)
            {
                await using var scope = scopes.CreateAsyncScope();
                var batch = await scope.ServiceProvider.GetRequiredService<EquivalenceRecomputer>().RunBatchAsync(cancellationToken);
                if (batch.Conflict)
                {
                    if (++conflicts > MaxConflicts)
                    {
                        return total;
                    }

                    continue;
                }

                if (batch.Recomputed == 0)
                {
                    return total;
                }

                total += batch.Recomputed;
            }
        }
        finally
        {
            running.Release();
        }
    }

    public override void Dispose()
    {
        running.Dispose();
        base.Dispose();
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Equivalence recompute failed; it is tried again in a minute.")]
    private static partial void Failed(ILogger logger, Exception exception);
}
