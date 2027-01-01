using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The table of the desktop sessions comes to a database that is in use, and the devices that are there stay as they are.</summary>
public sealed class DesktopSessionMigrationTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_table_comes_to_a_database_with_devices_and_leaves_them_alone()
    {
        var admin = await factory.AdministratorAsync();
        var user = await TestUsers.CreateAsync(admin.Http, "tasinan.cihaz", []);
        using var browser = new BrowserClient(factory);
        using var waiting = await browser.LoginAsync(user.UserName, TestUsers.Password);
        var before = await DevicesAsync(admin);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
        var migrations = db.Database.GetMigrations().ToList();
        var migrator = db.GetService<IMigrator>();
        var own = migrations.FindIndex(m => m.EndsWith("_DesktopSessions", StringComparison.Ordinal));
        try
        {
            await migrator.MigrateAsync(migrations[own - 1], Ct);
            Assert.Equal(0, await TablesAsync(db));

            // The version in front of this one, with its own devices.
            Assert.Equal(before.Count, await db.RegisteredDevices.CountAsync(Ct));
        }
        finally
        {
            await migrator.MigrateAsync(cancellationToken: Ct);
        }

        Assert.Equal(1, await TablesAsync(db));
        Assert.Equal(before, await DevicesAsync(admin)); // and the browser's session from before goes on
        var (app, deviceId) = await DesktopDevices.SignedInAsync(factory, admin, user.UserName);
        Assert.Equal(System.Net.HttpStatusCode.OK, await app.MeAsync());

        // A device that goes takes its sessions along.
        await db.RegisteredDevices.Where(d => d.Id == deviceId).ExecuteDeleteAsync(Ct);
        Assert.Equal(0, await db.DesktopSessions.CountAsync(Ct));
        app.Dispose();
    }

    private static async Task<List<(Guid, DeviceStatus, Channels, string?)>> DevicesAsync(BrowserClient admin) =>
        [.. (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Select(d => (d.Id, d.Status, d.Kind, d.Name)).OrderBy(d => d.Id)];

    private static Task<int> TablesAsync(IdentityModuleDbContext db) =>
        db.Database.SqlQueryRaw<int>("SELECT COUNT(*) AS Value FROM sys.tables WHERE object_id = OBJECT_ID('[identity].[DesktopSessions]')").SingleAsync(Ct);
}
