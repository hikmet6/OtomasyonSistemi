using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Authorization;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A request reads a user's grants once per channel, however many permissions it checks (review 08 platform M2), and
/// reads them again after it saves a change of its own.
/// </summary>
public sealed class PermissionEvaluatorTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_grants_are_read_once_per_request_and_again_after_a_save_of_the_request()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var (user, client) = await factory.SignedInWithAsync(admin, "yetki.bellek", InventoryPermissions.StockView);
        client.Dispose();
        using var scope = factory.Services.CreateScope();
        var evaluator = scope.ServiceProvider.GetRequiredService<PermissionEvaluator>();

        Assert.True(await evaluator.HasAsync(user.Id, InventoryPermissions.StockView, Channels.Computer, Ct));
        Assert.False(await evaluator.HasAsync(user.Id, CatalogPermissions.ProductsView, Channels.Computer, Ct));
        using (var other = factory.Services.CreateScope())
        {
            await GrantAsync(other.ServiceProvider, user.Id, CatalogPermissions.ProductsView);
        }

        Assert.False(await evaluator.HasAsync(user.Id, CatalogPermissions.ProductsView, Channels.Computer, Ct));
        Assert.True(await evaluator.HasAsync(user.Id, CatalogPermissions.ProductsView, Channels.Phone, Ct));

        await GrantAsync(scope.ServiceProvider, user.Id, InventoryPermissions.PriceView);
        Assert.True(await evaluator.HasAsync(user.Id, CatalogPermissions.ProductsView, Channels.Computer, Ct));
    }

    private static async Task GrantAsync(IServiceProvider services, Guid userId, string key)
    {
        var db = services.GetRequiredService<IdentityModuleDbContext>();
        db.UserPermissions.Add(new UserPermission { UserId = userId, PermissionKey = key, Effect = UserPermissionEffect.Grant, Channels = Channels.All });
        await db.SaveChangesAsync(Ct);
    }
}
