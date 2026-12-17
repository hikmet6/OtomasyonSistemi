using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the Identity module tells the live hub (issue 17, K6): a connection's user, device and stamp from the connecting
/// request, and, read fresh outside any request, whether that session still stands and what it may see: the permissions
/// of the device's channel and the user's locations. Real device flow (ADR 0004).
/// </summary>
public sealed class LiveAccessTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_approved_device_and_a_permitted_user_see_the_channels_permissions_and_their_locations()
    {
        var admin = await factory.AdministratorAsync();
        var depo = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var magaza = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var user = await LiveDevices.CreateUserAsync(admin, "canli.izinli", LiveDevices.Grant(InventoryPermissions.StockView));
        await LiveDevices.SetBranchesAsync(admin, user.Id, depo.Id);
        var (browser, deviceId) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.izinli");

        var identity = await LiveDevices.IdentifyAsync(factory, browser);
        var access = await LiveDevices.ReadAsync(factory, identity!);

        Assert.Equal(user.Id, identity!.UserId);
        Assert.Equal(deviceId, identity.DeviceId);
        Assert.False(string.IsNullOrEmpty(identity.SecurityStamp));
        Assert.True(access.SignedIn);
        Assert.True(access.Has(IdentityPermissions.Login));
        Assert.True(access.Has(InventoryPermissions.StockView));
        Assert.False(access.Has(InventoryPermissions.CountsView));
        Assert.Contains(depo.Id, access.BranchIds);
        Assert.DoesNotContain(magaza.Id, access.BranchIds);
        browser.Dispose();
    }

    [Fact]
    public async Task Without_a_device_cookie_or_a_session_there_is_no_identity()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "canli.cerezsiz");
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.cerezsiz");
        using var stranger = new BrowserClient(factory);

        var device = browser.Cookie(BrowserClient.DeviceCookie);
        browser.SetCookie(BrowserClient.DeviceCookie, null);
        var withoutDevice = await LiveDevices.IdentifyAsync(factory, browser);
        browser.SetCookie(BrowserClient.DeviceCookie, device);
        var withDevice = await LiveDevices.IdentifyAsync(factory, browser);
        var withoutSession = await LiveDevices.IdentifyAsync(factory, stranger);

        Assert.Null(withoutDevice);
        Assert.NotNull(withDevice);
        Assert.Null(withoutSession);
        browser.Dispose();
    }

    [Fact]
    public async Task A_revoked_device_ends_the_session()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "canli.iptal");
        var (browser, deviceId) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.iptal");
        var identity = (await LiveDevices.IdentifyAsync(factory, browser))!;
        Assert.True((await LiveDevices.ReadAsync(factory, identity)).SignedIn);

        await LiveDevices.RevokeAsync(admin, deviceId);

        Assert.False((await LiveDevices.ReadAsync(factory, identity)).SignedIn);
        browser.Dispose();
    }

    [Fact]
    public async Task A_deactivated_user_is_signed_out()
    {
        var admin = await factory.AdministratorAsync();
        var user = await LiveDevices.CreateUserAsync(admin, "canli.pasif");
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.pasif");
        var identity = (await LiveDevices.IdentifyAsync(factory, browser))!;

        using var status = await admin.PutAsJsonAsync($"/api/users/{user.Id}/status", new SetUserStatusRequest(false));
        Assert.Equal(HttpStatusCode.OK, status.StatusCode);

        Assert.False((await LiveDevices.ReadAsync(factory, identity)).SignedIn);
        browser.Dispose();
    }

    [Fact]
    public async Task A_password_reset_changes_the_stamp_and_signs_the_connection_out()
    {
        var admin = await factory.AdministratorAsync();
        var user = await LiveDevices.CreateUserAsync(admin, "canli.parola");
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.parola");
        var identity = (await LiveDevices.IdentifyAsync(factory, browser))!;

        using var reset = await admin.PostAsJsonAsync($"/api/users/{user.Id}/password", new ResetPasswordRequest("Yeni-sifre-12"));
        Assert.True(reset.IsSuccessStatusCode, $"The reset answered {(int)reset.StatusCode}.");

        Assert.False((await LiveDevices.ReadAsync(factory, identity)).SignedIn);
        browser.Dispose();
    }

    [Fact]
    public async Task Losing_the_login_permission_signs_the_connection_out()
    {
        var admin = await factory.AdministratorAsync();
        var user = await LiveDevices.CreateUserAsync(admin, "canli.girissiz", LiveDevices.Grant(InventoryPermissions.StockView));
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.girissiz");
        var identity = (await LiveDevices.IdentifyAsync(factory, browser))!;

        await LiveDevices.SetGrantsAsync(admin, user.Id, LiveDevices.Grant(InventoryPermissions.StockView));

        Assert.False((await LiveDevices.ReadAsync(factory, identity)).SignedIn);
        browser.Dispose();
    }

    [Fact]
    public async Task A_device_no_longer_open_to_the_user_signs_the_connection_out()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "canli.kapali");
        var other = await LiveDevices.CreateUserAsync(admin, "canli.digeri");
        var (browser, deviceId) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.kapali");
        var identity = (await LiveDevices.IdentifyAsync(factory, browser))!;

        await LiveDevices.ApproveAsync(admin, deviceId, Channels.Computer, [other.Id]);

        Assert.False((await LiveDevices.ReadAsync(factory, identity)).SignedIn);
        browser.Dispose();
    }

    [Fact]
    public async Task On_a_phone_only_the_phone_channels_permissions_count()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(
            admin, "canli.telefon",
            LiveDevices.Grant(InventoryPermissions.StockView, Channels.Computer),
            LiveDevices.Grant(InventoryPermissions.ReservationsView, Channels.Phone));
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.telefon", Channels.Phone);

        var access = await LiveDevices.ReadAsync(factory, (await LiveDevices.IdentifyAsync(factory, browser))!);

        Assert.True(access.SignedIn);
        Assert.False(access.Has(InventoryPermissions.StockView));
        Assert.True(access.Has(InventoryPermissions.ReservationsView));
        browser.Dispose();
    }

    [Fact]
    public async Task The_administrator_sees_every_location_and_every_permission()
    {
        var admin = await factory.AdministratorAsync();
        var depo = await InventoryTestData.CreateBranchAsync(admin.Http, Code());
        var magaza = await InventoryTestData.CreateBranchAsync(admin.Http, Code());

        var access = await LiveDevices.ReadAsync(factory, (await LiveDevices.IdentifyAsync(factory, admin))!);

        Assert.True(access.SignedIn);
        Assert.Contains(depo.Id, access.BranchIds);
        Assert.Contains(magaza.Id, access.BranchIds);
        Assert.True(access.Has(InventoryPermissions.StockView));
        Assert.True(access.Has(CatalogPermissions.EquivalenceView));
        Assert.True(access.Has(IdentityPermissions.DevicesView));
    }

    private static string Code() => "L" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant();
}
