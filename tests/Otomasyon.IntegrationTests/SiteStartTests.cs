using System.Net;
using Microsoft.Data.SqlClient;
using Otomasyon.Infrastructure.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>What stops the start on the server (T1-18), so a wrong setting is seen at once and not by the first user.</summary>
public sealed class SiteStartTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("stok.example.com.tr")]
    [InlineData("http://stok.example.com.tr")]
    [InlineData("https://stok.example.com.tr/stok")]
    [InlineData("https://stok.example.com.tr/?a=1")]
    public async Task Without_the_public_address_it_does_not_start(string? origin) =>
        await RefusesAsync(new Factory(_ => [("Site:Origin", origin)]), "Site:Origin");

    [Fact]
    public async Task Without_a_folder_for_the_keys_it_does_not_start()
    {
        await RefusesAsync(new Factory(_ => [("DataProtection:KeysPath", null)]), "DataProtection:KeysPath");
        await RefusesAsync(new Factory(_ => [("DataProtection:KeysPath", "keys")]), "DataProtection:KeysPath");
        await RefusesAsync(new Factory(keys => [("DataProtection:KeysPath", Path.Combine(keys, "yok"))]), "DataProtection:KeysPath");
    }

    [Fact]
    public async Task With_a_folder_it_cannot_write_to_it_does_not_start() =>
        await RefusesAsync(
            new Factory(keys =>
            {
                // Stands in for a folder of another user: here a file has the place of the folder.
                var file = Path.Combine(keys, "dosya");
                File.WriteAllText(file, string.Empty);
                return [("DataProtection:KeysPath", file)];
            }),
            "DataProtection:KeysPath");

    [Fact]
    public async Task With_a_database_made_without_row_versions_for_reads_it_does_not_start()
    {
        // As a script or a restore may leave it: CREATE DATABASE does not switch it on, only EF does.
        var factory = new Factory(_ => []);
        await ExecuteAsync(new SqlConnectionStringBuilder(factory.DatabaseConnection) { InitialCatalog = "master" }.ConnectionString,
            $"CREATE DATABASE [{new SqlConnectionStringBuilder(factory.DatabaseConnection).InitialCatalog}]");

        await RefusesAsync(factory, "READ_COMMITTED_SNAPSHOT ON");
    }

    [Fact]
    public async Task A_database_whose_snapshot_reads_were_switched_off_is_refused_and_one_as_made_here_is_not()
    {
        await using var factory = new OtomasyonApiFactory();
        using var client = factory.CreateClient();
        await DatabaseSettings.RequireRowVersionsAsync(factory.DatabaseConnection, Ct);
        await ExecuteAsync(factory.DatabaseConnection, "ALTER DATABASE CURRENT SET ALLOW_SNAPSHOT_ISOLATION OFF");

        var refusal = await Assert.ThrowsAsync<InvalidOperationException>(() => DatabaseSettings.RequireRowVersionsAsync(factory.DatabaseConnection, Ct));

        Assert.Contains("ALLOW_SNAPSHOT_ISOLATION ON", refusal.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("READ_COMMITTED_SNAPSHOT ON", refusal.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Development_needs_none_of_these_settings()
    {
        await using var factory = new OtomasyonApiFactory();
        using var client = factory.CreateClient();

        using var health = await client.GetAsync("/api/health", Ct);

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.False(health.Headers.Contains("Strict-Transport-Security"));
    }

    private static async Task RefusesAsync(Factory factory, string named)
    {
        await using (factory)
        {
            var refusal = Assert.ThrowsAny<Exception>(() => factory.Address);
            Assert.Contains(named, refusal.ToString(), StringComparison.Ordinal);
        }
    }

    private static async Task ExecuteAsync(string connectionString, string sql)
    {
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(Ct);
    }

    private sealed class Factory(Func<string, IEnumerable<(string, string?)>> settings) : SiteApiFactory
    {
        protected override IEnumerable<(string Key, string? Value)> Settings => settings(KeysPath);
    }
}
