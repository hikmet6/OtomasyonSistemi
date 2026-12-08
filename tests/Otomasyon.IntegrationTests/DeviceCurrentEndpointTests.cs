using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// <c>GET /api/devices/current</c> (issue 08): the approved device a request comes from, with its location, for the
/// search screens to start from; nothing for a session without an approved device; nobody without a session.
/// </summary>
public sealed class DeviceCurrentEndpointTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string Password = "Cihaz-sifre-1";

    [Fact]
    public async Task An_approved_device_names_its_location()
    {
        var admin = await factory.AdministratorAsync();
        using var branchResponse = await admin.PostAsJsonAsync(
            "/api/branches", new CreateBranchRequest("CIH" + Guid.NewGuid().ToString("N")[..5].ToUpperInvariant(), "Cihaz deposu", BranchType.Warehouse));
        Assert.Equal(HttpStatusCode.Created, branchResponse.StatusCode);
        var branch = (await branchResponse.Content.ReadFromJsonAsync<BranchInfo>(TestContext.Current.CancellationToken))!;
        await CreateUserAsync(admin, "cihaz.konum");
        using var phone = new BrowserClient(factory);
        using var waiting = await phone.LoginAsync("cihaz.konum", Password);
        var device = Assert.Single(
            await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == "cihaz.konum");
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest("Depo telefonu", Channels.Phone, branch.Id, AllowAllUsers: true));
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        using var login = await phone.LoginAsync("cihaz.konum", Password);

        var current = await phone.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current");

        Assert.Equal(new CurrentDeviceResponse(device.Id, "Depo telefonu", Channels.Phone, branch.Id), current);
    }

    [Fact]
    public async Task Without_a_session_the_endpoint_is_closed()
    {
        using var anonymous = new BrowserClient(factory);

        using var response = await anonymous.GetAsync("/api/devices/current");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    private static async Task CreateUserAsync(BrowserClient admin, string userName)
    {
        using var create = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest(userName, $"Test {userName}", Password));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserSummary>(TestContext.Current.CancellationToken))!;
        using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant)]));
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
    }
}

/// <summary>A session on a device still waiting for approval (the test channel header lets it in) gets an empty answer.</summary>
public sealed class DeviceCurrentWithoutDeviceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task A_session_without_an_approved_device_gets_every_field_empty()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "cihazsiz.kullanici");
        using var user = client;

        var current = await user.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current", TestContext.Current.CancellationToken);

        Assert.Equal(new CurrentDeviceResponse(null, null, Channels.None, null), current);
    }
}

/// <summary>
/// The device filter of <c>GET /api/devices/current</c> itself (review 08 platform M4): the test channel header lets a
/// session in whatever its device, so only the endpoint keeps another user's device and a revoked one from showing.
/// </summary>
public sealed class DeviceCurrentFilterTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly CurrentDeviceResponse None = new(null, null, Channels.None, null);

    [Fact]
    public async Task A_device_approved_for_other_users_is_not_shown()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (other, otherClient) = await factory.SignedInWithAsync(admin, "cihaz.sahibi");
        otherClient.Dispose();
        var (_, client) = await factory.SignedInWithAsync(admin, "cihaz.yabanci");
        using var user = client;
        var device = await PendingDeviceAsync(admin, "cihaz.yabanci");
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device}/approve", new ApproveDeviceRequest("Başkasının telefonu", Channels.Phone, null, false, [other.Id]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);

        var current = await user.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current", Ct);

        Assert.Equal(None, current);
    }

    [Fact]
    public async Task A_revoked_device_is_not_shown()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (_, client) = await factory.SignedInWithAsync(admin, "cihaz.geri");
        using var user = client;
        var device = await PendingDeviceAsync(admin, "cihaz.geri");
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device}/approve", new ApproveDeviceRequest("Geri alınan telefon", Channels.Phone, null, true), Ct);
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        Assert.Equal(device, (await user.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current", Ct))!.DeviceId);

        using var revoke = await admin.PostAsync($"/api/devices/{device}/revoke", null, Ct);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        Assert.Equal(None, await user.GetFromJsonAsync<CurrentDeviceResponse>("/api/devices/current", Ct));
    }

    private static async Task<Guid> PendingDeviceAsync(HttpClient admin, string userName) =>
        Assert.Single(
            (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices", Ct))!,
            d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == userName).Id;
}
