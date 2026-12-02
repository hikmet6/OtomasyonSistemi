using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Where devices and the work-network rule meet the location list, with the real device cookie.</summary>
public sealed class DeviceBranchTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string WorkAddress = "192.168.60.20";
    private const string HomeAddress = "85.99.1.2";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_device_can_be_placed_at_an_existing_location_and_only_at_one()
    {
        var admin = await factory.AdministratorAsync();
        var branch = await CreateBranchAsync(admin, "CIHAZ-1");
        var device = await OwnDeviceAsync(admin);

        using var unknown = await ApproveAsync(admin, device, Guid.NewGuid());
        using var known = await ApproveAsync(admin, device, branch.Id);
        var placed = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices")).Single(d => d.Id == device.Id);

        await BranchTests.AssertValidationAsync(unknown, "branchId");
        Assert.Equal(HttpStatusCode.NoContent, known.StatusCode);
        Assert.Equal(branch.Id, placed.BranchId);
    }

    [Fact]
    public async Task An_approved_devices_cookie_copied_to_a_home_browser_does_not_get_a_work_network_user_in()
    {
        var admin = await factory.AdministratorAsync();
        await CreateBranchAsync(admin, "CIHAZ-AG", "192.168.60.0/24");
        await CreateWorkNetworkUserAsync(admin, "evden.giren");

        // At the shop: the device is approved for everyone and the user signs in from the work network.
        using var shop = new BrowserClient(factory) { RemoteIp = WorkAddress };
        using var waiting = await shop.LoginAsync("evden.giren", TestUsers.Password);
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"))
            .Single(d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == "evden.giren");
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest("Dükkan bilgisayarı", Channels.Computer, null, AllowAllUsers: true));
        using var atWork = await shop.LoginAsync("evden.giren", TestUsers.Password);

        // At home: the same device cookie in another browser.
        using var home = new BrowserClient(factory) { RemoteIp = HomeAddress };
        home.SetCookie(BrowserClient.DeviceCookie, shop.Cookie(BrowserClient.DeviceCookie));
        using var fromHome = await home.LoginAsync("evden.giren", TestUsers.Password);
        using var homeMe = await home.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        Assert.Equal(HttpStatusCode.OK, atWork.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, fromHome.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, homeMe.StatusCode);
    }

    [Fact]
    public async Task The_network_check_comes_before_the_device_check()
    {
        var admin = await factory.AdministratorAsync();
        await CreateBranchAsync(admin, "CIHAZ-AG2", "192.168.61.0/24");
        await CreateWorkNetworkUserAsync(admin, "once.ag");

        using var newDevice = new BrowserClient(factory) { RemoteIp = HomeAddress };
        using var login = await newDevice.LoginAsync("once.ag", TestUsers.Password);
        var body = await login.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Contains("işyeri ağı", body, StringComparison.Ordinal);
        Assert.DoesNotContain(LoginProblem.DeviceStatus, body, StringComparison.Ordinal);
    }

    private static async Task CreateWorkNetworkUserAsync(BrowserClient admin, string userName)
    {
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, userName, TestUsers.Password, WorkNetworkOnly: true));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
        using var grant = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}/permissions",
            new SetUserPermissionsRequest([new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant)]));
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
    }

    private static async Task<RegisteredDeviceSummary> OwnDeviceAsync(BrowserClient admin) =>
        (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"))
            .First(d => d.Status == DeviceStatus.Approved && d.RequestedBy?.UserName == OtomasyonApiFactory.AdminUserName);

    private static Task<HttpResponseMessage> ApproveAsync(BrowserClient admin, RegisteredDeviceSummary device, Guid? branchId) =>
        admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve",
            new ApproveDeviceRequest(device.Name ?? "Cihaz", Channels.Computer, branchId, AllowAllUsers: true));

    private static async Task<BranchInfo> CreateBranchAsync(BrowserClient admin, string code, params string[] ranges)
    {
        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest(code, code, BranchType.Store, ranges));
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BranchInfo>(Ct))!;
    }
}
