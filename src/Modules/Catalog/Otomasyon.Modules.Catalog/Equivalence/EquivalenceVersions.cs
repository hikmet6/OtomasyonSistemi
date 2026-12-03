using System.Globalization;
using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// The cards a change can re-key: those of a category subtree, of one brand or of every brand. A null scope list
/// means every card (a full recompute, the defaults, a belt profile code).
/// </summary>
internal sealed record EquivalenceScope(Guid CategoryId, Guid? BrandId);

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
/// Raises <see cref="EquivalenceState.Version"/> in the transaction of a change that can change keys. Cards outside
/// the change's scope that were current are moved to the new version at once, so the recompute reads only the cards
/// the change can reach.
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
        signal.Notify();
        feed.DefinitionsChanged();
        return null;
    }

    /// <summary>Raises the version inside the current transaction; the caller commits and then <see cref="EquivalenceSignal.Notify"/>.</summary>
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

        if (scope is null)
        {
            return version;
        }

        var parents = await db.Categories.AsNoTracking().Select(c => new { c.Id, c.ParentId }).ToListAsync(cancellationToken);
        var children = parents.Where(c => c.ParentId is not null).ToLookup(c => c.ParentId!.Value, c => c.Id);
        var parameter = Expression.Parameter(typeof(Product), "p");
        Expression reached = Expression.Constant(false);
        foreach (var part in scope)
        {
            var subtree = Subtree(part.CategoryId, children);
            var brand = part.BrandId;
            Expression<Func<Product, bool>> one = p => subtree.Contains(p.CategoryId) && (brand == null || p.BrandId == brand);
            reached = Expression.OrElse(reached, new Rebind(one.Parameters[0], parameter).Visit(one.Body));
        }

        var outside = Expression.Lambda<Func<Product, bool>>(Expression.Not(reached), parameter);
        var previous = version - 1;
        await db.Products
            .Where(p => p.KeyVersion == previous)
            .Where(outside)
            .ExecuteUpdateAsync(s => s.SetProperty(p => p.KeyVersion, version), cancellationToken);
        return version;
    }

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

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
    }
}
