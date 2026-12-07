using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Writing;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Re-keys one batch of cards stamped with an older version than the dictionary's, and derives their base code as a
/// save does (review 07 I8): a card whose full code now reads to a base code gets that one, opened once when its
/// category does not have it yet (S3). A card whose base code still cannot be read keeps the one it has.
/// </summary>
internal sealed partial class EquivalenceRecomputer(
    CatalogDbContext db, EquivalenceSnapshots snapshots, BaseCodeWriter baseCodes, ICatalogChangeFeed feed, ILogger<EquivalenceRecomputer> logger)
{
    public const int BatchSize = 500;

    /// <summary>
    /// What one batch did: the cards re-keyed, or a card edited meanwhile (the batch is read again), and the last card it
    /// read (null: no pending card after <c>after</c>), where the next batch goes on.
    /// </summary>
    public readonly record struct BatchResult(int Recomputed, bool Conflict, Guid? LastId);

    /// <summary>Re-keys up to <paramref name="size"/> pending cards whose id comes after <paramref name="after"/> (all when null).</summary>
    public async Task<BatchResult> RunBatchAsync(Guid? after, int size, CancellationToken cancellationToken)
    {
        var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        var products = await PendingAsync(after, size, cancellationToken);
        if (products.Count == 0)
        {
            return new(0, false, null);
        }

        var last = products[^1].Id;

        // A category or brand written straight to the database is not in the snapshot yet.
        if (products.Any(p => dictionary.Category(p.CategoryId) is null || !dictionary.BrandNames.ContainsKey(p.BrandId)))
        {
            snapshots.Invalidate();
            dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
        }

        try
        {
            await DeriveBaseCodesAsync(products.Select(p => (p, Rekey(p, dictionary))).ToList(), cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            // A card was saved by hand meanwhile; that save wrote its own key, the rest are read again.
            db.ChangeTracker.Clear();
            return new(0, true, after);
        }
        catch (Exception exception) when (exception is not OperationCanceledException)
        {
            // One card the database or the parser refuses must not stop the queue (review 07 I4): card by card.
            db.ChangeTracker.Clear();
            return (await OneByOneAsync(products.Select(p => p.Id).ToList(), dictionary, cancellationToken)) with { LastId = last };
        }

        db.ChangeTracker.Clear();
        await feed.ProductsRecomputedAsync(products.Select(p => p.Id).ToList());
        return new(products.Count, false, last);
    }

    private DesignationParse Rekey(Product product, EquivalenceDictionary dictionary)
    {
        var parse = DesignationParser.Parse(product.Designation, product.CategoryId, product.BrandId, dictionary);
        ProductEquivalence.Apply(product, parse, dictionary.Version, db);
        return parse;
    }

    /// <summary>
    /// Sets each card's base code to the one its full code reads to, looked up for the whole batch at once and opened
    /// once per category and code. A base code that cannot be opened (a passive belt profile) leaves the card's own;
    /// its next save explains why.
    /// </summary>
    private async Task DeriveBaseCodesAsync(IReadOnlyList<(Product Product, DesignationParse Parse)> cards, CancellationToken cancellationToken)
    {
        var derivable = cards.Where(c => c.Parse is { BaseCode: not null, BaseCodeDerivable: true }).ToList();
        if (derivable.Count == 0)
        {
            return;
        }

        var categories = derivable.Select(c => c.Product.CategoryId).Distinct().ToList();
        var canonicals = derivable.Select(c => c.Parse.BaseCode!).Distinct(StringComparer.Ordinal).ToList();
        var known = (await db.BaseCodes.AsNoTracking()
                .Where(b => categories.Contains(b.CategoryId) && canonicals.Contains(b.CanonicalCode))
                .Select(b => new { b.Id, b.CategoryId, b.CanonicalCode })
                .ToListAsync(cancellationToken))
            .ToDictionary(b => (b.CategoryId, b.CanonicalCode), b => b.Id);

        foreach (var (product, parse) in derivable)
        {
            var key = (product.CategoryId, parse.BaseCode!);
            if (!known.TryGetValue(key, out var id))
            {
                var opened = await baseCodes.AddAsync(new SaveBaseCodeRequest(parse.BeltCode ?? parse.BaseCode!, product.CategoryId), cancellationToken);
                if (opened.Value is not { } baseCode)
                {
                    continue;
                }

                id = baseCode.Id;
                known[key] = id;
            }

            product.BaseCodeId = id;
        }
    }

    /// <summary>
    /// Re-keys the cards one at a time. A card that still fails is marked Belirsiz at this version, without its affix
    /// rows, so the queue moves on; a card even that fails for stays pending and is logged.
    /// </summary>
    private async Task<BatchResult> OneByOneAsync(IReadOnlyList<Guid> ids, EquivalenceDictionary dictionary, CancellationToken cancellationToken)
    {
        var done = new List<Guid>();
        var conflict = false;
        foreach (var id in ids)
        {
            try
            {
                var product = await db.Products.Include(p => p.Affixes).SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
                if (product is not null)
                {
                    await DeriveBaseCodesAsync([(product, Rekey(product, dictionary))], cancellationToken);
                    await db.SaveChangesAsync(cancellationToken);
                }

                done.Add(id);
            }
            catch (DbUpdateConcurrencyException)
            {
                conflict = true;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                db.ChangeTracker.Clear();
                CardFailed(logger, id, exception);
                if (await MarkUnreadableAsync(id, dictionary.Version, cancellationToken))
                {
                    done.Add(id);
                }
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }

        if (done.Count > 0)
        {
            await feed.ProductsRecomputedAsync(done);
        }

        return new(done.Count, conflict && done.Count == 0, null);
    }

    private async Task<bool> MarkUnreadableAsync(Guid id, long version, CancellationToken cancellationToken)
    {
        try
        {
            await db.Products.Where(p => p.Id == id).ExecuteUpdateAsync(
                s => s.SetProperty(p => p.ParseStatus, ParseStatus.Ambiguous).SetProperty(p => p.EquivalenceKey, (string?)null).SetProperty(p => p.KeyVersion, version),
                cancellationToken);
            return true;
        }
        catch (DbException exception)
        {
            CardStuck(logger, id, exception);
            return false;
        }
    }

    private Task<List<Product>> PendingAsync(Guid? after, int size, CancellationToken cancellationToken) =>
        EquivalenceVersions.Pending(db).Where(p => after == null || p.Id.CompareTo(after.Value) > 0).Include(p => p.Affixes)
            .OrderBy(p => p.Id)
            .Take(size)
            .AsSplitQuery()
            .ToListAsync(cancellationToken);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Card {ProductId} could not be re-keyed; it is marked Belirsiz.")]
    private static partial void CardFailed(ILogger logger, Guid productId, Exception exception);

    [LoggerMessage(Level = LogLevel.Error, Message = "Card {ProductId} could not be re-keyed or marked; it stays pending.")]
    private static partial void CardStuck(ILogger logger, Guid productId, Exception exception);
}

/// <summary>
/// The background recompute: wakes on <see cref="EquivalenceSignal"/>, once a minute and at start-up (cards written
/// before the engine are Bekliyor), and re-keys pending cards (<see cref="EquivalenceVersions.Pending"/>) in batches
/// until none is left. The reach rows are the queue, so a crash or a lost signal only delays the work.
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

    /// <summary>
    /// Re-keys every pending card; one run at a time. Returns how many cards were re-keyed. Each batch goes on from the
    /// last card the one before read (fix-round N7), so the run does not read the done cards again and a card that stays
    /// pending does not stop the cards after it. At the end the run starts once more from the first card when the pass
    /// re-keyed any, for the cards that became pending behind it.
    /// </summary>
    internal async Task<int> RunPendingAsync(CancellationToken cancellationToken, int batchSize = EquivalenceRecomputer.BatchSize)
    {
        await running.WaitAsync(cancellationToken);
        try
        {
            var total = 0;
            var conflicts = 0;
            Guid? after = null;
            var progress = false;
            while (true)
            {
                await using var scope = scopes.CreateAsyncScope();
                var batch = await scope.ServiceProvider.GetRequiredService<EquivalenceRecomputer>().RunBatchAsync(after, batchSize, cancellationToken);
                if (batch.Conflict)
                {
                    if (++conflicts > MaxConflicts)
                    {
                        return total;
                    }

                    continue;
                }

                if (batch.LastId is not { } last)
                {
                    if (after is null || !progress)
                    {
                        return total;
                    }

                    (after, progress) = (null, false);
                    continue;
                }

                total += batch.Recomputed;
                progress |= batch.Recomputed > 0;
                after = last;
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
