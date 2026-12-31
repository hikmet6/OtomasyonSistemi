using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Runs the real API host against its own throwaway LocalDB database, which is dropped on dispose.
/// By default the request channel comes from the <see cref="HeaderRequestChannel"/> test header;
/// <see cref="DeviceFlowApiFactory"/> keeps the production device cookie instead.
/// </summary>
public class OtomasyonApiFactory : WebApplicationFactory<Program>
{
    public const string AdminUserName = "yonetici";
    public const string AdminPassword = "Test-sifre-123";

    private readonly string _databaseName = $"Otomasyon_Test_{Guid.NewGuid():N}";

    public OtomasyonApiFactory()
    {
        // The session cookie is Secure, so the test client talks HTTPS like a real browser would.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    /// <summary>Whether requests name their channel in a test header instead of coming from a registered device.</summary>
    protected virtual bool ChannelFromTestHeader => true;

    /// <summary>For what a test does to the database beside the application.</summary>
    internal string DatabaseConnection => ConnectionString(_databaseName);

    private string ConnectionString(string database) =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={database};Trusted_Connection=True;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Otomasyon", ConnectionString(_databaseName));
        builder.UseSetting("Bootstrap:Admin:UserName", AdminUserName);
        builder.UseSetting("Bootstrap:Admin:Password", AdminPassword);
        builder.UseSetting("Bootstrap:Admin:FullName", "Test Yönetici");
        // A test drives a pass of the scheduled jobs itself, at a time it chooses.
        builder.UseSetting("Jobs:SchedulerEnabled", "false");
        // Tests sign in far more often than people do, and all from one address.
        builder.UseSetting("Identity:SignInsPerMinute", "100000");
        // Tests name the client address in a header, as TestServer has no network connection.
        builder.ConfigureTestServices(services => services.AddSingleton<IStartupFilter, TestRemoteIpStartupFilter>());
        if (ChannelFromTestHeader)
        {
            builder.ConfigureTestServices(services => services.AddScoped<IRequestChannel, HeaderRequestChannel>());
        }
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        SqlConnection.ClearAllPools();

        await using var connection = new SqlConnection(ConnectionString("master"));
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText =
            $"IF DB_ID('{_databaseName}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{_databaseName}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{_databaseName}]; END";
        await command.ExecuteNonQueryAsync();
    }
}
