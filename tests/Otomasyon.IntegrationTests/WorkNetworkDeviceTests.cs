using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The work-network rule with the real device cookie: a flagged user outside the work network is
/// refused right after the password check, so the attempt leaves no device behind.
/// </summary>
public sealed class WorkNetworkDeviceTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string Outside = "85.99.1.2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_flagged_user_from_outside_registers_no_device_and_gets_no_device_cookie()
    {
        var admin = await factory.AdministratorAsync();
        using var branch = await admin.PostAsJsonAsync(
            "/api/branches", new CreateBranchRequest("AGCIHAZ1", "Ağ Cihaz", BranchType.Store, ["192.168.60.0/24"]));
        Assert.Equal(HttpStatusCode.Created, branch.StatusCode);
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("disaridan.cihazsiz", "Dışarıdan", TestUsers.Password, WorkNetworkOnly: true));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        using var browser = new BrowserClient(factory) { RemoteIp = Outside };

        using var login = await browser.LoginAsync("disaridan.cihazsiz", TestUsers.Password);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Null(browser.Cookie(BrowserClient.DeviceCookie));
        Assert.DoesNotContain(devices, d => d.RequestedBy?.UserName == "disaridan.cihazsiz");
    }

    [Fact]
    public async Task With_no_device_approved_a_flagged_administrator_from_outside_gets_no_device_approved()
    {
        // Its own database: no device may be approved yet, so nobody has signed in through the API.
        await using var fresh = new DeviceFlowApiFactory();
        await ExecuteAsync(fresh, "UPDATE [identity].[AspNetUsers] SET [WorkNetworkOnly] = 1");
        using var browser = new BrowserClient(fresh) { RemoteIp = Outside };

        using var login = await browser.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Null(browser.Cookie(BrowserClient.DeviceCookie));
        Assert.Equal(0, await ExecuteAsync(fresh, "SELECT COUNT(*) FROM [identity].[RegisteredDevices]"));
    }

    /// <summary>Runs SQL against the factory's database and returns the first column of the first row, or 0.</summary>
    private static async Task<int> ExecuteAsync(OtomasyonApiFactory own, string sql)
    {
        await using var connection = new SqlConnection(own.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        return await command.ExecuteScalarAsync(Ct) is int value ? value : 0;
    }
}
