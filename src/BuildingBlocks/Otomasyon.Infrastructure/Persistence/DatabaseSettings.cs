using Microsoft.Data.SqlClient;

namespace Otomasyon.Infrastructure.Persistence;

/// <summary>
/// The database options the code counts on (T1-18). EF switches the first one on when it makes the database, and nothing does when a
/// script made it or another server's backup was restored.
/// </summary>
public static class DatabaseSettings
{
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
