using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The real device flow (ADR 0004): no test header, the channel comes from the device cookie.
/// The administrator's first device is approved by setup and shared by the class.
/// </summary>
public sealed class DeviceTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private const string Password = "Cihaz-sifre-1";

    private const string IPhoneSafari =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 18_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Mobile/15E148 Safari/604.1";

    // What the same iPhone sends after "Masaüstü Web Sitesini İste".
    private const string MacSafari =
        "Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/18.0 Safari/605.1.15";

    [Fact]
    public async Task The_first_administrators_first_device_is_approved_automatically_as_a_computer()
    {
        var admin = await factory.AdministratorAsync();

        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");
        using var me = await admin.GetAsync("/api/auth/me");

        var device = Assert.Single(devices, d => d.Status == DeviceStatus.Approved && d.RequestedBy?.UserName == OtomasyonApiFactory.AdminUserName);
        Assert.Equal(Channels.Computer, device.Kind);
        Assert.True(device.AllowAllUsers);
        Assert.Equal(HttpStatusCode.OK, me.StatusCode);
    }

    [Fact]
    public async Task A_new_device_waits_for_approval_and_gets_a_protected_long_lived_device_cookie()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "yeni.cihaz");
        using var phone = new BrowserClient(factory, IPhoneSafari);

        using var login = await phone.LoginAsync("yeni.cihaz", Password);
        using var me = await phone.GetAsync("/api/auth/me");
        var device = await PendingDeviceOfAsync(admin, "yeni.cihaz");

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Pending), await DeviceStatusInAsync(login));
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
        Assert.Equal(Channels.None, device.Kind);
        Assert.Equal(IPhoneSafari, device.UserAgent);

        var cookie = phone.SetCookieLines[BrowserClient.DeviceCookie];
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("secure", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.True(ExpiresOf(cookie) > DateTimeOffset.UtcNow.AddDays(300), $"The device cookie should live long: {cookie}");

        var value = phone.Cookie(BrowserClient.DeviceCookie)!;
        Assert.DoesNotContain(device.Id.ToString("N"), value, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(device.Id.ToString("D"), value, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Signing_in_again_on_a_waiting_device_does_not_register_another_one()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "tekrar.dener");
        using var phone = new BrowserClient(factory, IPhoneSafari);

        using var first = await phone.LoginAsync("tekrar.dener", Password);
        using var second = await phone.LoginAsync("tekrar.dener", Password);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");

        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
        Assert.Single(devices, d => d.RequestedBy?.UserName == "tekrar.dener");
    }

    [Fact]
    public async Task A_wrong_password_registers_no_device()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "yanlis.sifre");
        using var phone = new BrowserClient(factory, IPhoneSafari);

        using var login = await phone.LoginAsync("yanlis.sifre", "Yanlis-sifre-9");
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Null(phone.Cookie(BrowserClient.DeviceCookie));
        Assert.DoesNotContain(devices, d => d.RequestedBy?.UserName == "yanlis.sifre");
    }

    [Fact]
    public async Task An_approved_device_lets_its_user_in_with_the_permissions_of_its_kind()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "depo.telefonu",
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Phone, UserPermissionEffect.Grant));
        using var phone = new BrowserClient(factory, IPhoneSafari);
        using var waiting = await phone.LoginAsync("depo.telefonu", Password);
        var device = await PendingDeviceOfAsync(admin, "depo.telefonu");

        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest("Depo telefonu", Channels.Phone, null, AllowAllUsers: true));
        using var login = await phone.LoginAsync("depo.telefonu", Password);
        var me = await phone.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");
        using var users = await phone.GetAsync("/api/users");
        var approved = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"), d => d.Id == device.Id);

        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains(IdentityPermissions.UsersView, me.Permissions);
        Assert.Equal(HttpStatusCode.OK, users.StatusCode);
        Assert.Equal((DeviceStatus.Approved, Channels.Phone, "Depo telefonu"), (approved.Status, approved.Kind, approved.Name));
    }

    [Fact]
    public async Task Changing_the_user_agent_does_not_change_the_channel()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "masaustu.ister",
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant));
        using var phone = await SignedInOnApprovedDeviceAsync(admin, "masaustu.ister", Channels.Phone, IPhoneSafari);

        phone.UserAgent = MacSafari;
        using var users = await phone.GetAsync("/api/users");
        var me = await phone.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.DoesNotContain(IdentityPermissions.UsersView, me.Permissions);
    }

    [Fact]
    public async Task Revoking_a_device_ends_its_open_session_on_the_next_request()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "iptal.edilen", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var phone = await SignedInOnApprovedDeviceAsync(admin, "iptal.edilen", Channels.Phone, IPhoneSafari);
        var device = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"), d => d.RequestedBy?.UserName == "iptal.edilen");

        using var before = await phone.GetAsync("/api/auth/me");
        using var revoke = await admin.PostAsJsonAsync($"/api/devices/{device.Id}/revoke", new { });
        using var after = await phone.GetAsync("/api/auth/me");
        using var again = await phone.LoginAsync("iptal.edilen", Password);

        Assert.Equal(HttpStatusCode.OK, before.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, after.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Revoked), await DeviceStatusInAsync(again));
    }

    [Fact]
    public async Task A_device_open_to_listed_users_refuses_everyone_else()
    {
        var admin = await factory.AdministratorAsync();
        var allowed = await CreateUserAsync(admin, "isyeri.kullanicisi", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        await CreateUserAsync(admin, "baska.kullanici", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var computer = new BrowserClient(factory, MacSafari);
        using var waiting = await computer.LoginAsync("isyeri.kullanicisi", Password);
        var device = await PendingDeviceOfAsync(admin, "isyeri.kullanicisi");
        using var approve = await admin.PostAsJsonAsync($"/api/devices/{device.Id}/approve",
            new ApproveDeviceRequest("Mağaza bilgisayarı", Channels.Computer, null, AllowAllUsers: false, [allowed.Id]));

        using var other = await computer.LoginAsync("baska.kullanici", Password);
        using var listed = await computer.LoginAsync("isyeri.kullanicisi", Password);
        var approved = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"), d => d.Id == device.Id);

        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Null(await DeviceStatusInAsync(other));
        Assert.Equal(HttpStatusCode.OK, listed.StatusCode);
        Assert.Equal(new[] { "isyeri.kullanicisi" }, approved.AllowedUsers.Select(u => u.UserName));
    }

    [Fact]
    public async Task A_session_without_its_approved_device_cookie_gets_nothing()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "cerez.oynayan", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var phone = await SignedInOnApprovedDeviceAsync(admin, "cerez.oynayan", Channels.Phone, IPhoneSafari);
        var original = phone.Cookie(BrowserClient.DeviceCookie)!;

        phone.SetCookie(BrowserClient.DeviceCookie, Tamper(original));
        using var tampered = await phone.GetAsync("/api/auth/me");
        phone.SetCookie(BrowserClient.DeviceCookie, "bozuk-deger");
        using var garbage = await phone.GetAsync("/api/auth/me");
        phone.SetCookie(BrowserClient.DeviceCookie, null);
        using var missing = await phone.GetAsync("/api/auth/me");
        phone.SetCookie(BrowserClient.DeviceCookie, original);
        using var restored = await phone.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.Forbidden, tampered.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, garbage.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, missing.StatusCode);
        Assert.Equal(HttpStatusCode.OK, restored.StatusCode);
    }

    [Fact]
    public async Task Signing_in_with_a_tampered_device_cookie_registers_a_new_waiting_device()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "sahte.cerez", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var phone = await SignedInOnApprovedDeviceAsync(admin, "sahte.cerez", Channels.Phone, IPhoneSafari);
        var original = phone.Cookie(BrowserClient.DeviceCookie)!;

        phone.SetCookie(BrowserClient.DeviceCookie, Tamper(original));
        using var login = await phone.LoginAsync("sahte.cerez", Password);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Pending), await DeviceStatusInAsync(login));
        Assert.NotEqual(original, phone.Cookie(BrowserClient.DeviceCookie));
        Assert.Equal(2, devices.Count(d => d.RequestedBy?.UserName == "sahte.cerez"));
    }

    [Fact]
    public async Task Once_a_device_is_approved_a_new_administrator_device_waits_for_approval()
    {
        await factory.AdministratorAsync();
        using var second = new BrowserClient(factory);

        using var login = await second.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(nameof(DeviceStatus.Pending), await DeviceStatusInAsync(login));
    }

    [Fact]
    public async Task Seeing_devices_and_managing_them_need_their_own_permissions()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "cihaz.goren",
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesView, Channels.Computer, UserPermissionEffect.Grant));
        await CreateUserAsync(admin, "cihaz.gormeyen", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var viewer = await SignedInOnApprovedDeviceAsync(admin, "cihaz.goren", Channels.Computer, MacSafari);
        using var outsider = await SignedInOnApprovedDeviceAsync(admin, "cihaz.gormeyen", Channels.Computer, MacSafari);
        var device = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"), d => d.RequestedBy?.UserName == "cihaz.gormeyen");

        using var viewerList = await viewer.GetAsync("/api/devices");
        using var viewerApprove = await viewer.PostAsJsonAsync($"/api/devices/{device.Id}/approve",
            new ApproveDeviceRequest("Ele geçirme", Channels.Computer, null, AllowAllUsers: true));
        using var viewerRevoke = await viewer.PostAsJsonAsync($"/api/devices/{device.Id}/revoke", new { });
        using var outsiderList = await outsider.GetAsync("/api/devices");

        Assert.Equal(HttpStatusCode.OK, viewerList.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerApprove.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerRevoke.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, outsiderList.StatusCode);
    }

    [Fact]
    public async Task Approval_needs_a_name_a_phone_or_computer_kind_and_known_users()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "eksik.onay");
        using var phone = new BrowserClient(factory, IPhoneSafari);
        using var waiting = await phone.LoginAsync("eksik.onay", Password);
        var device = await PendingDeviceOfAsync(admin, "eksik.onay");
        var path = $"/api/devices/{device.Id}/approve";

        using var noName = await admin.PostAsJsonAsync(path, new ApproveDeviceRequest("  ", Channels.Phone, null, AllowAllUsers: true));
        using var desktop = await admin.PostAsJsonAsync(path, new ApproveDeviceRequest("Telefon", Channels.DesktopApp, null, AllowAllUsers: true));
        using var combined = await admin.PostAsJsonAsync(path, new ApproveDeviceRequest("Telefon", Channels.All, null, AllowAllUsers: true));
        using var nobody = await admin.PostAsJsonAsync(path, new ApproveDeviceRequest("Telefon", Channels.Phone, null, AllowAllUsers: false, []));
        using var unknownUser = await admin.PostAsJsonAsync(path, new ApproveDeviceRequest("Telefon", Channels.Phone, null, AllowAllUsers: false, [Guid.NewGuid()]));
        using var unknownDevice = await admin.PostAsJsonAsync(
            $"/api/devices/{Guid.NewGuid()}/approve", new ApproveDeviceRequest("Telefon", Channels.Phone, null, AllowAllUsers: true));
        var unchanged = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"), d => d.Id == device.Id);

        Assert.Equal(HttpStatusCode.BadRequest, noName.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, desktop.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, combined.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, nobody.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, unknownUser.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownDevice.StatusCode);
        Assert.Equal(DeviceStatus.Pending, unchanged.Status);
    }

    [Fact]
    public async Task An_administrator_cannot_revoke_or_lock_themselves_out_of_the_device_in_hand()
    {
        var admin = await factory.AdministratorAsync();
        var other = await CreateUserAsync(admin, "baskasinin.cihazi");
        var own = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Status == DeviceStatus.Approved && d.Name == "İlk yönetici cihazı");

        using var revoke = await admin.PostAsJsonAsync($"/api/devices/{own.Id}/revoke", new { });
        using var limit = await admin.PostAsJsonAsync($"/api/devices/{own.Id}/approve",
            new ApproveDeviceRequest("İlk yönetici cihazı", Channels.Computer, null, AllowAllUsers: false, [other.Id]));
        using var stillWorks = await admin.GetAsync("/api/devices");

        Assert.Equal(HttpStatusCode.BadRequest, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, limit.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillWorks.StatusCode);
    }

    [Fact]
    public async Task With_every_device_revoked_an_administrator_signing_in_on_a_revoked_device_approves_it_again()
    {
        // Its own database: revoking every device would take the shared administrator device with it.
        await using var fresh = new DeviceFlowApiFactory();
        var admin = await fresh.AdministratorAsync();
        var device = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"));

        // No endpoint can revoke the last approved device (the device in hand is guarded), so the test
        // writes the state straight to the database, as a recovery after a mistake would find it.
        await using (var connection = new SqlConnection(fresh.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")))
        {
            await connection.OpenAsync(TestContext.Current.CancellationToken);
            await using var revokeAll = connection.CreateCommand();
            revokeAll.CommandText = $"UPDATE [identity].[RegisteredDevices] SET [Status] = {(int)DeviceStatus.Revoked}";
            await revokeAll.ExecuteNonQueryAsync(TestContext.Current.CancellationToken);
        }

        using var revoked = await admin.GetAsync("/api/auth/me");
        using var login = await admin.LoginAsync(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword);

        Assert.Equal(HttpStatusCode.Forbidden, revoked.StatusCode);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var again = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"));
        Assert.Equal((device.Id, DeviceStatus.Approved, Channels.Computer), (again.Id, again.Status, again.Kind));
    }

    [Fact]
    public async Task Whoever_manages_devices_can_pick_from_the_active_users_without_seeing_the_user_list()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "cihaz.yoneticisi",
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesManage, Channels.Computer, UserPermissionEffect.Grant));
        var passive = await CreateUserAsync(admin, "pasif.personel");
        using var deactivate = await admin.PutAsJsonAsync($"/api/users/{passive.Id}/status", new SetUserStatusRequest(IsActive: false));
        using var manager = await SignedInOnApprovedDeviceAsync(admin, "cihaz.yoneticisi", Channels.Computer, MacSafari);

        using var users = await manager.GetAsync("/api/users");
        var pickable = await manager.GetFromJsonAsync<List<UserReference>>("/api/devices/assignable-users");

        Assert.Equal(HttpStatusCode.Forbidden, users.StatusCode);
        Assert.Contains(pickable, u => u.UserName == "cihaz.yoneticisi" && u.FullName == "Test cihaz.yoneticisi");
        Assert.DoesNotContain(pickable, u => u.UserName == "pasif.personel");
    }

    [Fact]
    public async Task Waiting_devices_come_first_in_the_list()
    {
        var admin = await factory.AdministratorAsync();
        await CreateUserAsync(admin, "sirada.bekleyen");
        using var phone = new BrowserClient(factory, IPhoneSafari);
        using var waiting = await phone.LoginAsync("sirada.bekleyen", Password);

        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");

        var firstOther = devices.FindIndex(d => d.Status != DeviceStatus.Pending);
        var lastPending = devices.FindLastIndex(d => d.Status == DeviceStatus.Pending);
        Assert.True(lastPending < firstOther, "Pending devices should be listed before the others.");
    }

    /// <summary>The kind is the channel of the device: with a login permission that does not reach the other one, the session in hand would end at once.</summary>
    [Fact]
    public async Task The_kind_of_the_device_in_hand_changes_only_when_its_user_may_sign_in_there()
    {
        var admin = await factory.AdministratorAsync();
        var manager = await CreateUserAsync(admin, "tur.degistiren",
            new(IdentityPermissions.Login, Channels.Computer, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesView, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesManage, Channels.All, UserPermissionEffect.Grant));
        await CreateUserAsync(admin, "turu.degisen", new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var hand = await SignedInOnApprovedDeviceAsync(admin, "tur.degistiren", Channels.Computer, MacSafari);
        using var somebody = await SignedInOnApprovedDeviceAsync(admin, "turu.degisen", Channels.Computer, MacSafari);
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");
        var own = devices.Single(d => d.Name == "tur.degistiren cihazı").Id;
        var others = devices.Single(d => d.Name == "turu.degisen cihazı").Id;
        var asPhone = new ApproveDeviceRequest("Telefon oldu", Channels.Phone, null, AllowAllUsers: true);

        using var refused = await hand.PostAsJsonAsync($"/api/devices/{own}/approve", asPhone);
        using var renamed = await hand.PostAsJsonAsync($"/api/devices/{own}/approve", asPhone with { Name = "Bilgisayar kaldı", Kind = Channels.Computer });
        using var another = await hand.PostAsJsonAsync($"/api/devices/{others}/approve", asPhone);
        using var stillIn = await hand.GetAsync("/api/devices");

        await BranchTests.AssertValidationAsync(refused, "kind");
        Assert.Equal(
            (HttpStatusCode.NoContent, HttpStatusCode.NoContent, HttpStatusCode.OK), (renamed.StatusCode, another.StatusCode, stillIn.StatusCode));

        using var grant = await admin.PutAsJsonAsync($"/api/users/{manager.Id}/permissions", new SetUserPermissionsRequest([
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesManage, Channels.All, UserPermissionEffect.Grant)]));
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        using var allowed = await hand.PostAsJsonAsync($"/api/devices/{own}/approve", asPhone);
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
    }

    /// <summary>An administrator may change the kind of the device in hand, and change it back.</summary>
    [Fact]
    public async Task An_administrator_changes_the_kind_of_the_device_in_hand()
    {
        var admin = await factory.AdministratorAsync();
        var own = Assert.Single(await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices"),
            d => d.Status == DeviceStatus.Approved && d.Name == "İlk yönetici cihazı");
        var request = new ApproveDeviceRequest(own.Name!, Channels.Phone, own.BranchId, AllowAllUsers: true);

        using var phone = await admin.PostAsJsonAsync($"/api/devices/{own.Id}/approve", request);
        using var back = await admin.PostAsJsonAsync($"/api/devices/{own.Id}/approve", request with { Kind = Channels.Computer });

        Assert.Equal((HttpStatusCode.NoContent, HttpStatusCode.NoContent), (phone.StatusCode, back.StatusCode));
    }

    private static async Task<UserSummary> CreateUserAsync(BrowserClient admin, string userName, params UserPermissionGrant[] permissions)
    {
        using var create = await admin.PostAsJsonAsync("/api/users", new CreateUserRequest(userName, $"Test {userName}", Password));
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        var user = (await create.Content.ReadFromJsonAsync<UserSummary>(TestContext.Current.CancellationToken))!;

        if (permissions.Length > 0)
        {
            using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(permissions));
            Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        }

        return user;
    }

    /// <summary>A new device for the user, approved by the administrator with the given kind, and signed in.</summary>
    private async Task<BrowserClient> SignedInOnApprovedDeviceAsync(BrowserClient admin, string userName, Channels kind, string userAgent)
    {
        var client = new BrowserClient(factory, userAgent);
        using var waiting = await client.LoginAsync(userName, Password);
        var device = await PendingDeviceOfAsync(admin, userName);
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest($"{userName} cihazı", kind, null, AllowAllUsers: true));
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);

        using var login = await client.LoginAsync(userName, Password);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        return client;
    }

    private static async Task<RegisteredDeviceSummary> PendingDeviceOfAsync(BrowserClient admin, string userName)
    {
        var devices = await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices");
        return Assert.Single(devices, d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == userName);
    }

    private static async Task<string?> DeviceStatusInAsync(HttpResponseMessage response)
    {
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
        return problem.RootElement.TryGetProperty(LoginProblem.DeviceStatus, out var status) ? status.GetString() : null;
    }

    private static DateTimeOffset ExpiresOf(string setCookie)
    {
        var expires = setCookie.Split(';').Select(part => part.Trim())
            .Single(part => part.StartsWith("expires=", StringComparison.OrdinalIgnoreCase))["expires=".Length..];
        return DateTimeOffset.Parse(expires, CultureInfo.InvariantCulture);
    }

    /// <summary>The same cookie with one character in the middle changed.</summary>
    private static string Tamper(string value)
    {
        var middle = value.Length / 2;
        var replacement = value[middle] == 'A' ? 'B' : 'A';
        return string.Concat(value.AsSpan(0, middle), replacement.ToString(), value.AsSpan(middle + 1));
    }
}
