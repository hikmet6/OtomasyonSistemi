using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The Reporting module (issue 15, step 1): the host starts it after the modules whose tables its views read, and its
/// migrations live in the <c>reporting</c> schema with their own history table.
/// </summary>
public sealed class ReportingModuleTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_host_creates_the_reporting_schema_and_applies_its_migrations()
    {
        using var client = factory.CreateClient();
        using var health = await client.GetAsync("/api/health", Ct);
        health.EnsureSuccessStatusCode();

        var schema = await ScalarAsync("SELECT COUNT(*) FROM sys.schemas WHERE name = 'reporting'");
        var history = await ScalarAsync("SELECT COUNT(*) FROM sys.tables WHERE name = '__EFMigrationsHistory' AND SCHEMA_NAME(schema_id) = 'reporting'");
        var applied = history == 1 ? await ScalarAsync("SELECT COUNT(*) FROM [reporting].[__EFMigrationsHistory]") : 0;

        Assert.Equal(1, schema);
        Assert.Equal(1, history);
        Assert.True(applied >= 1, "No Reporting migration was applied.");
    }

    internal static async Task<int> ScalarAsync(OtomasyonApiFactory factory, string sql)
    {
        var connectionString = factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private Task<int> ScalarAsync(string sql) => ScalarAsync(factory, sql);
}
