using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Runs the real API host against its own throwaway LocalDB database, which is dropped on dispose.
/// </summary>
public sealed class OtomasyonApiFactory : WebApplicationFactory<Program>
{
    public const string AdminUserName = "yonetici";
    public const string AdminPassword = "Test-sifre-123";

    private readonly string _databaseName = $"Otomasyon_Test_{Guid.NewGuid():N}";

    public OtomasyonApiFactory()
    {
        // The session cookie is Secure, so the test client talks HTTPS like a real browser would.
        ClientOptions.BaseAddress = new Uri("https://localhost");
    }

    private string ConnectionString(string database) =>
        $"Server=(localdb)\\MSSQLLocalDB;Database={database};Trusted_Connection=True;TrustServerCertificate=True";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseSetting("ConnectionStrings:Otomasyon", ConnectionString(_databaseName));
        builder.UseSetting("Bootstrap:Admin:UserName", AdminUserName);
        builder.UseSetting("Bootstrap:Admin:Password", AdminPassword);
        builder.UseSetting("Bootstrap:Admin:FullName", "Test Yönetici");
        builder.ConfigureTestServices(services => services.AddScoped<IRequestChannel, HeaderRequestChannel>());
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
