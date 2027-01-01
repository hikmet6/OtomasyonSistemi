using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

public sealed class PermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Password = "Izin-sifre-1";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Role_permission_lets_the_roles_members_use_the_feature()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "rol.uyesi");
        var role = await RoleAsync(admin, "Depo Personeli");

        using var grant = await admin.PutAsJsonAsync($"/api/roles/{role.Id}/permissions", new SetRolePermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersView, Channels.Computer)]), Ct);
        using var assign = await admin.PutAsJsonAsync($"/api/users/{user.Id}/roles", new SetUserRolesRequest([role.Id]), Ct);
        using var member = await factory.SignedInAsync("rol.uyesi", Password);
        using var list = await member.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, assign.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Fact]
    public async Task Permission_granted_only_for_phones_is_refused_on_a_computer()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "sadece.telefon");
        var role = await RoleAsync(admin, "Satış Personeli");
        await SetRolePermissionsAsync(admin, role, new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersView, Channels.Phone));
        await SetRolesAsync(admin, user, role);
        using var member = await factory.SignedInAsync("sadece.telefon", Password);

        using var fromComputer = await member.GetAsync("/api/users", Ct);
        using var fromPhone = await member.SendAsync(OnPhone(HttpMethod.Get, "/api/users"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, fromComputer.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fromPhone.StatusCode);
    }

    [Fact]
    public async Task Personal_deny_overrides_what_the_role_grants()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "engellenen");
        var role = await RoleAsync(admin, "Şube Sorumlusu");
        await SetRolePermissionsAsync(admin, role, new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersView, Channels.All));
        await SetRolesAsync(admin, user, role);

        using var deny = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.UsersView, Channels.All, UserPermissionEffect.Deny)]), Ct);
        using var member = await factory.SignedInAsync("engellenen", Password);
        using var list = await member.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.NoContent, deny.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, list.StatusCode);
    }

    [Fact]
    public async Task Personal_grant_works_without_any_role()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "kisisel.izinli");

        using var grant = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
        [
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Grant),
        ]), Ct);
        using var member = await factory.SignedInAsync("kisisel.izinli", Password);
        using var list = await member.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        Assert.Equal(HttpStatusCode.OK, list.StatusCode);
    }

    [Fact]
    public async Task A_permission_missing_from_the_catalog_cannot_be_granted()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "uydurma.izin");
        var role = await RoleAsync(admin, "Depo Personeli");

        using var toRole = await admin.PutAsJsonAsync($"/api/roles/{role.Id}/permissions",
            new SetRolePermissionsRequest([new("Stok.Uydurma.Islem", Channels.All)]), Ct);
        using var toUser = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new("Stok.Uydurma.Islem", Channels.All, UserPermissionEffect.Grant)]), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, toRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, toUser.StatusCode);
    }

    [Fact]
    public async Task A_channel_value_outside_the_known_channels_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "bilinmez.kanal");
        using var created = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Bilinmez Kanal Rolu"), Ct);
        var role = (await created.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        var unknown = (Channels)8;

        using var toRole = await admin.PutAsJsonAsync($"/api/roles/{role.Id}/permissions",
            new SetRolePermissionsRequest([new(IdentityPermissions.UsersView, Channels.Computer | unknown)]), Ct);
        using var toUser = await admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.UsersView, unknown, UserPermissionEffect.Grant)]), Ct);

        await BranchTests.AssertValidationAsync(toRole, "permissions");
        await BranchTests.AssertValidationAsync(toUser, "permissions");
        Assert.Contains("geçersiz kanal", await toRole.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Administrator_can_add_a_role_and_give_it_permissions()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        using var create = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Muhasebe"), Ct);
        var role = await RoleAsync(admin, "Muhasebe");
        await SetRolePermissionsAsync(admin, role, new PermissionGrant(IdentityPermissions.Login, Channels.Computer));
        var updated = await RoleAsync(admin, "Muhasebe");

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(new[] { new PermissionGrant(IdentityPermissions.Login, Channels.Computer) }, updated.Permissions);
    }

    [Fact]
    public async Task Catalog_lists_every_permission_the_code_defines()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var catalog = await admin.GetFromJsonAsync<List<PermissionDefinition>>("/api/permissions", Ct);

        string[] expected =
            [IdentityPermissions.UsersManage, IdentityPermissions.RolesManage, IdentityPermissions.UsersView, IdentityPermissions.Login,
             IdentityPermissions.DevicesView, IdentityPermissions.DevicesManage,
             OrganizationPermissions.BranchesView, OrganizationPermissions.BranchesManage, OrganizationPermissions.RatesManage, OrganizationPermissions.CompanyManage,
             PartiesPermissions.PartiesView, PartiesPermissions.PartiesDetails, PartiesPermissions.PartiesManage,
             CatalogPermissions.ProductsView, CatalogPermissions.ProductsManage, CatalogPermissions.DefinitionsManage, CatalogPermissions.PriceView,
             CatalogPermissions.EquivalenceView, CatalogPermissions.EquivalenceManage, CatalogPermissions.EquivalenceExceptionsManage,
             InventoryPermissions.BinsView, InventoryPermissions.BinsManage, InventoryPermissions.BinsPrintLabels,
             InventoryPermissions.StockView, InventoryPermissions.StorageConditionsManage, InventoryPermissions.CostView, InventoryPermissions.CostChange,
             InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust, InventoryPermissions.StockExitSell,
             InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse, InventoryPermissions.StockMoveMove,
             InventoryPermissions.StockMoveCorrect, InventoryPermissions.StockConditionChange, InventoryPermissions.DamagedMark,
             InventoryPermissions.DamagedRestore, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate,
             InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsCancel, InventoryPermissions.ReservationsExtend,
             InventoryPermissions.ReasonsManage, InventoryPermissions.AllocationOverride, InventoryPermissions.CountsView, InventoryPermissions.CountsPerform,
             InventoryPermissions.CountsApprove, InventoryPermissions.CountsDifferences,
             InventoryPermissions.BinsImport, InventoryPermissions.BinsExport, InventoryPermissions.OpeningStockImport,
             InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.MovementsReverse,
             InventoryPermissions.StockExport, InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform,
             InventoryPermissions.ReceivingApprove, InventoryPermissions.ReceivingExport,
             PartiesPermissions.PartiesImport, PartiesPermissions.PartiesExport,
             CatalogPermissions.ProductsImport, CatalogPermissions.ProductsExport, CatalogPermissions.DefinitionsImport, CatalogPermissions.DefinitionsExport,
             CatalogPermissions.EquivalenceImport, CatalogPermissions.EquivalenceExport,
             CatalogPermissions.EquivalenceExceptionsImport, CatalogPermissions.EquivalenceExceptionsExport,
             PutawayPermissions.View, PutawayPermissions.Perform, PutawayPermissions.Export,
             PickListPermissions.View, PickListPermissions.Execute, PickListPermissions.Export,
             InventoryPermissions.PurchaseSuggestionView, InventoryPermissions.PurchaseSuggestionExport,
             DeliveryNotePermissions.View, DeliveryNotePermissions.Export, InventoryPermissions.PriceChange,
             TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, TransferPermissions.Resolve, TransferPermissions.Export,
             CrmPermissions.ContactsView, CrmPermissions.ContactsDetails, CrmPermissions.ContactsManage,
             CrmPermissions.ActivitiesView, CrmPermissions.ActivitiesManage,
             CrmPermissions.QuotesView, CrmPermissions.QuotesManage, CrmPermissions.QuoteSettingsManage, CrmPermissions.QuotesExport,
             CrmPermissions.DiscountsManage,
             JobsPermissions.Manage];
        Assert.Equal(expected.Order(StringComparer.Ordinal), catalog!.Select(p => p.Key).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_user_without_the_login_permission_cannot_sign_in_even_with_the_right_password()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await CreateUserAsync(admin, "girisi.yok");
        using var client = factory.CreateClient();

        using var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest("girisi.yok", Password), Ct);
        using var me = await client.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, login.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, me.StatusCode);
    }

    [Fact]
    public async Task Denying_the_login_permission_ends_an_open_session()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "oturumu.kesilen");
        await SetUserPermissionsAsync(admin, user, new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant));
        using var member = await factory.SignedInAsync("oturumu.kesilen", Password);

        await SetUserPermissionsAsync(admin, user, new UserPermissionGrant(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Deny));
        using var me = await member.GetAsync("/api/auth/me", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, me.StatusCode);
    }

    [Fact]
    public async Task Profile_lists_the_permissions_of_the_channel_the_request_comes_from()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "kanal.profili");
        await SetUserPermissionsAsync(admin, user,
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Phone, UserPermissionEffect.Grant));
        using var member = await factory.SignedInAsync("kanal.profili", Password);

        var fromComputer = await member.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);
        using var phoneResponse = await member.SendAsync(OnPhone(HttpMethod.Get, "/api/auth/me"), Ct);
        var fromPhone = await phoneResponse.Content.ReadFromJsonAsync<CurrentUserResponse>(Ct);

        Assert.Equal(new[] { IdentityPermissions.Login }, fromComputer!.Permissions);
        Assert.Equal(new[] { IdentityPermissions.UsersView, IdentityPermissions.Login }.Order(StringComparer.Ordinal), fromPhone!.Permissions);
    }

    [Fact]
    public async Task Effective_permissions_show_where_each_permission_comes_from()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "kaynak.goster");
        var role = await RoleAsync(admin, "Şube Sorumlusu");
        await SetRolePermissionsAsync(admin, role, new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersView, Channels.All));
        await SetRolesAsync(admin, user, role);
        await SetUserPermissionsAsync(admin, user, new UserPermissionGrant(IdentityPermissions.UsersView, Channels.All, UserPermissionEffect.Deny));

        var effective = await admin.GetFromJsonAsync<List<EffectivePermission>>(
            $"/api/users/{user.Id}/effective-permissions?channel={Channels.Computer}", Ct);

        var login = Assert.Single(effective!, p => p.Key == IdentityPermissions.Login);
        var usersView = Assert.Single(effective!, p => p.Key == IdentityPermissions.UsersView);
        Assert.True(login.Granted);
        Assert.Equal(new[] { new PermissionSource(PermissionSourceKind.Role, "Şube Sorumlusu") }, login.Sources);
        Assert.False(usersView.Granted);
        Assert.Equal(
            new[] { new PermissionSource(PermissionSourceKind.Role, "Şube Sorumlusu"), new PermissionSource(PermissionSourceKind.UserDeny) },
            usersView.Sources);
    }

    [Fact]
    public async Task The_last_administrator_keeps_the_administrator_role_and_stays_active()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var self = await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);

        using var dropRole = await admin.PutAsJsonAsync($"/api/users/{self!.Id}/roles", new SetUserRolesRequest([]), Ct);
        using var deactivate = await admin.PutAsJsonAsync($"/api/users/{self.Id}/status", new SetUserStatusRequest(IsActive: false), Ct);
        using var stillWorks = await admin.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, dropRole.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, deactivate.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillWorks.StatusCode);
    }

    [Fact]
    public async Task An_administrator_cannot_be_given_a_personal_deny()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var self = await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);

        using var deny = await admin.PutAsJsonAsync($"/api/users/{self!.Id}/permissions", new SetUserPermissionsRequest(
            [new UserPermissionGrant(IdentityPermissions.RolesManage, Channels.All, UserPermissionEffect.Deny)]), Ct);
        using var stillWorks = await admin.GetAsync("/api/roles", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, deny.StatusCode);
        Assert.Equal(HttpStatusCode.OK, stillWorks.StatusCode);
    }

    [Fact]
    public async Task Effective_permissions_are_asked_for_exactly_one_channel()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var self = await admin.GetFromJsonAsync<CurrentUserResponse>("/api/auth/me", Ct);

        using var combined = await admin.GetAsync($"/api/users/{self!.Id}/effective-permissions?channel={Channels.All}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, combined.StatusCode);
    }

    [Fact]
    public async Task The_same_permission_can_be_granted_on_one_channel_and_denied_on_another()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var user = await CreateUserAsync(admin, "telefonda.var");
        await SetUserPermissionsAsync(admin, user,
            new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Phone, UserPermissionEffect.Grant),
            new(IdentityPermissions.UsersView, Channels.Computer, UserPermissionEffect.Deny));
        using var member = await factory.SignedInAsync("telefonda.var", Password);

        using var fromPhone = await member.SendAsync(OnPhone(HttpMethod.Get, "/api/users"), Ct);
        using var fromComputer = await member.GetAsync("/api/users", Ct);

        Assert.Equal(HttpStatusCode.OK, fromPhone.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, fromComputer.StatusCode);
    }
    [Fact]
    public async Task Assignable_roles_and_the_permission_catalog_are_readable_without_managing_roles()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var manager = await CreateUserAsync(admin, "kullanici.yoneticisi");
        var viewer = await CreateUserAsync(admin, "sadece.goruntuler");
        using var created = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Atanabilir Rol Deneme"), Ct);
        var managerRole = (await created.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        using var created2 = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest("Sadece Goruntule Rolu"), Ct);
        var viewerRole = (await created2.Content.ReadFromJsonAsync<RoleSummary>(Ct))!;
        await SetRolePermissionsAsync(admin, managerRole, new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersManage, Channels.Computer));
        await SetRolePermissionsAsync(admin, viewerRole, new(IdentityPermissions.Login, Channels.All), new(IdentityPermissions.UsersView, Channels.Computer));
        await SetRolesAsync(admin, manager, managerRole);
        await SetRolesAsync(admin, viewer, viewerRole);
        using var managerClient = await factory.SignedInAsync("kullanici.yoneticisi", Password);
        using var viewerClient = await factory.SignedInAsync("sadece.goruntuler", Password);
        using var anonymous = factory.CreateClient();

        var roles = await managerClient.GetFromJsonAsync<List<RoleReference>>("/api/users/assignable-roles", Ct);
        using var asViewer = await viewerClient.GetAsync("/api/users/assignable-roles", Ct);
        using var asAnonymous = await anonymous.GetAsync("/api/users/assignable-roles", Ct);
        using var rolesEndpoint = await managerClient.GetAsync("/api/roles", Ct);
        using var catalogForViewer = await viewerClient.GetAsync("/api/permissions", Ct);
        using var catalogAnonymous = await anonymous.GetAsync("/api/permissions", Ct);

        Assert.Contains(roles!, role => role.Id == managerRole.Id && role.Name == "Atanabilir Rol Deneme");
        Assert.DoesNotContain(roles!, role => role.Name == "Yönetici");
        Assert.Equal(HttpStatusCode.Forbidden, asViewer.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, asAnonymous.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, rolesEndpoint.StatusCode);
        Assert.Equal(HttpStatusCode.OK, catalogForViewer.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, catalogAnonymous.StatusCode);
    }


    private static async Task SetUserPermissionsAsync(HttpClient admin, UserSummary user, params UserPermissionGrant[] permissions)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(permissions), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static HttpRequestMessage OnPhone(HttpMethod method, string path)
    {
        var request = new HttpRequestMessage(method, path);
        request.Headers.Add(HeaderRequestChannel.Header, nameof(Channels.Phone));
        return request;
    }

    private static async Task SetRolePermissionsAsync(HttpClient admin, RoleSummary role, params PermissionGrant[] grants)
    {
        using var response = await admin.PutAsJsonAsync($"/api/roles/{role.Id}/permissions", new SetRolePermissionsRequest(grants), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task SetRolesAsync(HttpClient admin, UserSummary user, params RoleSummary[] roles)
    {
        using var response = await admin.PutAsJsonAsync(
            $"/api/users/{user.Id}/roles", new SetUserRolesRequest([.. roles.Select(r => r.Id)]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    private static async Task<UserSummary> CreateUserAsync(HttpClient admin, string userName)
    {
        using var response = await admin.PostAsJsonAsync(
            "/api/users", new CreateUserRequest(userName, $"Test {userName}", Password), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<UserSummary>(Ct))!;
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        return Assert.Single(roles!, role => role.Name == name);
    }
}
