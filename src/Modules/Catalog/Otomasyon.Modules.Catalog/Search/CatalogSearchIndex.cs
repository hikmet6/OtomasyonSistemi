using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Search;

/// <summary>Reads the search index's data under its read lock.</summary>
internal interface ISearchIndexReader
{
    /// <summary>Runs <paramref name="read"/> on the data under the read lock: it must not wait on anything.</summary>
    T Read<T>(Func<SearchIndexData, T> read);
}

/// <summary>The search index as the search and the tests use it (issue 08).</summary>
internal interface ICatalogSearchIndex : ISearchIndexReader
{
    bool IsReady { get; }

    /// <summary>Waits until the first build is done; false when <paramref name="timeout"/> passes first.</summary>
    Task<bool> WaitReadyAsync(TimeSpan timeout, CancellationToken cancellationToken);

    /// <summary>Reads everything again from the database and swaps it in; searches go on with the old data meanwhile.</summary>
    Task RebuildAsync(CancellationToken cancellationToken = default);

    /// <summary>Compares the index's signature with the database's and rebuilds when they differ or a refresh failed.</summary>
    Task<bool> CheckDriftAsync(CancellationToken cancellationToken = default);

    /// <summary>The index as sorted text lines, to compare with a fresh build.</summary>
    IReadOnlyList<string> Snapshot();

    /// <summary>Waits until the first build and any rebuild under way are done.</summary>
    Task WaitIdleAsync();
}

