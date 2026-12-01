using System.Collections;
using Microsoft.Extensions.Configuration;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>A new permission and its default-role grants land together or not at all.</summary>
public sealed class StartupAtomicityTests
{
    private const string ProbeKey = "Test.Atomicity.Probe";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_startup_that_fails_while_granting_defaults_leaves_the_new_permission_out_so_the_next_startup_grants_it()
    {
        var roles = new FailingRoleList();
        await using var factory = new ProbeFactory(roles);
        using var admin = await factory.SignedInAsAdministratorAsync();

        // As if the permission had not been synced yet: take it out of the catalog, then fail the next startup.
        await DeleteProbeAsync(factory);
        roles.Armed = true;
        await Assert.ThrowsAnyAsync<Exception>(() => factory.Services.InitializeIdentityModuleAsync(Ct));
        var afterFailure = await admin.GetFromJsonAsync<List<PermissionDefinition>>("/api/permissions", Ct);

        roles.Armed = false;
        await factory.Services.InitializeIdentityModuleAsync(Ct);
        var catalog = await admin.GetFromJsonAsync<List<PermissionDefinition>>("/api/permissions", Ct);
        var all = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);

        Assert.DoesNotContain(afterFailure!, p => p.Key == ProbeKey);
        Assert.Contains(catalog!, p => p.Key == ProbeKey);
        Assert.Contains(all!.Single(r => r.Name == StartingRoles.Sales).Permissions, g => g.Key == ProbeKey);
    }

    private static async Task DeleteProbeAsync(OtomasyonApiFactory factory)
    {
        var connectionString = factory.Services.GetRequiredService<Microsoft.Extensions.Configuration.IConfiguration>().GetConnectionString("Otomasyon");
        await using var connection = new Microsoft.Data.SqlClient.SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = $"DELETE FROM [identity].[Permissions] WHERE [Key] = '{ProbeKey}'";
        Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
    }

    /// <summary>Names the Sales role, but throws while enumerated once armed (after the host has started).</summary>
    private sealed class FailingRoleList : IReadOnlyList<string>
    {
        public bool Armed { get; set; }

        public int Count => 1;

        public string this[int index] => Armed ? throw new InvalidOperationException("forced failure") : StartingRoles.Sales;

        public IEnumerator<string> GetEnumerator()
        {
            if (Armed)
            {
                throw new InvalidOperationException("forced failure");
            }

            yield return StartingRoles.Sales;
        }

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }

    private sealed class ProbeFactory(FailingRoleList roles) : OtomasyonApiFactory
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            base.ConfigureWebHost(builder);
            builder.ConfigureTestServices(services => services.AddSingleton(new PermissionDefinition(
                ProbeKey, "Test", "Atomiklik", "Dene", "Deneme izni", roles)));
        }
    }
}
