using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two people open the same user, role or device; the first saves, the second is refused with 409 and the first one's change
/// stands (<see cref="StaleEditTests"/>). Here the save carries what the window read instead of a version of the row: a sign-in
/// writes the row of its device as well, and a role or a password that of its user. A save that says nothing of it is still taken.
/// </summary>
public sealed class StaleAccessEditTests(DeviceFlowApiFactory factory) : IClassFixture<DeviceFlowApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_card_of_a_user()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "kart.ortak", []);

        await AssertGuardedAsync(
            () => CardAsync(admin, user.Id), (card, opened) => PutAsync(admin, $"/api/users/{user.Id}", Update(card, opened)), "Kullanıcı kartı",
            new("İlk", "ilk@ornek.com", "1", true), new("İkinci", null, "2", false), new("Son", null, null, false));
    }

    /// <summary>Every value of the card counts: also the one that is not a text.</summary>
    [Fact]
    public async Task Each_value_of_the_card_a_colleague_changed()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "kart.tek.tek", []);
        UserCard[] changes = [new("Yeni ad", null, null, false), new("Yeni ad", "a@ornek.com", null, false), new("Yeni ad", "a@ornek.com", "5", false), new("Yeni ad", "a@ornek.com", "5", true)];

        foreach (var change in changes)
        {
            var opened = await CardAsync(admin, user.Id);
            await SavedAsync(PutAsync(admin, $"/api/users/{user.Id}", Update(change, opened)));
            await StaleAsync(PutAsync(admin, $"/api/users/{user.Id}", Update(new("Ezen", null, null, false), opened)), "Kullanıcı kartı");
            Assert.Equal(change, await CardAsync(admin, user.Id));
        }
    }

    [Fact]
    public async Task The_roles_of_a_user()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "rolleri.ortak", []);
        var roles = await RolesAsync(admin);
        var (sales, store, manager) = (roles[StartingRoles.Sales], roles[StartingRoles.Warehouse], roles[StartingRoles.BranchManager]);

        await AssertGuardedAsync<IReadOnlyList<Guid>>(
            async () => [.. (await UserAsync(admin, user.Id)).Roles.Select(r => r.Id).Order()],
            (ids, opened) => PutAsync(admin, $"/api/users/{user.Id}/roles", new SetUserRolesRequest(ids, opened is null ? null : [.. opened.Reverse()])),
            "Kullanıcının rolleri", [.. new[] { sales, store }.Order()], [manager], [store]);
    }

    [Fact]
    public async Task The_permissions_of_a_role()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        using var create = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Ortak rol"), Ct);
        var role = (await create.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;

        await AssertGuardedAsync<IReadOnlyList<PermissionGrant>>(
            async () => (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!.Single(r => r.Id == role.Id).Permissions,
            (grants, opened) => PutAsync(admin, $"/api/roles/{role.Id}/permissions", new SetRolePermissionsRequest(grants, opened is null ? null : [.. opened.Reverse()])),
            "Rolün izinleri",
            [new(IdentityPermissions.DevicesView, Channels.Phone), new(IdentityPermissions.UsersView, Channels.Computer)],
            [new(IdentityPermissions.UsersView, Channels.All)],
            [new(IdentityPermissions.UsersView, Channels.Phone)], again: "okuyun");
    }

    [Fact]
    public async Task The_personal_permissions_of_a_user()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "kisisel.ortak", []);

        await AssertGuardedAsync(
            () => PersonalAsync(admin, user.Id),
            (grants, opened) => PutAsync(admin, $"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(grants, opened)), "Kişisel izinler",
            [
                new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
                new(IdentityPermissions.UsersView, Channels.Phone, UserPermissionEffect.Grant),
                new(IdentityPermissions.UsersView, Channels.Computer | Channels.DesktopApp, UserPermissionEffect.Deny),
            ],
            [new(IdentityPermissions.Login, Channels.Phone, UserPermissionEffect.Grant)],
            [new(IdentityPermissions.Login, Channels.Phone, UserPermissionEffect.Deny)], again: "okuyun");
    }

    [Fact]
    public async Task The_location_access_of_a_user()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "erisimi.ortak", []);
        var (depot, shop) = (await BranchAsync(admin, "ORTAK-D"), await BranchAsync(admin, "ORTAK-M"));

        await AssertGuardedAsync<IReadOnlyList<UserBranchAccessEntry>>(
            async () => [.. (await admin.GetFromJsonAsync<List<UserBranchAccessEntry>>($"/api/users/{user.Id}/branch-access", Ct))!.OrderBy(a => a.BranchId)],
            (access, opened) => PutAsync(admin, $"/api/users/{user.Id}/branch-access", new SetUserBranchAccessRequest(access, opened is null ? null : [.. opened.Reverse()])),
            "Kullanıcının lokasyon erişimi",
            [.. new UserBranchAccessEntry[] { new(depot, BranchAccessLevel.View), new(shop, BranchAccessLevel.Operate) }.OrderBy(a => a.BranchId)],
            [new(shop, BranchAccessLevel.View)],
            [new(shop, BranchAccessLevel.Operate)]);
    }

    [Fact]
    public async Task A_device_that_is_edited()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var (one, other) = (await TestUsers.CreateAsync(admin, "cihaz.bir", []), await TestUsers.CreateAsync(admin, "cihaz.iki", []));
        var branch = await BranchAsync(admin, "ORTAK-C");
        using var browser = new BrowserClient(factory);
        var id = await RequestedAsync(admin, browser, "cihaz.bir");
        await SavedAsync(ApproveAsync(admin, id, new(DeviceStatus.Approved, "Depo", Channels.Phone, null, true, []), null));

        await AssertGuardedAsync(
            () => DeviceAsync(admin, id), (settings, opened) => ApproveAsync(admin, id, settings, opened), "Cihaz",
            new(DeviceStatus.Approved, "İlk", Channels.Phone, branch, false, [.. new[] { one.Id, other.Id }.Order()]),
            new(DeviceStatus.Approved, "İkinci", Channels.Phone, null, true, []),
            new(DeviceStatus.Approved, "Son", Channels.Phone, null, false, [one.Id]));
    }

    /// <summary>Two people look at the same waiting device: what the first decided, approved or refused, is not decided over.</summary>
    [Fact]
    public async Task A_waiting_device_a_colleague_decided_about()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        await TestUsers.CreateAsync(admin, "cihaz.bekler", []);
        using var browser = new BrowserClient(factory);
        var id = await RequestedAsync(admin, browser, "cihaz.bekler");
        var waiting = await DeviceAsync(admin, id);
        var mine = new DeviceSettings(DeviceStatus.Approved, "Benim", Channels.Computer, null, true, []);

        await SavedAsync(ApproveAsync(admin, id, mine with { Name = "Onun" }, waiting));
        await StaleAsync(ApproveAsync(admin, id, mine, waiting), "Cihaz");
        var approved = await DeviceAsync(admin, id);
        Assert.Equal("Onun", approved.Name);

        await SavedAsync(admin.PostAsJsonAsync($"/api/devices/{id}/revoke", new { }, Ct));
        await StaleAsync(ApproveAsync(admin, id, mine, approved), "Cihaz");
        Assert.Equal(DeviceStatus.Revoked, (await DeviceAsync(admin, id)).Status);
    }

    /// <summary>A wrong password is counted for the user, and a sign-in writes the row of its device: no open window grows old by them.</summary>
    [Fact]
    public async Task Signing_in_makes_no_open_window_stale()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "giris.yapan", []);
        using var browser = new BrowserClient(factory);
        var id = await RequestedAsync(admin, browser, "giris.yapan");
        await SavedAsync(ApproveAsync(admin, id, new(DeviceStatus.Approved, "Kasa", Channels.Computer, null, true, []), null));
        var (card, roles, personal, device) = (await CardAsync(admin, user.Id), (await UserAsync(admin, user.Id)).Roles, await PersonalAsync(admin, user.Id), await DeviceAsync(admin, id));

        using var wrong = await browser.LoginAsync("giris.yapan", "yanlis-sifre-1");
        using var right = await browser.LoginAsync("giris.yapan", TestUsers.Password);
        using var me = await browser.GetAsync("/api/auth/me");
        Assert.Equal((HttpStatusCode.Unauthorized, HttpStatusCode.OK, HttpStatusCode.OK), (wrong.StatusCode, right.StatusCode, me.StatusCode));

        await SavedAsync(PutAsync(admin, $"/api/users/{user.Id}", Update(card with { FullName = "Yeni ad" }, card)));
        await SavedAsync(PutAsync(admin, $"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest([.. personal], personal)));
        await SavedAsync(PutAsync(admin, $"/api/users/{user.Id}/branch-access", new SetUserBranchAccessRequest([], [])));
        await SavedAsync(PutAsync(admin, $"/api/users/{user.Id}/roles", new SetUserRolesRequest([], [.. roles.Select(r => r.Id)])));
        await SavedAsync(ApproveAsync(admin, id, device with { Name = "Yeni kasa" }, device));
    }

    /// <summary>Both saves at the same moment: one is taken, the other is told so. Never both, never a half of each, never an odd error.</summary>
    [Fact]
    public async Task Two_saves_at_once()
    {
        var admin = (await factory.AdministratorAsync()).Http;
        var user = await TestUsers.CreateAsync(admin, "ayni.anda", []);
        var roles = await RolesAsync(admin);
        var (depot, shop) = (await BranchAsync(admin, "ANDA-D"), await BranchAsync(admin, "ANDA-M"));
        using var create = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Aynı anda"), Ct);
        var role = (await create.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        using var browser = new BrowserClient(factory);
        var device = await RequestedAsync(admin, browser, "ayni.anda");
        var waiting = await DeviceAsync(admin, device);
        var card = await CardAsync(admin, user.Id);
        var personal = await PersonalAsync(admin, user.Id);
        UserPermissionGrant Personal(string key) => new(key, Channels.All, UserPermissionEffect.Grant);

        await OneOfTwoAsync(n => PutAsync(admin, $"/api/users/{user.Id}", Update(card with { FullName = $"Ad {n}" }, card)));
        await OneOfTwoAsync(n => PutAsync(admin, $"/api/users/{user.Id}/roles", new SetUserRolesRequest([roles[n == 0 ? StartingRoles.Sales : StartingRoles.Warehouse]], [])));
        await OneOfTwoAsync(n => PutAsync(admin, $"/api/users/{user.Id}/branch-access", new SetUserBranchAccessRequest([new(n == 0 ? depot : shop, BranchAccessLevel.View)], [])));
        await OneOfTwoAsync(n => PutAsync(
            admin, $"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest([Personal(n == 0 ? IdentityPermissions.UsersView : IdentityPermissions.DevicesView)], personal)));
        await OneOfTwoAsync(n => PutAsync(
            admin, $"/api/roles/{role.Id}/permissions", new SetRolePermissionsRequest([new(n == 0 ? IdentityPermissions.UsersView : IdentityPermissions.DevicesView, Channels.All)], [])));
        await OneOfTwoAsync(n => ApproveAsync(admin, device, new(DeviceStatus.Approved, $"Cihaz {n}", Channels.Computer, null, true, []), waiting));

        Assert.Single((await UserAsync(admin, user.Id)).Roles);
        Assert.Single(await PersonalAsync(admin, user.Id));
    }

    private static async Task OneOfTwoAsync(Func<int, Task<HttpResponseMessage>> save)
    {
        var answers = await Task.WhenAll(save(0), save(1));
        Assert.Single(answers, a => a.IsSuccessStatusCode);
        Assert.Single(answers, a => a.StatusCode == HttpStatusCode.Conflict);
    }

    /// <summary>Two windows with the same state open: the first saves, the second is refused; opened again it saves; and one that says nothing is taken.</summary>
    private static async Task AssertGuardedAsync<T>(
        Func<Task<T>> read, Func<T, T?, Task<HttpResponseMessage>> save, string subject, T first, T second, T third, string again = "açın")
        where T : class
    {
        var opened = await read();
        await SavedAsync(save(first, opened));
        await StaleAsync(save(second, opened), subject, again);
        var stands = await read();
        Assert.Equivalent(first, stands, strict: true);

        await SavedAsync(save(second, stands));
        Assert.Equivalent(second, await read(), strict: true);
        await StaleAsync(save(third, stands), subject, again);
        await SavedAsync(save(third, null));
        Assert.Equivalent(third, await read(), strict: true);
    }

    private static async Task SavedAsync(Task<HttpResponseMessage> save)
    {
        using var response = await save;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }

    private static async Task StaleAsync(Task<HttpResponseMessage> save, string subject, string again = "açın")
    {
        using var response = await save;
        await StaleEditTests.AssertStaleAsync(response, subject, $"yeniden {again}");
    }

    private static Task<HttpResponseMessage> PutAsync(HttpClient client, string url, object request) => client.PutAsJsonAsync(url, request, Ct);

    private static UpdateUserRequest Update(UserCard card, UserCard? opened) => new(card.FullName, card.Email, card.PhoneNumber, card.WorkNetworkOnly, opened);

    private static Task<HttpResponseMessage> ApproveAsync(HttpClient admin, Guid id, DeviceSettings settings, DeviceSettings? opened) => admin.PostAsJsonAsync(
        $"/api/devices/{id}/approve", new ApproveDeviceRequest(settings.Name!, settings.Kind, settings.BranchId, settings.AllowAllUsers, settings.AllowedUserIds, opened), Ct);

    private static async Task<UserSummary> UserAsync(HttpClient admin, Guid id) =>
        (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.Id == id);

    private static async Task<UserCard> CardAsync(HttpClient admin, Guid id)
    {
        var user = await UserAsync(admin, id);
        return new(user.FullName, user.Email, user.PhoneNumber, user.WorkNetworkOnly);
    }

    private static async Task<Dictionary<string, Guid>> RolesAsync(HttpClient admin) =>
        (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!.ToDictionary(r => r.Name, r => r.Id);

    /// <summary>What the user holds personally, put together from the effective permissions of each channel as the page does.</summary>
    private static async Task<IReadOnlyList<UserPermissionGrant>> PersonalAsync(HttpClient admin, Guid id)
    {
        List<(string Key, Channels Channel, UserPermissionEffect Effect)> own = [];
        foreach (var channel in new[] { Channels.Phone, Channels.Computer, Channels.DesktopApp })
        {
            foreach (var permission in (await admin.GetFromJsonAsync<List<EffectivePermission>>($"/api/users/{id}/effective-permissions?channel={channel}", Ct))!)
            {
                own.AddRange(permission.Sources.Where(s => s.Kind != PermissionSourceKind.Role)
                    .Select(s => (permission.Key, channel, s.Kind == PermissionSourceKind.UserGrant ? UserPermissionEffect.Grant : UserPermissionEffect.Deny)));
            }
        }

        return
        [
            .. own.GroupBy(o => (o.Key, o.Effect)).OrderBy(g => g.Key.Key, StringComparer.Ordinal).ThenBy(g => g.Key.Effect)
                .Select(g => new UserPermissionGrant(g.Key.Key, g.Aggregate(Channels.None, (all, o) => all | o.Channel), g.Key.Effect)),
        ];
    }

    private static async Task<DeviceSettings> DeviceAsync(HttpClient admin, Guid id)
    {
        var device = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices", Ct))!.Single(d => d.Id == id);
        return new(device.Status, device.Name, device.Kind, device.BranchId, device.AllowAllUsers, [.. device.AllowedUsers.Select(u => u.Id).Order()]);
    }

    /// <summary>The device the user's first sign-in left waiting.</summary>
    private static async Task<Guid> RequestedAsync(HttpClient admin, BrowserClient browser, string userName)
    {
        using var login = await browser.LoginAsync(userName, TestUsers.Password);
        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        return (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices", Ct))!.Single(d => d.RequestedBy?.UserName == userName).Id;
    }

    private static async Task<Guid> BranchAsync(HttpClient admin, string code)
    {
        using var response = await admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest(code, code, BranchType.Store, []), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BranchInfo>(Ct))!.Id;
    }
}
