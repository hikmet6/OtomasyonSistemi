using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The inventory permissions reach the starting roles the owner chose: bins (issue 09, S5: only the branch manager opens
/// bins), stock (issue 10), the operation keys of issue 11, the count keys of issue 12 and the report keys of issue 15.
/// </summary>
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
        // T2-04, K26: changing a written price is one more permission, the branch manager's.
        var change = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == InventoryPermissions.PriceChange);
        Assert.Equal(("Stok", "Satış Fiyatı", "Değiştir"), (change.Module, change.Feature, change.Action));
        Assert.Equal([StartingRoles.BranchManager], change.DefaultRoles!);
    }

    /// <summary>The starting roles of the issue 11 keys (brief, "İzin anahtarları"): every key once, under module "Stok".</summary>
    public static TheoryData<string, string[]> OperationRoles => new()
    {
        { InventoryPermissions.StockEntryCreate, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.StockEntryAdjust, [StartingRoles.BranchManager] },
        { InventoryPermissions.StockExitSell, [StartingRoles.BranchManager, StartingRoles.Sales] },
        { InventoryPermissions.StockExitWaste, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.StockExitInternalUse, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.StockMoveMove, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.StockMoveCorrect, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.StockConditionChange, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.DamagedMark, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.DamagedRestore, [StartingRoles.BranchManager] },
        { InventoryPermissions.ReservationsView, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { InventoryPermissions.ReservationsCreate, [StartingRoles.BranchManager, StartingRoles.Sales] },
        { InventoryPermissions.ReservationsDeliver, [StartingRoles.BranchManager, StartingRoles.Sales] },
        { InventoryPermissions.ReservationsCancel, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { InventoryPermissions.ReservationsExtend, [StartingRoles.BranchManager] },
        { InventoryPermissions.ReasonsManage, [StartingRoles.BranchManager] },
    };

    /// <summary>The starting roles of the issue 15 keys: everyone reads Hareket Geçmişi; the branch manager exports the reports and reverses a movement.</summary>
    public static TheoryData<string, string[]> ReportRoles => new()
    {
        { InventoryPermissions.MovementsView, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { InventoryPermissions.MovementsExport, [StartingRoles.BranchManager] },
        { InventoryPermissions.MovementsReverse, [StartingRoles.BranchManager] },
        { InventoryPermissions.StockExport, [StartingRoles.BranchManager] },
    };

    /// <summary>The starting roles of the issue 12 keys: a warehouse worker counts, the branch manager approves and reads the report.</summary>
    public static TheoryData<string, string[]> CountRoles => new()
    {
        { InventoryPermissions.CountsView, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { InventoryPermissions.CountsPerform, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { InventoryPermissions.CountsApprove, [StartingRoles.BranchManager] },
        { InventoryPermissions.CountsDifferences, [StartingRoles.BranchManager] },
    };

    /// <summary>T2-03, S9: taking goods allocated to orders is the branch manager's alone.</summary>
    public static TheoryData<string, string[]> OrderRoles => new()
    {
        { InventoryPermissions.AllocationOverride, [StartingRoles.BranchManager] },
    };

    /// <summary>T2-04, K22: everyone sees and prints the delivery slips, the branch manager exports them.</summary>
    public static TheoryData<string, string[]> DeliveryNoteRoles => new()
    {
        { DeliveryNotePermissions.View, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { DeliveryNotePermissions.Export, [StartingRoles.BranchManager] },
    };

    /// <summary>T2-06, K16: everyone sees the transfers; the warehouse sends, and whoever works at the other end takes the goods over.</summary>
    public static TheoryData<string, string[]> TransferRoles => new()
    {
        { TransferPermissions.View, [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse] },
        { TransferPermissions.Create, [StartingRoles.BranchManager, StartingRoles.Warehouse] },
        { TransferPermissions.Receive, [StartingRoles.BranchManager, StartingRoles.Warehouse, StartingRoles.Sales] },
        { TransferPermissions.Resolve, [StartingRoles.BranchManager] },
        { TransferPermissions.Export, [StartingRoles.BranchManager] },
    };

    [Theory]
    [MemberData(nameof(OperationRoles))]
    [MemberData(nameof(CountRoles))]
    [MemberData(nameof(ReportRoles))]
    [MemberData(nameof(OrderRoles))]
    [MemberData(nameof(DeliveryNoteRoles))]
    [MemberData(nameof(TransferRoles))]
    public async Task Each_operation_permission_reaches_exactly_its_starting_roles_on_every_channel(string key, string[] roles)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var definition = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key);

        Assert.Equal("Stok", definition.Module);
        Assert.Equal(roles, definition.DefaultRoles!);
        foreach (var name in StartingRoles.NonAdministrators)
        {
            var role = await RoleAsync(admin, name);
            Assert.Equal(roles.Contains(name), role.Permissions.Any(g => g.Key == key && g.Channels == Channels.All));
        }

        Assert.Contains((await RoleAsync(admin, StartingRoles.Administrator)).Permissions, g => g.Key == key && g.Channels == Channels.All);
    }

    /// <summary>T2-12: a pair of its own, because the figures are those of every location whatever the user may see.</summary>
    [Fact]
    public async Task The_purchase_suggestion_permissions_reach_the_branch_manager_and_the_administrator_only()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var (key, action) in new[] { ("Inventory.PurchaseSuggestion.View", "Görüntüle"), ("Inventory.PurchaseSuggestion.Export", "Excel'e aktar") })
        {
            var definition = Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key);
            Assert.Equal(("Stok", "Alım Önerisi", action), (definition.Module, definition.Feature, definition.Action));
            foreach (var name in StartingRoles.NonAdministrators.Append(StartingRoles.Administrator))
            {
                var held = (await RoleAsync(admin, name)).Permissions.Any(g => g.Key == key && g.Channels == Channels.All);
                Assert.Equal(name is StartingRoles.BranchManager or StartingRoles.Administrator, held);
            }
        }

        Assert.Equal(
            ("Inventory.PurchaseSuggestion.View", "Inventory.PurchaseSuggestion.Export"),
            (InventoryPermissions.PurchaseSuggestionView, InventoryPermissions.PurchaseSuggestionExport));
    }

    [Fact]
    public async Task Going_past_the_allocation_reaches_only_its_role_in_a_database_that_was_there_before_it()
    {
        // The starting roles exist and someone made a role of their own; then the version with the new key starts.
        using var admin = await factory.SignedInAsAdministratorAsync();
        const string Own = "Tahsis Denemesi";
        using (var created = await admin.PostAsJsonAsync("/api/roles", new CreateRoleRequest(Own), Ct))
        {
            Assert.True(created.IsSuccessStatusCode);
        }

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
            Assert.Equal(1, await db.Permissions.Where(p => p.Key == InventoryPermissions.AllocationOverride).ExecuteDeleteAsync(Ct));
        }

        Assert.Empty(await HoldersAsync());
        await StartAsync();
        Assert.Equal([StartingRoles.Administrator, StartingRoles.BranchManager], await HoldersAsync());

        // Taken from the role by an administrator, it stays away at the next start.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
            var manager = (await RoleAsync(admin, StartingRoles.BranchManager)).Id;
            await db.RolePermissions.Where(g => g.RoleId == manager && g.PermissionKey == InventoryPermissions.AllocationOverride).ExecuteDeleteAsync(Ct);
        }

        await StartAsync();
        Assert.Equal([StartingRoles.Administrator], await HoldersAsync());

        // As the other tests of this class expect it.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>()
                .Permissions.Where(p => p.Key == InventoryPermissions.AllocationOverride).ExecuteDeleteAsync(Ct);
        }

        await StartAsync();

        async Task StartAsync()
        {
            await using var scope = factory.Services.CreateAsyncScope();
            await IdentitySetup.RunAsync(scope.ServiceProvider, Ct);
        }

        async Task<List<string>> HoldersAsync() =>
            [.. (await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct))!
                .Where(r => r.Permissions.Any(g => g.Key == InventoryPermissions.AllocationOverride)).Select(r => r.Name).Order(StringComparer.Ordinal)];
    }

    [Fact]
    public void The_operation_table_names_every_issue_11_key()
    {
        var keys = OperationRoles.Select(row => row.Data.Item1).ToList();

        Assert.Equal(16, keys.Distinct().Count());
        Assert.All(keys, key => Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key));
    }

    [Fact]
    public void The_count_table_names_every_issue_12_key_once()
    {
        var keys = CountRoles.Select(row => row.Data.Item1).ToList();

        Assert.Equal(4, keys.Distinct().Count());
        Assert.All(keys, key => Assert.Single(factory.Services.GetServices<PermissionDefinition>(), d => d.Key == key));
        Assert.All(keys, key => Assert.StartsWith("Inventory.Counts.", key, StringComparison.Ordinal));
    }

    private static async Task<RoleSummary> RoleAsync(HttpClient admin, string name)
    {
        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        return Assert.Single(roles!, role => role.Name == name);
    }
}
