using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.SharedKernel;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// Fills the search key (<see cref="SearchText.Fold(string?, int)"/>) of rows saved before the key column existed. The migration
/// that adds the column leaves it empty, because SQL cannot run the fold; each module calls this from its startup
/// initializer, right after its migrations. Rows are updated one by one with a plain UPDATE, so the audit fields
/// stay as they were and the work is skipped once no empty key is left.
/// </summary>
public static class SearchKeyBackfill
{
    /// <summary>
    /// Folds <paramref name="sourceProperty"/> into <paramref name="keyProperty"/> for every row of
    /// <typeparamref name="TEntity"/> whose key is empty, oldest first (<c>CreatedAt</c>), each key cut to the column's
    /// length. When two folded names collide under a unique search-key index the oldest row keeps the key; the newer one
    /// keeps the empty key and is logged, and renaming it on its screen sets the key.
    /// </summary>
    public static async Task FoldAsync<TEntity>(
        DbContext db, string sourceProperty, string keyProperty, ILogger logger, CancellationToken cancellationToken)
        where TEntity : class
    {
        var maxLength = db.Model.FindEntityType(typeof(TEntity))?.FindProperty(keyProperty)?.GetMaxLength()
            ?? throw new InvalidOperationException($"{typeof(TEntity).Name}.{keyProperty} is not a mapped column with a maximum length.");
        var pending = await db.Set<TEntity>()
            .Where(e => EF.Property<string>(e, keyProperty) == string.Empty)
            .OrderBy(e => EF.Property<DateTimeOffset>(e, "CreatedAt")).ThenBy(e => EF.Property<Guid>(e, "Id"))
            .Select(e => new { Id = EF.Property<Guid>(e, "Id"), Source = EF.Property<string>(e, sourceProperty) })
            .ToListAsync(cancellationToken);

        foreach (var row in pending)
        {
            var key = SearchText.Fold(row.Source, maxLength);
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
                    "{Entity} {Id} named '{Name}' has the same search key as an older record; it stays unsearchable by name until it is renamed.",
                    typeof(TEntity).Name, row.Id, row.Source);
            }
            catch (Exception exception) when (IsTooLong(exception))
            {
                logger.LogWarning(
                    "{Entity} {Id} named '{Name}' could not get its search key; it stays unsearchable by name until it is renamed.",
                    typeof(TEntity).Name, row.Id, row.Source);
            }
        }
    }

    private static bool IsDuplicateKey(Exception exception) =>
        (exception as SqlException ?? exception.InnerException as SqlException) is { } sql && SqlErrors.IsUniqueViolation(sql);

    // Defensive: the key is already cut to the column, but a column changed by hand must not stop the startup.
    private static bool IsTooLong(Exception exception) =>
        (exception as SqlException ?? exception.InnerException as SqlException) is { Number: 2628 or 8152 };
}
