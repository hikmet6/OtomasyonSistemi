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

    [Theory]
    [InlineData(null)] // the application's own settings then say "*"
    [InlineData("")]
    [InlineData("*")]
    [InlineData("stok.example.com.tr;*")]
    [InlineData("baska.example.com")]
    public async Task Without_the_sites_own_name_as_the_only_host_it_does_not_start(string? hosts) =>
        await RefusesAsync(new Factory(_ => [("AllowedHosts", hosts)]), "AllowedHosts");

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    public async Task Without_a_database_in_the_settings_it_does_not_start(string connection) =>
        await RefusesAsync(new Factory(_ => [("ConnectionStrings:Otomasyon", connection)]), "ConnectionStrings__Otomasyon");

    /// <summary>An old release on the database a newer one has updated (ADR 0017).</summary>
    [Fact]
    public async Task On_a_database_of_a_newer_version_it_does_not_start()
    {
        await using var first = new OtomasyonApiFactory();
        using (var client = first.CreateClient())
        {
            using var health = await client.GetAsync("/api/health", Ct);
        }

        var known = await DatabaseSettings.AppliedMigrationsAsync(first.DatabaseConnection, Ct);
        await using (var same = new Factory(_ => [("ConnectionStrings:Otomasyon", first.DatabaseConnection)]))
        {
            Assert.NotNull(same.Address); // the same version starts
        }

        foreach (var schema in new[] { "inventory", "reporting" })
        {
            await ExecuteAsync(first.DatabaseConnection,
                $"INSERT INTO [{schema}].[__EFMigrationsHistory] ([MigrationId], [ProductVersion]) VALUES ('29990101000000_New_{schema}', '10.0.0')");
        }

        Assert.True(known.Count > 20, $"{known.Count}");
        await RefusesAsync(new Factory(_ => [("ConnectionStrings:Otomasyon", first.DatabaseConnection)]), "29990101000000_New_inventory, 29990101000000_New_reporting");
    }

    [Fact]
    public async Task It_waits_a_while_for_a_server_that_does_not_answer_and_then_says_why()
    {
        const string nobody = "Server=127.0.0.1,1;Database=Otomasyon;User Id=x;Password=y;Connect Timeout=3;TrustServerCertificate=True";
        List<string> waited = [];

        await Assert.ThrowsAsync<SqlException>(() => DatabaseSettings.WaitForServerAsync(nobody, TimeSpan.FromSeconds(4), waited.Add, Ct));

        Assert.NotEmpty(waited);
        Assert.All(waited, w => Assert.DoesNotContain("Password", w, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task It_does_not_wait_for_what_the_server_refuses()
    {
        await using var neverStarted = new OtomasyonApiFactory();
        var missing = neverStarted.DatabaseConnection;
        List<string> waited = [];

        await DatabaseSettings.WaitForServerAsync(missing, TimeSpan.FromMinutes(1), waited.Add, Ct);

        Assert.Empty(waited);

        // Often and at once: signing in to a database that is not there now and then ends in a connection hung up, without a reason.
        var looks = await Task.WhenAll(Enumerable.Range(0, 50).Select(_ => DatabaseSettings.AppliedMigrationsAsync(missing, Ct)));
        Assert.All(looks, Assert.Empty);
    }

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
