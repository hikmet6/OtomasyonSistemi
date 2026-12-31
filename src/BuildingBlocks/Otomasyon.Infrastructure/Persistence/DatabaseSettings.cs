using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// The database options the code counts on (T1-18). EF switches the first one on when it makes the database, and nothing does when a
/// script made it or another server's backup was restored.
/// </summary>
public static class DatabaseSettings
{
    /// <summary>What SQL Server's client gives an error when no server answered; what a server refuses has a lower class.</summary>
    private const byte NoServer = 20;

    private const int DatabaseMissing = 4060;

    /// <summary>
    /// Waits for a server that does not answer yet, <paramref name="atMost"/> so long; then its error is thrown as ever. Whatever a
    /// server says no to (a wrong password, no such database) is not waited for.
    /// </summary>
    public static async Task WaitForServerAsync(string connectionString, TimeSpan atMost, Action<string> waiting, CancellationToken cancellationToken)
    {
        var start = Stopwatch.GetTimestamp();
        while (true)
        {
            try
            {
                await using var connection = await OpenAsync(connectionString, cancellationToken);
                return;
            }
            catch (SqlException exception) when (exception.Class < NoServer)
            {
                return;
            }
            catch (SqlException exception) when (Stopwatch.GetElapsedTime(start) < atMost)
            {
                waiting(exception.Message);
                await Task.Delay(TimeSpan.FromSeconds(2), cancellationToken);
            }
        }
    }

    /// <summary>The migrations the database holds, of every module; none when there is no database yet.</summary>
    public static async Task<IReadOnlyList<string>> AppliedMigrationsAsync(string connectionString, CancellationToken cancellationToken)
    {
        SqlConnection connection;
        try
        {
            connection = await OpenAsync(connectionString, cancellationToken);
        }
        catch (SqlException exception) when (exception.Number == DatabaseMissing)
        {
            return [];
        }

        await using (connection)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = """
                DECLARE @histories nvarchar(max) = (
                    SELECT STRING_AGG(CAST(N'SELECT [MigrationId] FROM ' + QUOTENAME(SCHEMA_NAME(schema_id)) + N'.' + QUOTENAME(name) AS nvarchar(max)), N' UNION ')
                    FROM sys.tables WHERE name = N'__EFMigrationsHistory');
                IF @histories IS NOT NULL EXEC sp_executesql @histories;
                """;
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            List<string> applied = [];
            while (await reader.ReadAsync(cancellationToken))
            {
                applied.Add(reader.GetString(0));
            }

            return applied;
        }
    }

    /// <summary>Outside the pool, which would remember a failure for the ones that come next.</summary>
    private static async Task<SqlConnection> OpenAsync(string connectionString, CancellationToken cancellationToken)
    {
        var connection = new SqlConnection(new SqlConnectionStringBuilder(connectionString) { Pooling = false }.ConnectionString);
        try
        {
            await connection.OpenAsync(cancellationToken);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }

    /// <summary>
    /// Refuses a database without row versions. Not only slower: the one lock order of the postings (ADR 0016, 0019) lets whoever
    /// holds the last lock read the rest without locks (read committed snapshot); with it off those reads wait for the rows of
    /// others, who may wait for that lock, and a total read while goods move may count them twice or not at all. Without snapshot
    /// isolation every export and Alım Önerisi fails.
    /// </summary>
    public static async Task RequireRowVersionsAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT name, is_read_committed_snapshot_on, snapshot_isolation_state FROM sys.databases WHERE database_id = DB_ID()";
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        await reader.ReadAsync(cancellationToken);
        var name = reader.GetString(0).Replace("]", "]]", StringComparison.Ordinal);
        List<string> missing = [];
        if (!reader.GetBoolean(1))
        {
            missing.Add($"ALTER DATABASE [{name}] SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;");
        }

        if (reader.GetByte(2) != 1)
        {
            missing.Add($"ALTER DATABASE [{name}] SET ALLOW_SNAPSHOT_ISOLATION ON;");
        }

        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                "Otomasyon başlatılmadı: veritabanının satır sürümü ayarı kapalı, bu durumda aynı anda yapılan stok işlemleri güvenli değil. "
                + $"Servis dururken veritabanında çalıştırın, sonra servisi başlatın: {string.Join(' ', missing)}");
        }
    }
}
