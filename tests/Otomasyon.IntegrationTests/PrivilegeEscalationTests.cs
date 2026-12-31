using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Someone who manages users, roles or devices without being in the Yönetici role cannot make anyone
/// an administrator, touch an administrator, or hand out a permission they do not hold themselves.
/// Each test also shows that an administrator still can.
/// </summary>
public sealed class PrivilegeEscalationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string AdministratorsOnly = "Bu işlem için yönetici olmanız gerekir.";
    private const string NotHeld = "Sahip olmadığınız bir yetkiyi veremezsiniz.";
    private const string BranchNotHeld = "Sahip olmadığınız bir lokasyon erişimini veremezsiniz.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_user_manager_who_is_not_an_administrator_cannot_give_the_administrator_role()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var administratorRole = await RoleAsync(admin, StartingRoles.Administrator);
        using var manager = (await factory.SignedInWithAsync(admin, "yukseltici.rol", IdentityPermissions.UsersManage, IdentityPermissions.UsersView)).Client;
        var target = await TestUsers.CreateAsync(admin, "hedef.rol", []);

        using var bySetRoles = await manager.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([administratorRole.Id]), Ct);
        using var byCreate = await manager.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("sahte.yonetici", "Sahte Yönetici", TestUsers.Password, RoleIds: [administratorRole.Id]), Ct);
        using var adminSets = await admin.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([administratorRole.Id]), Ct);
        using var adminCreates = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("gercek.yonetici", "Gerçek Yönetici", TestUsers.Password, RoleIds: [administratorRole.Id]), Ct);
        var users = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!;

        await AssertForbiddenAsync(bySetRoles, AdministratorsOnly);
        await AssertForbiddenAsync(byCreate, AdministratorsOnly);
        Assert.DoesNotContain(users, u => u.UserName == "sahte.yonetici");
        Assert.Equal(HttpStatusCode.NoContent, adminSets.StatusCode);
        Assert.Equal(HttpStatusCode.Created, adminCreates.StatusCode);
        Assert.Contains(users.Single(u => u.Id == target.Id).Roles, r => r.Name == StartingRoles.Administrator);
    }

    [Fact]
    public async Task A_user_manager_who_is_not_an_administrator_cannot_touch_an_administrator()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var target = await CreateAdministratorAsync(admin, "korunan.yonetici");
        using var manager = (await factory.SignedInWithAsync(admin, "yukseltici.hedef", IdentityPermissions.UsersManage, IdentityPermissions.UsersView)).Client;
        UserPermissionGrant[] grants = [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant)];

        HttpResponseMessage[] refused =
        [
            await manager.PutAsJsonAsync($"/api/users/{target.Id}", new UpdateUserRequest("Ele Geçirildi", null, null), Ct),
            await manager.PutAsJsonAsync($"/api/users/{target.Id}", new UpdateUserRequest(target.FullName, null, null, WorkNetworkOnly: true), Ct),
            await manager.PostAsJsonAsync($"/api/users/{target.Id}/password", new ResetPasswordRequest("Ele-gecirildi-1"), Ct),
            await manager.PutAsJsonAsync($"/api/users/{target.Id}/status", new SetUserStatusRequest(false), Ct),
            await manager.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([]), Ct),
            await manager.PutAsJsonAsync($"/api/users/{target.Id}/permissions", new SetUserPermissionsRequest(grants), Ct),
            await manager.PutAsJsonAsync($"/api/users/{target.Id}/branch-access", new SetUserBranchAccessRequest([]), Ct),
        ];
        var untouched = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.Id == target.Id);
        using var stillSignsIn = await factory.SignedInAsync("korunan.yonetici", TestUsers.Password);

        HttpResponseMessage[] allowed =
        [
            await admin.PutAsJsonAsync($"/api/users/{target.Id}", new UpdateUserRequest("Yeni Ad", null, null), Ct),
            await admin.PostAsJsonAsync($"/api/users/{target.Id}/password", new ResetPasswordRequest("Yeni-sifre-12"), Ct),
            await admin.PutAsJsonAsync($"/api/users/{target.Id}/permissions", new SetUserPermissionsRequest(grants), Ct),
            await admin.PutAsJsonAsync($"/api/users/{target.Id}/branch-access", new SetUserBranchAccessRequest([]), Ct),
            await admin.PutAsJsonAsync($"/api/users/{target.Id}", new UpdateUserRequest("Yeni Ad", null, null, WorkNetworkOnly: true), Ct),
            await admin.PutAsJsonAsync($"/api/users/{target.Id}/status", new SetUserStatusRequest(false), Ct),
            await admin.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([]), Ct),
        ];

        foreach (var response in refused)
        {
            await AssertForbiddenAsync(response, AdministratorsOnly);
            response.Dispose();
        }

        Assert.Equal((target.FullName, true, false), (untouched.FullName, untouched.IsActive, untouched.WorkNetworkOnly));
        Assert.Contains(untouched.Roles, r => r.Name == StartingRoles.Administrator);
        Assert.All(allowed, response => Assert.True(response.IsSuccessStatusCode, $"{response.RequestMessage!.RequestUri} gave {(int)response.StatusCode}."));
        foreach (var response in allowed)
        {
            response.Dispose();
        }
    }

    [Fact]
    public async Task A_user_manager_assigns_only_roles_whose_every_permission_they_hold_on_each_channel()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var manager = await TestUsers.CreateAsync(admin, "yukseltici.atama", []);
        await SetUserPermissionsAsync(admin, manager.Id,
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersManage, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.DevicesView, Channels.Computer, UserPermissionEffect.Grant));
        using var managerClient = await factory.SignedInAsync("yukseltici.atama", TestUsers.Password);
        var held = await CreateRoleAsync(admin, "Kapsanan Rol", new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.DevicesView, Channels.Computer));
        var more = await CreateRoleAsync(admin, "Fazla Yetkili Rol", new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.RolesManage, Channels.Computer));
        var otherChannel = await CreateRoleAsync(admin, "Telefon Rolu", new PermissionGrant(IdentityPermissions.DevicesView, Channels.Phone));
        var target = await TestUsers.CreateAsync(admin, "hedef.atama", []);

        using var withMore = await managerClient.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([more.Id]), Ct);
        using var withOtherChannel = await managerClient.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([otherChannel.Id]), Ct);
        using var createWithMore = await managerClient.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("fazla.rollu", "Fazla Rollü", TestUsers.Password, RoleIds: [more.Id]), Ct);
        using var withHeld = await managerClient.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([held.Id]), Ct);
        using var createWithHeld = await managerClient.PostAsJsonAsync(
            "/api/users", new CreateUserRequest("kapsanan.rollu", "Kapsanan Rollü", TestUsers.Password, RoleIds: [held.Id]), Ct);
        var assignable = (await managerClient.GetFromJsonAsync<List<RoleReference>>("/api/users/assignable-roles", Ct))!;
        using var adminSets = await admin.PutAsJsonAsync($"/api/users/{target.Id}/roles", new SetUserRolesRequest([more.Id, otherChannel.Id]), Ct);
        var adminAssignable = (await admin.GetFromJsonAsync<List<RoleReference>>("/api/users/assignable-roles", Ct))!;

        await AssertForbiddenAsync(withMore, NotHeld);
        await AssertForbiddenAsync(withOtherChannel, NotHeld);
        await AssertForbiddenAsync(createWithMore, NotHeld);
        Assert.Equal(HttpStatusCode.NoContent, withHeld.StatusCode);
        Assert.Equal(HttpStatusCode.Created, createWithHeld.StatusCode);
        Assert.Contains(assignable, r => r.Id == held.Id);
        Assert.DoesNotContain(assignable, r => r.Id == more.Id || r.Id == otherChannel.Id || r.Name == StartingRoles.Administrator);
        Assert.Equal(HttpStatusCode.NoContent, adminSets.StatusCode);
        Assert.Contains(adminAssignable, r => r.Id == more.Id);
        Assert.Contains(adminAssignable, r => r.Name == StartingRoles.Administrator);
    }

    [Fact]
    public async Task A_user_manager_grants_or_lifts_only_permissions_they_hold_on_each_channel()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var manager = await TestUsers.CreateAsync(admin, "yukseltici.kisisel", []);
        await SetUserPermissionsAsync(admin, manager.Id,
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersManage, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant));
        using var managerClient = await factory.SignedInAsync("yukseltici.kisisel", TestUsers.Password);
        var target = await TestUsers.CreateAsync(admin, "hedef.kisisel", []);
        UserPermissionGrant login = new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant);

        using var notHeld = await SetAsync(managerClient, target.Id, login, new(IdentityPermissions.RolesManage, Channels.All, UserPermissionEffect.Grant));
        using var otherChannel = await SetAsync(managerClient, target.Id, login, new(IdentityPermissions.UsersView, Channels.Phone, UserPermissionEffect.Grant));
        using var forSelf = await SetAsync(managerClient, manager.Id, login,
            new(IdentityPermissions.UsersManage, Channels.All, UserPermissionEffect.Grant), new(IdentityPermissions.RolesManage, Channels.All, UserPermissionEffect.Grant));
        using var heldAndDeny = await SetAsync(managerClient, target.Id, login,
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant), new(IdentityPermissions.DevicesView, Channels.All, UserPermissionEffect.Deny));
        using var liftsDeny = await SetAsync(managerClient, target.Id, login, new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant));
        using var adminGrants = await SetAsync(admin, target.Id, login, new(IdentityPermissions.RolesManage, Channels.All, UserPermissionEffect.Grant));

        await AssertForbiddenAsync(notHeld, NotHeld);
        await AssertForbiddenAsync(otherChannel, NotHeld);
        await AssertForbiddenAsync(forSelf, NotHeld);
        Assert.Equal(HttpStatusCode.NoContent, heldAndDeny.StatusCode);
        await AssertForbiddenAsync(liftsDeny, NotHeld);
        Assert.Equal(HttpStatusCode.NoContent, adminGrants.StatusCode);
    }

    [Fact]
    public async Task A_role_manager_who_is_not_an_administrator_adds_only_permissions_they_hold_and_leaves_the_administrator_role_alone()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var manager = await TestUsers.CreateAsync(admin, "yukseltici.roller", []);
        await SetUserPermissionsAsync(admin, manager.Id,
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.RolesManage, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant));
        using var managerClient = await factory.SignedInAsync("yukseltici.roller", TestUsers.Password);
        var administratorRole = await RoleAsync(admin, StartingRoles.Administrator);
        using var created = await managerClient.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Rol Yoneticisinin Rolu"), Ct);
        var role = (await created.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        PermissionGrant login = new(IdentityPermissions.Login, Channels.All);

        using var administratorByManager = await SetRoleAsync(managerClient, administratorRole.Id, login);
        using var administratorByAdmin = await SetRoleAsync(admin, administratorRole.Id, login);
        using var notHeld = await SetRoleAsync(managerClient, role.Id, login, new(IdentityPermissions.UsersManage, Channels.Computer));
        using var otherChannel = await SetRoleAsync(managerClient, role.Id, login, new(IdentityPermissions.UsersView, Channels.Phone));
        using var held = await SetRoleAsync(managerClient, role.Id, login, new(IdentityPermissions.UsersView, Channels.Computer));
        using var adminAdds = await SetRoleAsync(admin, role.Id, login, new(IdentityPermissions.UsersView, Channels.Computer), new(IdentityPermissions.UsersManage, Channels.All));
        using var keepsWhatIsThere = await SetRoleAsync(managerClient, role.Id, login, new(IdentityPermissions.UsersManage, Channels.All));

        await AssertForbiddenAsync(administratorByManager, AdministratorsOnly);
        Assert.Equal(HttpStatusCode.BadRequest, administratorByAdmin.StatusCode);
        await AssertForbiddenAsync(notHeld, NotHeld);
        await AssertForbiddenAsync(otherChannel, NotHeld);
        Assert.Equal(HttpStatusCode.NoContent, held.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, adminAdds.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, keepsWhatIsThere.StatusCode);
    }

    [Fact]
    public async Task A_device_manager_who_is_not_an_administrator_cannot_revoke_or_narrow_a_device_open_to_an_administrator()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var manager = (await factory.SignedInWithAsync(admin, "yukseltici.cihaz", IdentityPermissions.DevicesManage, IdentityPermissions.DevicesView)).Client;
        var worker = await TestUsers.CreateAsync(admin, "cihaz.calisani", []);
        var otherAdministrator = await CreateAdministratorAsync(admin, "cihaz.yonetici");
        await TestUsers.CreateAsync(admin, "cihaz.herkes", []);
        var forWorker = await ApprovedDeviceOfAsync(admin, "cihaz.calisani", allowAllUsers: false, [worker.Id]);
        var forAdministrator = await ApprovedDeviceOfAsync(admin, "cihaz.yonetici", allowAllUsers: false, [otherAdministrator.Id]);
        var forEveryone = await ApprovedDeviceOfAsync(admin, "cihaz.herkes", allowAllUsers: true, []);

        using var revokeForEveryone = await manager.PostAsJsonAsync($"/api/devices/{forEveryone}/revoke", new { }, Ct);
        using var revokeForAdministrator = await manager.PostAsJsonAsync($"/api/devices/{forAdministrator}/revoke", new { }, Ct);
        using var narrowForAdministrator = await manager.PostAsJsonAsync(
            $"/api/devices/{forAdministrator}/approve", new ApproveDeviceRequest("Daraltılan", Channels.Computer, null, false, [worker.Id]), Ct);
        using var narrowForEveryone = await manager.PostAsJsonAsync(
            $"/api/devices/{forEveryone}/approve", new ApproveDeviceRequest("Daraltılan", Channels.Computer, null, false, [worker.Id]), Ct);
        using var revokeForWorker = await manager.PostAsJsonAsync($"/api/devices/{forWorker}/revoke", new { }, Ct);
        using var adminNarrows = await admin.PostAsJsonAsync(
            $"/api/devices/{forEveryone}/approve", new ApproveDeviceRequest("Daraltılan", Channels.Computer, null, false, [worker.Id]), Ct);
        using var adminRevokes = await admin.PostAsJsonAsync($"/api/devices/{forAdministrator}/revoke", new { }, Ct);

        await AssertForbiddenAsync(revokeForEveryone, AdministratorsOnly);
        await AssertForbiddenAsync(revokeForAdministrator, AdministratorsOnly);
        await AssertForbiddenAsync(narrowForAdministrator, AdministratorsOnly);
        await AssertForbiddenAsync(narrowForEveryone, AdministratorsOnly);
        Assert.Equal(HttpStatusCode.NoContent, revokeForWorker.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, adminNarrows.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, adminRevokes.StatusCode);
    }

    [Fact]
    public async Task A_user_manager_gives_location_access_only_up_to_their_own_level_there()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var operated = await admin.CreateBranchAsync();
        var viewed = await admin.CreateBranchAsync();
        var foreign = await admin.CreateBranchAsync();
        var manager = await TestUsers.CreateAsync(admin, "yukseltici.lokasyon", [IdentityPermissions.UsersManage]);
        using var setManager = await SetAccessAsync(admin, manager.Id, new(operated.Id, BranchAccessLevel.Operate), new(viewed.Id, BranchAccessLevel.View));
        Assert.Equal(HttpStatusCode.NoContent, setManager.StatusCode);
        using var managerClient = await factory.SignedInAsync("yukseltici.lokasyon", TestUsers.Password);
        var target = await TestUsers.CreateAsync(admin, "hedef.lokasyon", []);

        using var foreignLocation = await SetAccessAsync(managerClient, target.Id, new UserBranchAccessEntry(foreign.Id, BranchAccessLevel.View));
        using var raisedPastOwn = await SetAccessAsync(managerClient, target.Id, new UserBranchAccessEntry(viewed.Id, BranchAccessLevel.Operate));
        using var selfRaise = await SetAccessAsync(
            managerClient, manager.Id, new(operated.Id, BranchAccessLevel.Operate), new(viewed.Id, BranchAccessLevel.Operate));
        using var ownLevels = await SetAccessAsync(
            managerClient, target.Id, new(operated.Id, BranchAccessLevel.Operate), new(viewed.Id, BranchAccessLevel.View));
        using var lowered = await SetAccessAsync(managerClient, target.Id, new UserBranchAccessEntry(operated.Id, BranchAccessLevel.View));
        using var removed = await SetAccessAsync(managerClient, target.Id);
        using var adminGrants = await SetAccessAsync(admin, target.Id, new UserBranchAccessEntry(foreign.Id, BranchAccessLevel.Operate));

        await AssertForbiddenAsync(foreignLocation, BranchNotHeld);
        await AssertForbiddenAsync(raisedPastOwn, BranchNotHeld);
        await AssertForbiddenAsync(selfRaise, BranchNotHeld);
        Assert.Equal(HttpStatusCode.NoContent, ownLevels.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, lowered.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, removed.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, adminGrants.StatusCode);
    }

    [Fact]
    public async Task A_user_manager_who_is_not_an_administrator_cannot_change_their_own_work_network_flag()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var manager = await TestUsers.CreateAsync(admin, "yukseltici.ag", [IdentityPermissions.UsersManage]);
        using var managerClient = await factory.SignedInAsync("yukseltici.ag", TestUsers.Password);
        var other = await TestUsers.CreateAsync(admin, "hedef.ag", []);

        using var setOwn = await managerClient.PutAsJsonAsync(
            $"/api/users/{manager.Id}", new UpdateUserRequest(manager.FullName, null, null, WorkNetworkOnly: true), Ct);
        using var flagged = await admin.PutAsJsonAsync(
            $"/api/users/{manager.Id}", new UpdateUserRequest(manager.FullName, null, null, WorkNetworkOnly: true), Ct);
        using var clearOwn = await managerClient.PutAsJsonAsync(
            $"/api/users/{manager.Id}", new UpdateUserRequest(manager.FullName, null, null, WorkNetworkOnly: false), Ct);
        using var renameOwn = await managerClient.PutAsJsonAsync(
            $"/api/users/{manager.Id}", new UpdateUserRequest("Yeni Ad", null, null), Ct);
        using var sameValue = await managerClient.PutAsJsonAsync(
            $"/api/users/{manager.Id}", new UpdateUserRequest("Yeni Ad", null, null, WorkNetworkOnly: true), Ct);
        using var flagOther = await managerClient.PutAsJsonAsync(
            $"/api/users/{other.Id}", new UpdateUserRequest(other.FullName, null, null, WorkNetworkOnly: true), Ct);
        var stored = (await admin.GetFromJsonAsync<List<UserSummary>>("/api/users", Ct))!.Single(u => u.Id == manager.Id);

        await AssertForbiddenAsync(setOwn, AdministratorsOnly);
        Assert.Equal(HttpStatusCode.OK, flagged.StatusCode);
        await AssertForbiddenAsync(clearOwn, AdministratorsOnly);
        Assert.Equal(HttpStatusCode.OK, renameOwn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, sameValue.StatusCode);
        Assert.Equal(HttpStatusCode.OK, flagOther.StatusCode);
        Assert.True(stored.WorkNetworkOnly);
    }

    [Fact]
    public async Task A_device_manager_may_revoke_a_device_listed_only_for_an_inactive_administrator()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var manager = (await factory.SignedInWithAsync(admin, "yukseltici.pasif", IdentityPermissions.DevicesManage, IdentityPermissions.DevicesView)).Client;
        var inactive = await CreateAdministratorAsync(admin, "pasif.yonetici");
        await TestUsers.CreateAsync(admin, "pasif.herkes", []);
        var forInactive = await ApprovedDeviceOfAsync(admin, "pasif.yonetici", allowAllUsers: false, [inactive.Id]);
        var forEveryone = await ApprovedDeviceOfAsync(admin, "pasif.herkes", allowAllUsers: true, []);
        using var deactivate = await admin.PutAsJsonAsync($"/api/users/{inactive.Id}/status", new SetUserStatusRequest(false), Ct);
        Assert.Equal(HttpStatusCode.OK, deactivate.StatusCode);

        using var revokeForInactive = await manager.PostAsJsonAsync($"/api/devices/{forInactive}/revoke", new { }, Ct);
        using var revokeForEveryone = await manager.PostAsJsonAsync($"/api/devices/{forEveryone}/revoke", new { }, Ct);

        Assert.Equal(HttpStatusCode.NoContent, revokeForInactive.StatusCode);
        await AssertForbiddenAsync(revokeForEveryone, AdministratorsOnly);
    }

    /// <summary>The device is given to an administrator while a device manager revokes it: the guard must judge the device as it is then.</summary>
    [Fact]
    public async Task Revoking_a_device_waits_for_the_edit_that_gives_it_to_an_administrator()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var manager = (await factory.SignedInWithAsync(admin, "yukseltici.yaris", IdentityPermissions.DevicesManage, IdentityPermissions.DevicesView)).Client;
        var worker = await TestUsers.CreateAsync(admin, "yaris.calisani", []);
        var device = await ApprovedDeviceOfAsync(admin, "yaris.calisani", allowAllUsers: false, [worker.Id]);

        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        async Task<object?> SqlAsync(string sql)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            return await command.ExecuteScalarAsync(Ct);
        }

        await SqlAsync($"UPDATE [identity].RegisteredDevices SET AllowAllUsers = 1 WHERE Id = '{device}'");
        var revoking = manager.PostAsJsonAsync($"/api/devices/{device}/revoke", new { }, Ct);
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while ((int)(await SqlAsync("SELECT COUNT(*) FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID"))! == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "The revoke never waited.");
            await Task.Delay(50, Ct);
        }

        await transaction.CommitAsync(Ct);
        using var refused = await revoking;

        await AssertForbiddenAsync(refused, AdministratorsOnly);
        Assert.Equal(DeviceStatus.Approved, (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices", Ct))!.Single(d => d.Id == device).Status);
    }

    private static Task<HttpResponseMessage> SetAccessAsync(HttpClient client, Guid userId, params UserBranchAccessEntry[] access) =>
        client.PutAsJsonAsync($"/api/users/{userId}/branch-access", new SetUserBranchAccessRequest(access), Ct);

    private static async Task AssertForbiddenAsync(HttpResponseMessage response, string message)
    {
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        using var problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(message, problem.RootElement.GetProperty("title").GetString());
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name) =>
        (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!.Single(role => role.Name == name);

    private static async Task<RoleSummary> CreateRoleAsync(HttpClient admin, string name, params PermissionGrant[] grants)
    {
        using var created = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest(name), Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var role = (await created.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        using var set = await SetRoleAsync(admin, role.Id, grants);
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        return role;
    }

    private static Task<HttpResponseMessage> SetRoleAsync(HttpClient client, Guid roleId, params PermissionGrant[] grants) =>
        client.PutAsJsonAsync($"/api/roles/{roleId}/permissions", new SetRolePermissionsRequest(grants), Ct);

    private static Task<HttpResponseMessage> SetAsync(HttpClient client, Guid userId, params UserPermissionGrant[] grants) =>
        client.PutAsJsonAsync($"/api/users/{userId}/permissions", new SetUserPermissionsRequest(grants), Ct);

    private static async Task SetUserPermissionsAsync(HttpClient admin, Guid userId, params UserPermissionGrant[] grants)
    {
        using var response = await SetAsync(admin, userId, grants);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<UserSummary> CreateAdministratorAsync(HttpClient admin, string userName)
    {
        var administratorRole = await RoleAsync(admin, StartingRoles.Administrator);
        using var create = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", TestUsers.Password, RoleIds: [administratorRole.Id]), Ct);
        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        return (await create.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
    }

    /// <summary>Signs the user in on a new device, which registers it, and has the administrator approve it.</summary>
    private async Task<Guid> ApprovedDeviceOfAsync(HttpClient admin, string userName, bool allowAllUsers, IReadOnlyList<Guid> allowedUserIds)
    {
        using var client = await factory.SignedInAsync(userName, TestUsers.Password);
        var devices = (await admin.GetFromJsonAsync<List<RegisteredDeviceSummary>>("/api/devices", Ct))!;
        var device = devices.Single(d => d.Status == DeviceStatus.Pending && d.RequestedBy?.UserName == userName);
        using var approve = await admin.PostAsJsonAsync(
            $"/api/devices/{device.Id}/approve", new ApproveDeviceRequest($"{userName} cihazı", Channels.Computer, null, allowAllUsers, allowedUserIds), Ct);
        Assert.Equal(HttpStatusCode.NoContent, approve.StatusCode);
        return device.Id;
    }
}
