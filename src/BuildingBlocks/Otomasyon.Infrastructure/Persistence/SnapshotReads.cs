using System.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// Several queries that see the database as it stood at the first of them, in one SNAPSHOT transaction: the pages of an export
/// (ADR 0013) or the one answer of a screen (T2-07). SQL Server keeps the isolation level on the connection when the transaction
/// is over, and the pool, which every module shares, does not set it back; an update that waits for another would then fail with
/// error 3960 instead of seeing what the other wrote. So the level is set back however the reading ends (E-5): after its last
/// page, or with the scope when it was refused, cancelled or failed midway.
/// </summary>
public sealed class SnapshotReads<TContext>(TContext db) : IAsyncDisposable
    where TContext : DbContext
{
    // The transaction and the open connection are this object's, not of somebody who was reading in one already.
    private bool begun;

    public async Task BeginAsync(CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return;
        }

        // Held open, so that the level is set back on the connection it was changed on.
        await db.Database.OpenConnectionAsync(cancellationToken);
        begun = true;
        await db.Database.BeginTransactionAsync(IsolationLevel.Snapshot, cancellationToken);
    }

    public async Task EndAsync(CancellationToken cancellationToken)
    {
        if (begun && db.Database.CurrentTransaction is { } transaction)
        {
            await transaction.CommitAsync(cancellationToken);
        }

        await DisposeAsync();
    }

    /// <summary>One page of a source that is read page by page: the first one begins the snapshot, one that is not full ends it.</summary>
    public async Task<IReadOnlyList<IReadOnlyList<object?>>> PageAsync(
        int take, Func<Task<IReadOnlyList<IReadOnlyList<object?>>>> read, CancellationToken cancellationToken)
    {
        await BeginAsync(cancellationToken);
        var page = await read();
        if (page.Count < take)
        {
            await EndAsync(cancellationToken);
        }

        return page;
    }

    /// <summary>One answer from several queries; inside a snapshot that has begun it reads in that one.</summary>
    public async Task<T> ReadAsync<T>(Func<Task<T>> read, CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            return await read();
        }

        try
        {
            await BeginAsync(cancellationToken);
            var answer = await read();
            await EndAsync(cancellationToken);
            return answer;
        }
        finally
        {
            await DisposeAsync();
        }
    }

    /// <summary>Ends what is still open and gives the connection back as it was. It hides no error of the reading: it has none of its own.</summary>
    public async ValueTask DisposeAsync()
    {
        if (!begun)
        {
            return;
        }

        begun = false;
        try
        {
            if (db.Database.CurrentTransaction is { } transaction)
            {
                await transaction.DisposeAsync();
            }

            await db.Database.ExecuteSqlRawAsync("SET TRANSACTION ISOLATION LEVEL READ COMMITTED", CancellationToken.None);
        }
        catch (Exception)
        {
            // Cut off, most likely. The pool may not hand it out as it is: with its pool cleared it is closed for good below.
            SqlConnection.ClearPool((SqlConnection)db.Database.GetDbConnection());
        }
        finally
        {
            await db.Database.CloseConnectionAsync();
        }
    }
}