/// <summary>
/// The catalog in memory for the search (issue 08, ADR 0008): one instance per application (ADR 0006: one application
/// instance), built at startup and kept current by the change feed inside the request that saved. A refresh reads the
/// changed rows again with its own scope; of two refreshes of a card the one that read later wins (tickets). A refresh
/// that fails is logged and marks the index dirty, and the drift check rebuilds it. During a rebuild every refresh is
/// noted and applied once more on the new data after the swap.
/// </summary>
internal sealed partial class CatalogSearchIndex(IServiceScopeFactory scopes, EquivalenceSnapshots snapshots, ILogger<CatalogSearchIndex> logger)
    : ICatalogSearchIndex, ICatalogChangeSubscriber, IDisposable
{
    private readonly ReaderWriterLockSlim gate = new(LockRecursionPolicy.NoRecursion);
    private readonly TaskCompletionSource ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly SemaphoreSlim rebuilding = new(1, 1);
    private readonly Lock touchGate = new();
    private SearchIndexData? data;
    private Touched? touched;
    private long ticket;
    private volatile bool dirty;

    public bool IsReady => ready.Task.IsCompleted;

    public async Task<bool> WaitReadyAsync(TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (IsReady)
        {
            return true;
        }

        await Task.WhenAny(ready.Task, Task.Delay(timeout, cancellationToken));
        cancellationToken.ThrowIfCancellationRequested();
        return IsReady;
    }

    public T Read<T>(Func<SearchIndexData, T> read)
    {
        gate.EnterReadLock();
        try
        {
            return read(data ?? throw new InvalidOperationException("The search index is not built yet."));
        }
        finally
        {
            gate.ExitReadLock();
        }
    }

    public IReadOnlyList<string> Snapshot() => Read(d => d.Describe());

    public async Task WaitIdleAsync()
    {
        await ready.Task;
        await rebuilding.WaitAsync();
        rebuilding.Release();
    }

    public async Task RebuildAsync(CancellationToken cancellationToken = default)
    {
        await rebuilding.WaitAsync(cancellationToken);
        try
        {
            lock (touchGate)
            {
                touched = new Touched();
            }

            Touched? missed;
            try
            {
                var started = Interlocked.Increment(ref ticket);
                SearchIndexData fresh;
                await using (var scope = scopes.CreateAsyncScope())
                {
                    var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
                    snapshots.Invalidate();
                    var dictionary = await snapshots.GetAsync(db, null, null, cancellationToken);
                    var definitions = await SearchIndexLoader.AllDefinitionsAsync(db, dictionary, cancellationToken);
                    var bases = await SearchIndexLoader.BasesAsync(db, null, cancellationToken);
                    var cards = await SearchIndexLoader.CardsAsync(db, null, dictionary, cancellationToken);

                    fresh = new SearchIndexData(dictionary);
                    foreach (var card in cards)
                    {
                        fresh.Upsert(card, started);
                    }

                    fresh.Apply(definitions, started);
                    fresh.SetBases(bases, started);
                }

                Write(_ => data = fresh);
            }
            finally
            {
                // Taken back on failure too, so a failed rebuild leaves nothing that keeps growing (review 08 N6).
                lock (touchGate)
                {
                    (missed, touched) = (touched, null);
                }
            }

            dirty = false;
            ready.TrySetResult();
            if (missed is not null)
            {
                await ApplyAgainAsync(missed);
            }
        }
        finally
        {
            rebuilding.Release();
        }
    }

    public async Task<bool> CheckDriftAsync(CancellationToken cancellationToken = default)
    {
        if (data is null || dirty)
        {
            await RebuildAsync(cancellationToken);
            return true;
        }

        IndexSignature stored;
        IndexDefinitions definitions;
        List<BaseRow> bases;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            stored = await SearchIndexLoader.SignatureAsync(db, cancellationToken);
            definitions = await SearchIndexLoader.AllDefinitionsAsync(db, Read(d => d.Dictionary), cancellationToken);
            bases = await SearchIndexLoader.BasesAsync(db, null, cancellationToken);
        }

        if (Read(d => d.Signature() == stored && d.SameDefinitions(definitions, bases)))
        {
            return false;
        }

        Drifted(logger);
        await RebuildAsync(cancellationToken);
        return true;
    }

    public Task ProductsChangedAsync(IReadOnlyCollection<Guid> productIds) => GuardAsync(() => RefreshCardsAsync(productIds));

    public Task DefinitionsChangedAsync() => GuardAsync(() => RefreshDefinitionsAsync(withBases: false));

    public Task BaseCodeSavedAsync(Guid baseCodeId) => GuardAsync(() => RefreshBasesAsync([baseCodeId]));

    public Task ReferenceDataChangedAsync() => GuardAsync(() => RefreshDefinitionsAsync(withBases: true));

    /// <summary>Whether a refresh failed since the last build (the drift check then rebuilds).</summary>
    internal bool IsDirty => dirty;

    public void Dispose()
    {
        gate.Dispose();
        rebuilding.Dispose();
    }

    private async Task RefreshCardsAsync(IReadOnlyCollection<Guid> ids)
    {
        if (ids.Count == 0 || !Touch(t => t.Cards.UnionWith(ids)))
        {
            return;
        }

        var read = Interlocked.Increment(ref ticket);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var dictionary = Read(d => d.Dictionary);
        var rows = await SearchIndexLoader.CardsAsync(db, ids, dictionary, CancellationToken.None);
        if (Read(d => rows.Any(r => !Knows(d, r))))
        {
            // A category, brand or unit the index has not seen (written without an event, as the defaults loader does).
            // The definitions refresh re-reads every Belirsiz card and these rows are read again below: duplicate work on a
            // rare path, left as it is (review 08 fix round R4).
            await RefreshDefinitionsAsync(withBases: false);
            dictionary = Read(d => d.Dictionary);
            rows = await SearchIndexLoader.CardsAsync(db, ids, dictionary, CancellationToken.None);
        }

        var bases = await SearchIndexLoader.BasesAsync(db, [.. rows.Where(r => r.BaseCodeId is not null).Select(r => r.BaseCodeId!.Value).Distinct()], CancellationToken.None);
        Write(d =>
        {
            foreach (var row in rows)
            {
                d.Upsert(row, read);
            }

            foreach (var gone in ids.Except(rows.Select(r => r.Id)))
            {
                d.Remove(gone, read);
            }

            foreach (var row in bases)
            {
                d.SetBase(row, read);
            }
        });
    }

    private async Task RefreshBasesAsync(IReadOnlyCollection<Guid> ids)
    {
        if (!Touch(t => t.Bases.UnionWith(ids)))
        {
            return;
        }

        var read = Interlocked.Increment(ref ticket);
        await using var scope = scopes.CreateAsyncScope();
        var rows = await SearchIndexLoader.BasesAsync(scope.ServiceProvider.GetRequiredService<CatalogDbContext>(), ids, CancellationToken.None);
        Write(d =>
        {
            foreach (var id in ids.Except(rows.Select(r => r.Id)))
            {
                d.RemoveBase(id, read);
            }

            foreach (var row in rows)
            {
                d.SetBase(row, read);
            }
        });
    }

    /// <summary>
    /// The dictionary, exceptions, groups and the reference data; with <paramref name="withBases"/> every base code too
    /// (size roles). Of two refreshes the later read wins (a ticket, as for cards). A new dictionary reads the Belirsiz
    /// cards again, outside the lock, so their classes and Olası keys follow it (review 08 I3).
    /// </summary>
    private async Task RefreshDefinitionsAsync(bool withBases)
    {
        if (!Touch(t => (t.Definitions, t.Reference) = (true, t.Reference || withBases)))
        {
            return;
        }

        var read = Interlocked.Increment(ref ticket);
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        snapshots.Invalidate();
        var dictionary = await snapshots.GetAsync(db, null, null, CancellationToken.None);
        var definitions = await SearchIndexLoader.AllDefinitionsAsync(db, dictionary, CancellationToken.None);
        var bases = withBases ? await SearchIndexLoader.BasesAsync(db, null, CancellationToken.None) : null;
        var stale = Read(d => ReferenceEquals(d.Dictionary, dictionary) ? [] : d.Cards.Where(c => c.ParseStatus == ParseStatus.Ambiguous).ToList());
        var readAgain = stale.ToDictionary(c => c.Id, c => (From: c, To: SearchIndexLoader.ReadAgain(c, dictionary)));
        Write(d =>
        {
            d.Apply(definitions, read, readAgain);
            if (bases is not null)
            {
                d.SetBases(bases, read);
            }
        });
    }

    private static bool Knows(SearchIndexData data, CardRow row) =>
        data.Categories.ContainsKey(row.CategoryId) && data.Brands.ContainsKey(row.BrandId) && data.Units.ContainsKey(row.UnitId)
        && data.Dictionary.Category(row.CategoryId) is not null && data.Dictionary.BrandNames.ContainsKey(row.BrandId);

    /// <summary>Notes a refresh for a rebuild under way; false when there is no data to refresh yet (the first build reads it).</summary>
    private bool Touch(Action<Touched> note)
    {
        lock (touchGate)
        {
            if (touched is { } open)
            {
                note(open);
            }
        }

        return data is not null;
    }

    /// <summary>The refreshes noted during a rebuild, again on the new data; each guarded, so a failure marks the index dirty (review 08 M6).</summary>
    private async Task ApplyAgainAsync(Touched missed)
    {
        if (missed.Reference || missed.Definitions)
        {
            await GuardAsync(() => RefreshDefinitionsAsync(missed.Reference));
        }

        if (missed.Bases.Count > 0)
        {
            await GuardAsync(() => RefreshBasesAsync(missed.Bases));
        }

        if (missed.Cards.Count > 0)
        {
            await GuardAsync(() => RefreshCardsAsync(missed.Cards));
        }
    }

    private void Write(Action<SearchIndexData> write)
    {
        gate.EnterWriteLock();
        try
        {
            write(data!);
        }
        finally
        {
            gate.ExitWriteLock();
        }
    }

    private async Task GuardAsync(Func<Task> refresh)
    {
        try
        {
            await refresh();
        }
        catch (Exception exception)
        {
            dirty = true;
            RefreshFailed(logger, exception);
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "The search index could not take a catalog change; it is rebuilt at the next drift check.")]
    private static partial void RefreshFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The search index differed from the catalog tables; it is rebuilt.")]
    private static partial void Drifted(ILogger logger);

    private sealed class Touched
    {
        public HashSet<Guid> Cards { get; } = [];

        public HashSet<Guid> Bases { get; } = [];

        public bool Definitions { get; set; }

        public bool Reference { get; set; }
    }
}

