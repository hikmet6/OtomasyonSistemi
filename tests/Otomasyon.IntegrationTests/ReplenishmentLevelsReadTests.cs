using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The catalog tells other modules the min and max of its cards at the locations they name (T2-07, K2).</summary>
public sealed class ReplenishmentLevelsReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<IReadOnlyList<ProductLevel>> LevelsAsync(string? text, params Guid[] branchIds)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<IProductCatalog>().ListLocationLevelsAsync(branchIds, text, Ct);
    }

    [Fact]
    public async Task Only_the_levels_of_the_named_locations_are_read()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var (shop, depot) = (await admin.CreateBranchAsync(), await admin.CreateBranchAsync());
        var both = await admin.CreateProductAsync(setup.ProductRequest("6204 ZZ") with { LocationLevels = [new(shop.Id, 10, 30), new(depot.Id, null, 500)] });
        var passive = await admin.CreateProductAsync(setup.ProductRequest("6205 ZZ") with { LocationLevels = [new(shop.Id, 2.5m, null)], IsActive = false });
        await admin.CreateProductAsync(setup.ProductRequest("6206 ZZ"));

        // Whether a card is passive is the reader's to ask, as with every other read of the catalog.
        Assert.Equal(
            new HashSet<ProductLevel> { new(both.Id, shop.Id, 10, 30), new(passive.Id, shop.Id, 2.5m, null) }, (await LevelsAsync(null, shop.Id)).ToHashSet());
        Assert.Equal(3, (await LevelsAsync(" ", shop.Id, depot.Id)).Count);
        Assert.Empty(await LevelsAsync(null));
    }

    /// <summary>A code is found as Stok Durumu finds it: in the internal code, or in the full code however it was written.</summary>
    [Fact]
    public async Task A_code_narrows_the_levels()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var shop = await admin.CreateBranchAsync();
        var card = await admin.CreateProductAsync(setup.ProductRequest("NJ 2314-ECP/C3") with { LocationLevels = [new(shop.Id, 1, null)] });
        var other = await admin.CreateProductAsync(setup.ProductRequest("6310 ZZ") with { LocationLevels = [new(shop.Id, 1, null)] });

        foreach (var text in new[] { "nj2314", " nj 2314 ecp ", "2314ecp", card.InternalCode.ToLowerInvariant() })
        {
            Assert.Equal([card.Id], (await LevelsAsync(text, shop.Id)).Select(l => l.ProductId));
        }

        Assert.Equal([other.Id], (await LevelsAsync("310z", shop.Id)).Select(l => l.ProductId));
        Assert.Empty(await LevelsAsync("--", shop.Id)); // no code at all is no internal code either
    }
}
