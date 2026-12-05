using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Drops the dictionary snapshot after a save that changes a category, a brand, a belt profile, a class relation or a
/// base-code pair: the parse and the equivalents read them (the category chain and mode, brand names, profile codes, the
/// conditional relations and pairs) but not all of them raise the version (review 07 I3). One place for every
/// writer, so a new save path cannot forget it.
/// </summary>
internal sealed class EquivalenceSourceInterceptor(EquivalenceSnapshots snapshots) : SaveChangesInterceptor
{
    private static readonly ConditionalWeakTable<DbContext, object> Marked = [];

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Mark(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Mark(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Release(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Release(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override void SaveChangesFailed(DbContextErrorEventData eventData)
    {
        Release(eventData.Context);
        base.SaveChangesFailed(eventData);
    }

    public override Task SaveChangesFailedAsync(DbContextErrorEventData eventData, CancellationToken cancellationToken = default)
    {
        Release(eventData.Context);
        return base.SaveChangesFailedAsync(eventData, cancellationToken);
    }

    private static void Mark(DbContext? context)
    {
        if (context is not null && context.ChangeTracker.Entries().Any(e =>
                e.State is EntityState.Added or EntityState.Modified or EntityState.Deleted && e.Entity is Category or Brand or BeltProfile or EquivalenceClassRelation or BaseCodeAlias))
        {
            Marked.AddOrUpdate(context, Marked);
        }
    }

    private void Release(DbContext? context)
    {
        if (context is not null && Marked.Remove(context))
        {
            snapshots.Invalidate();
        }
    }
}
