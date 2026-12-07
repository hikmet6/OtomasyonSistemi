using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The bin permissions reach the starting roles the owner chose (issue 09, S5: only the branch manager opens bins).</summary>
public sealed class InventoryDefaultRoleTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StartingRoles.BranchManager, true, true, true)]
    [InlineData(StartingRoles.Sales, true, false, false)]
    [InlineData(StartingRoles.Warehouse, true, false, true)]
    [InlineData(StartingRoles.Administrator, true, true, true)]
    public async Task The_bin_permissions_reach_the_starting_roles_on_every_channel(string roleName, bool view, bool manage, bool print)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Equal(view, role.Permissions.Any(g => g.Key == InventoryPermissions.BinsView && g.Channels == Channels.All));
        Assert.Equal(manage, role.Permissions.Any(g => g.Key == InventoryPermissions.BinsManage && g.Channels == Channels.All));
        Assert.Equal(print, role.Permissions.Any(g => g.Key == InventoryPermissions.BinsPrintLabels && g.Channels == Channels.All));
    }

    [Theory]
    [InlineData(StartingRoles.BranchManager, true, true, false)]
    [InlineData(StartingRoles.Sales, true, false, false)]
    [InlineData(StartingRoles.Warehouse, true, false, false)]
    [InlineData(StartingRoles.Administrator, true, true, true)]
    public async Task The_stock_permissions_reach_the_starting_roles_and_cost_only_the_administrator(
        string roleName, bool view, bool manageConditions, bool cost)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Equal(view, role.Permissions.Any(g => g.Key == InventoryPermissions.StockView && g.Channels == Channels.All));
        Assert.Equal(manageConditions, role.Permissions.Any(g => g.Key == InventoryPermissions.StorageConditionsManage && g.Channels == Channels.All));
        Assert.Equal(cost, role.Permissions.Any(g => g.Key == InventoryPermissions.CostView));
    }

    [Fact]
    public void The_sale_price_permission_is_defined_once_by_the_Inventory_module_under_the_same_key()
    {
        var definitions = factory.Services.GetServices<PermissionDefinition>().Where(d => d.Key == InventoryPermissions.PriceView).ToList();

        Assert.Equal(CatalogPermissions.PriceView, InventoryPermissions.PriceView);
        var definition = Assert.Single(definitions);
        Assert.Equal([StartingRoles.BranchManager, StartingRoles.Sales], definition.DefaultRoles!);
        Assert.Equal(1, factory.Services.GetServices<PermissionDefinition>().Count(d => d.Key == InventoryPermissions.CostView && d.DefaultRoles is not { Count: > 0 }));
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        return Assert.Single(roles!, role => role.Name == name);
    }
}
