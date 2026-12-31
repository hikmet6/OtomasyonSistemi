using System.Data;
using Microsoft.Data.SqlClient;

namespace Otomasyon.Modules.Jobs;

/// <summary>
/// One job's lock in the database (T2-14, R6), held for the whole run on a connection of its own: it ends with the process,
/// and no second server or process can run the job meanwhile.
/// </summary>
internal sealed class JobLock : IAsyncDisposable
{
    private const int NotGranted = -1;

    private readonly SqlConnection connection;
    private readonly string resource;

    private JobLock(SqlConnection connection, string resource)
    {
        this.connection = connection;
        this.resource = resource;
    }

    /// <summary>The lock, or null when somebody holds it; never waits for it.</summary>
    public static async Task<JobLock?> TryTakeAsync(string connectionString, string jobKey, CancellationToken cancellationToken)
    {
        // Without pooling, closing the connection ends its session, and the lock with it.
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        var resource = $"jobs:{jobKey}";
        try
        {
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "sp_getapplock";
            command.Parameters.AddWithValue("@Resource", resource);
            command.Parameters.AddWithValue("@LockMode", "Exclusive");
            command.Parameters.AddWithValue("@LockOwner", "Session");
            command.Parameters.AddWithValue("@LockTimeout", 0);
            var result = command.Parameters.Add("@Result", SqlDbType.Int);
            result.Direction = ParameterDirection.ReturnValue;
            await command.ExecuteNonQueryAsync(cancellationToken);

            var granted = (int)result.Value;
            if (granted >= 0)
            {
                return new JobLock(connection, resource);
            }

            if (granted != NotGranted)
            {
                throw new InvalidOperationException($"sp_getapplock answered {granted} for {resource}.");
            }
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }

        await connection.DisposeAsync();
        return null;
    }

    public async ValueTask DisposeAsync()
    {
        try
        {
            // The server ends a closed session a moment later; released by name, the lock is free when this returns.
            await using var command = connection.CreateCommand();
            command.CommandType = CommandType.StoredProcedure;
            command.CommandText = "sp_releaseapplock";
            command.Parameters.AddWithValue("@Resource", resource);
            command.Parameters.AddWithValue("@LockOwner", "Session");
            await command.ExecuteNonQueryAsync(CancellationToken.None);
        }
        catch (Exception exception) when (exception is SqlException or InvalidOperationException)
        {
            // The connection is gone, and the lock with it.
        }
        finally
        {
            await connection.DisposeAsync();
        }
    }
}