/// <summary>Builds the search index at startup, in the background, and checks it for drift every five minutes.</summary>
internal sealed partial class CatalogSearchIndexService(ICatalogSearchIndex index, ILogger<CatalogSearchIndexService> logger) : BackgroundService
{
    public static readonly TimeSpan DriftInterval = TimeSpan.FromMinutes(5);

    private static readonly TimeSpan Retry = TimeSpan.FromSeconds(30);

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while (!index.IsReady && !stoppingToken.IsCancellationRequested)
        {
            try
            {
                var started = System.Diagnostics.Stopwatch.StartNew();
                await index.RebuildAsync(stoppingToken);
                Built(logger, started.ElapsedMilliseconds);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                Failed(logger, exception);
                await DelayAsync(Retry, stoppingToken);
            }
        }

        using var timer = new PeriodicTimer(DriftInterval);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                try
                {
                    await index.CheckDriftAsync(stoppingToken);
                }
                catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
                {
                    Failed(logger, exception);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(delay, cancellationToken);
        }
        catch (OperationCanceledException)
        {
            // Stopping.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The search index is built in {Milliseconds} ms.")]
    private static partial void Built(ILogger logger, long milliseconds);

    [LoggerMessage(Level = LogLevel.Error, Message = "The search index could not be built or checked; it is tried again.")]
    private static partial void Failed(ILogger logger, Exception exception);
}
