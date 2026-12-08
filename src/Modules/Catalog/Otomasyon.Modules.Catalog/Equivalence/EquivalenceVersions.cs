using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The cards a change can re-key: those of a category subtree (null: every category), of one brand or of every brand.
/// A null scope list means every card (a full recompute, the defaults).
/// </summary>
internal sealed record EquivalenceScope(Guid? CategoryId, Guid? BrandId);

/// <summary>Wakes the background recompute; the version row says what is pending, so a lost signal only delays it.</summary>
internal sealed class EquivalenceSignal
{
    private readonly SemaphoreSlim pending = new(0, 1);

    public void Notify()
    {
        if (pending.CurrentCount == 0)
        {
            try
            {
                pending.Release();
            }
            catch (SemaphoreFullException)
            {
                // Already signalled.
            }
        }
    }

    public Task<bool> WaitAsync(TimeSpan timeout, CancellationToken cancellationToken) => pending.WaitAsync(timeout, cancellationToken);
}

/// <summary>
/// Raises <see cref="EquivalenceState.Version"/> in the transaction of a change that can change keys and records which
/// cards the change reaches, so the recompute reads only those.
/// </summary>
internal sealed class EquivalenceVersions(CatalogDbContext db, EquivalenceSignal signal, ICatalogChangeFeed feed)
{
    public async Task<long> CurrentAsync(CancellationToken cancellationToken) =>
        await db.EquivalenceStates.AsNoTracking().Where(s => s.Id == EquivalenceState.SingleId).Select(s => s.Version).SingleAsync(cancellationToken);

    /// <summary>
    /// Saves the tracked changes and raises the version in one transaction; <paramref name="save"/> returns the error that
    /// stops the change, if any (then nothing is written).
    /// </summary>
    public async Task<TError?> SaveAndRaiseAsync<TError>(
        Func<Task<TError?>> save, IReadOnlyList<EquivalenceScope>? scope, CancellationToken cancellationToken)
        where TError : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        if (await save() is { } problem)
        {
            return problem;
        }

        await RaiseAsync(scope, cancellationToken);
        await transaction.CommitAsync(cancellationToken);

        // The search index takes the new dictionary before the recompute wakes, so the cards it re-keys are read with it
        // (review 08 I3).
        await feed.DefinitionsChangedAsync();
        signal.Notify();
        return null;
    }

    /// <summary>
    /// Raises the version inside the current transaction and raises its reach (<see cref="EquivalenceReach"/>) to it; no
    /// card row is written. The version row's lock, held to the commit, makes raises one at a time, so the upsert of a
    /// reach cannot race; the reach's version still only goes up, so a raise outside a transaction cannot lower it
    /// (fix-round 2 review R4). The caller commits and then <see cref="EquivalenceSignal.Notify"/>.
    /// </summary>
    public async Task<long> RaiseAsync(IReadOnlyList<EquivalenceScope>? scope, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"UPDATE [{CatalogDbContext.Schema}].[EquivalenceStates] SET [Version] = [Version] + 1 OUTPUT inserted.[Version] WHERE [Id] = {EquivalenceState.SingleId}";
        command.Transaction = db.Database.CurrentTransaction?.GetDbTransaction();
        await db.Database.OpenConnectionAsync(cancellationToken);
        long version;
        try
        {
            version = Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }

        var reach = new HashSet<(Guid? CategoryId, Guid? BrandId)>();
        if (scope is null)
        {
            reach.Add((null, null));
        }
        else
        {
            var parents = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToListAsync(cancellationToken);
            var children = parents.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value, c => c.Id);
            foreach (var part in scope)
            {
                if (part.CategoryId is not { } category)
                {
                    reach.Add((null, part.BrandId));
                    continue;
                }

                foreach (var id in Subtree(category, children))
                {
                    reach.Add((id, part.BrandId));
                }
            }
        }

        var now = DateTimeOffset.UtcNow;
        foreach (var (category, brand) in reach)
        {
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""
                UPDATE [catalog].[EquivalenceReaches]
                SET [Version] = CASE WHEN [Version] < {version} THEN {version} ELSE [Version] END, [ChangedAt] = {now}
                WHERE (([CategoryId] IS NULL AND {category} IS NULL) OR [CategoryId] = {category})
                    AND (([BrandId] IS NULL AND {brand} IS NULL) OR [BrandId] = {brand});
                IF @@ROWCOUNT = 0
                    INSERT INTO [catalog].[EquivalenceReaches] ([Version], [CategoryId], [BrandId], [ChangedAt]) VALUES ({version}, {category}, {brand}, {now});
                """,
                cancellationToken);
        }

        return version;
    }

    /// <summary>
    /// The cards whose key may be out of date: never computed (Bekliyor: written before the engine, or straight to the
    /// database), or covered by a reach newer than their key (review 07 I2). A card is covered by four reaches at most:
    /// its category and brand, its category, its brand, and everything. Each is one seek on the reach index, so the cost
    /// does not grow with the number of reach rows (fix-round 2 review R1).
    /// </summary>
    public static IQueryable<Product> Pending(CatalogDbContext db) =>
        db.Products.Where(p => p.ParseStatus == Contracts.ParseStatus.Pending
            || db.EquivalenceReaches.Any(r => r.CategoryId == p.CategoryId && r.BrandId == p.BrandId && r.Version > p.KeyVersion)
            || db.EquivalenceReaches.Any(r => r.CategoryId == p.CategoryId && r.BrandId == null && r.Version > p.KeyVersion)
            || db.EquivalenceReaches.Any(r => r.CategoryId == null && r.BrandId == p.BrandId && r.Version > p.KeyVersion)
            || db.EquivalenceReaches.Any(r => r.CategoryId == null && r.BrandId == null && r.Version > p.KeyVersion));

    /// <summary>The cards a belt profile change can re-key: those of the belt-scheme categories (their codes are read with the profiles).</summary>
    public async Task<IReadOnlyList<EquivalenceScope>> BeltScopeAsync(CancellationToken cancellationToken) =>
        await db.Categories.AsNoTracking().Where(c => c.CodeScheme == Contracts.CodeScheme.Belt).Select(c => new EquivalenceScope(c.Id, null)).ToListAsync(cancellationToken);

    public void Notify() => signal.Notify();

    private static List<Guid> Subtree(Guid root, ILookup<Guid, Guid> children)
    {
        var result = new List<Guid> { root };
        for (var i = 0; i < result.Count; i++)
        {
            result.AddRange(children[result[i]].Where(c => !result.Contains(c)));
        }

        return result;
    }
}
