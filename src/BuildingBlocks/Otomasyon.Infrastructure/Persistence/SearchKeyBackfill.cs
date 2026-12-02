using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.SharedKernel;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// Fills the search key (<see cref="SearchText.Fold"/>) of rows saved before the key column existed. The migration
/// that adds the column leaves it empty, because SQL cannot run the fold; each module calls this from its startup
/// initializer, right after its migrations. Rows are updated one by one with a plain UPDATE, so the audit fields
/// stay as they were and the work is skipped once no empty key is left.
/// </summary>
public static class SearchKeyBackfill
{
    /// <summary>
    /// Folds <paramref name="sourceProperty"/> into <paramref name="keyProperty"/> for every row of
    /// <typeparamref name="TEntity"/> whose key is empty. A row whose folded name collides with another row's under
    /// a unique search-key index keeps the empty key and is logged; renaming it on its screen sets the key.
    /// </summary>
    public static async Task FoldAsync<TEntity>(
        DbContext db, string sourceProperty, string keyProperty, ILogger logger, CancellationToken cancellationToken)
        where TEntity : class
    {
        var pending = await db.Set<TEntity>()
            .Where(e => EF.Property<string>(e, keyProperty) == string.Empty)
            .Select(e => new { Id = EF.Property<Guid>(e, "Id"), Source = EF.Property<string>(e, sourceProperty) })
            .ToListAsync(cancellationToken);

        foreach (var row in pending)
        {
            var key = SearchText.Fold(row.Source);
            if (key.Length == 0)
            {
                continue;
            }

            try
            {
                await db.Set<TEntity>()
                    .Where(e => EF.Property<Guid>(e, "Id") == row.Id)
                    .ExecuteUpdateAsync(set => set.SetProperty(e => EF.Property<string>(e, keyProperty), key), cancellationToken);
            }
            catch (Exception exception) when (IsDuplicateKey(exception))
            {
                logger.LogWarning(
                    "{Entity} {Id} named '{Name}' has the same search key as another record; it stays unsearchable by name until it is renamed.",
                    typeof(TEntity).Name, row.Id, row.Source);
            }
        }
    }

    private static bool IsDuplicateKey(Exception exception) =>
        (exception as SqlException ?? exception.InnerException as SqlException) is { Number: 2601 or 2627 };
}
