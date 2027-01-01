using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>A permission a module adds reaches the starting roles named in its definition, once.</summary>
public sealed class DefaultRolePermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StartingRoles.BranchManager)]
    [InlineData(StartingRoles.Sales)]
    [InlineData(StartingRoles.Warehouse)]
    public async Task Viewing_locations_and_parties_reaches_every_starting_role_on_every_channel(string roleName)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Contains(role.Permissions, g => g.Key == OrganizationPermissions.BranchesView && g.Channels == Channels.All);
        Assert.Contains(role.Permissions, g => g.Key == PartiesPermissions.PartiesView && g.Channels == Channels.All);
    }

    [Theory]
    [InlineData(StartingRoles.BranchManager, true)]
    [InlineData(StartingRoles.Sales, true)]
    [InlineData(StartingRoles.Warehouse, false)]
    public async Task Managing_parties_reaches_the_branch_manager_and_sales_only(string roleName, bool granted)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Equal(granted, role.Permissions.Any(g => g.Key == PartiesPermissions.PartiesManage));
    }

    [Theory]
    [InlineData(StartingRoles.BranchManager, true)]
    [InlineData(StartingRoles.Sales, true)]
    [InlineData(StartingRoles.Warehouse, false)]
    [InlineData(StartingRoles.Administrator, true)]
    public async Task Seeing_party_details_reaches_the_branch_manager_sales_and_the_administrator_only(string roleName, bool granted)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Equal(granted, role.Permissions.Any(g => g.Key == PartiesPermissions.PartiesDetails && g.Channels == Channels.All));
    }

    [Theory]
    [InlineData(StartingRoles.BranchManager, true, true, true)]
    [InlineData(StartingRoles.Warehouse, true, false, false)]
    [InlineData(StartingRoles.Sales, false, false, false)]
    public async Task Goods_receipt_reaches_every_role_to_see_the_warehouse_to_count_and_the_branch_manager_to_decide(
        string roleName, bool performs, bool approves, bool exports)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Contains(role.Permissions, g => g.Key == InventoryPermissions.ReceivingView);
        Assert.Equal(performs, role.Permissions.Any(g => g.Key == InventoryPermissions.ReceivingPerform));
        Assert.Equal(approves, role.Permissions.Any(g => g.Key == InventoryPermissions.ReceivingApprove));
        Assert.Equal(exports, role.Permissions.Any(g => g.Key == InventoryPermissions.ReceivingExport));
    }

    [Theory]
    [InlineData(OrganizationPermissions.BranchesManage)]
    [InlineData(OrganizationPermissions.RatesManage)]
    [InlineData(OrganizationPermissions.CompanyManage)]
    public async Task Managing_locations_the_general_rate_and_the_company_is_left_to_the_administrator(string key)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        foreach (var name in StartingRoles.NonAdministrators)
        {
            Assert.DoesNotContain((await RoleAsync(admin, name)).Permissions, g => g.Key == key);
        }

        Assert.Contains((await RoleAsync(admin, StartingRoles.Administrator)).Permissions, g => g.Key == key);
    }

    [Fact]
    public async Task A_grant_an_administrator_takes_back_is_not_given_again_at_the_next_startup()
    {
        // Its own database: taking a grant away would change what the other tests of this class see.
        await using var own = new OtomasyonApiFactory();
        using var admin = await own.SignedInAsAdministratorAsync();
        var role = await RoleAsync(admin, StartingRoles.Warehouse);
        using var revoke = await admin.PutAsJsonAsync(
            $"/api/roles/{role.Id}/permissions",
            new SetRolePermissionsRequest([.. role.Permissions.Where(g => g.Key != PartiesPermissions.PartiesView)]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, revoke.StatusCode);

        await own.Services.InitializeIdentityModuleAsync(Ct);

        Assert.DoesNotContain((await RoleAsync(admin, StartingRoles.Warehouse)).Permissions, g => g.Key == PartiesPermissions.PartiesView);
        Assert.Contains((await RoleAsync(admin, StartingRoles.Warehouse)).Permissions, g => g.Key == OrganizationPermissions.BranchesView);
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        return Assert.Single(roles!, role => role.Name == name);
    }
}
