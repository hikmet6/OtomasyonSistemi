using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The catalog permissions reach the starting roles named in their definitions (the mechanism itself was built with issue 04).</summary>
public sealed class CatalogDefaultRoleTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData(StartingRoles.BranchManager)]
    [InlineData(StartingRoles.Sales)]
    [InlineData(StartingRoles.Warehouse)]
    public async Task Viewing_products_reaches_every_starting_role_on_every_channel(string roleName)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Contains(role.Permissions, g => g.Key == CatalogPermissions.ProductsView && g.Channels == Channels.All);
    }

    [Theory]
    [InlineData(StartingRoles.BranchManager, true)]
    [InlineData(StartingRoles.Sales, true)]
    [InlineData(StartingRoles.Warehouse, false)]
    public async Task Seeing_the_list_price_reaches_the_branch_manager_and_sales_only(string roleName, bool granted)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var role = await RoleAsync(admin, roleName);

        Assert.Equal(granted, role.Permissions.Any(g => g.Key == CatalogPermissions.PriceView && g.Channels == Channels.All));
    }

    [Fact]
    public async Task Managing_products_and_definitions_is_left_to_the_administrator()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        foreach (var name in StartingRoles.NonAdministrators)
        {
            var role = await RoleAsync(admin, name);
            Assert.DoesNotContain(role.Permissions, g => g.Key is CatalogPermissions.ProductsManage or CatalogPermissions.DefinitionsManage);
        }

        var administrator = await RoleAsync(admin, StartingRoles.Administrator);
        Assert.Contains(administrator.Permissions, g => g.Key == CatalogPermissions.ProductsManage);
        Assert.Contains(administrator.Permissions, g => g.Key == CatalogPermissions.DefinitionsManage);
        Assert.Contains(administrator.Permissions, g => g.Key == CatalogPermissions.PriceView);
    }

    [Theory]
    [InlineData(CatalogPermissions.EquivalenceView)]
    [InlineData(CatalogPermissions.EquivalenceManage)]
    [InlineData(CatalogPermissions.EquivalenceExceptionsManage)]
    public async Task The_equivalence_permissions_reach_the_branch_manager_only(string key)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var manager = await RoleAsync(admin, StartingRoles.BranchManager);
        var sales = await RoleAsync(admin, StartingRoles.Sales);
        var warehouse = await RoleAsync(admin, StartingRoles.Warehouse);

        Assert.Contains(manager.Permissions, g => g.Key == key && g.Channels == Channels.All);
        Assert.DoesNotContain(sales.Permissions, g => g.Key == key);
        Assert.DoesNotContain(warehouse.Permissions, g => g.Key == key);
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        return Assert.Single(roles!, role => role.Name == name);
    }
}
