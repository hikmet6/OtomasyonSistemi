using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Issue 10, hand-over note 1: once a card has stock or movements its base unit, the factors of its additional units and
/// its tracking type are fixed, so the balances keep their meaning. A new additional unit may still be added. Stock comes
/// from a stand-in here; StockUsageLockTests repeats the rule with real stock.
/// </summary>
public sealed class CatalogStockLockTests(StockUsageApiFactory factory) : IClassFixture<StockUsageApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_card_with_stock_keeps_its_base_unit()
    {
        var (admin, setup, product, request) = await StockedCardAsync();
        var other = await admin.CreateUnitAsync();

        using var response = await admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { UnitId = other.Id }, Ct);

        await AssertLockedAsync(response, "unitId");
    }

    [Fact]
    public async Task A_card_with_stock_keeps_its_tracking_type()
    {
        var (admin, _, product, request) = await StockedCardAsync();

        using var response = await admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { TrackingType = TrackingType.Lot }, Ct);

        await AssertLockedAsync(response, "trackingType");
    }

    [Fact]
    public async Task A_card_with_stock_keeps_the_factor_of_an_additional_unit()
    {
        var (admin, _, product, request) = await StockedCardAsync();

        using var response = await admin.PutAsJsonAsync(
            $"/api/products/{product.Id}", request with { Units = [request.Units![0] with { Factor = 24m }] }, Ct);

        await AssertLockedAsync(response, "units");
    }

    [Fact]
    public async Task A_card_with_stock_keeps_its_additional_units()
    {
        var (admin, _, product, request) = await StockedCardAsync();

        using var response = await admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { Units = [] }, Ct);

        await AssertLockedAsync(response, "units");
    }

    [Fact]
    public async Task A_card_with_stock_may_get_a_new_additional_unit_and_other_changes()
    {
        var (admin, _, product, request) = await StockedCardAsync();
        var pack = await admin.CreateUnitAsync();

        using var response = await admin.PutAsJsonAsync(
            $"/api/products/{product.Id}", request with { Name = "Yeni ad", Units = [.. request.Units!, new ProductUnit(pack.Id, 6m)] }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var saved = (await response.Content.ReadFromJsonAsync<ProductSummary>(Ct))!;
        Assert.Equal(2, saved.Units.Count);
    }

    [Fact]
    public async Task A_card_without_stock_changes_its_unit_and_tracking_freely()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var product = await admin.CreateProductAsync(setup.ProductRequest("SERBEST-1"));
        var other = await admin.CreateUnitAsync();

        using var response = await admin.PutAsJsonAsync(
            $"/api/products/{product.Id}", setup.ProductRequest("SERBEST-1") with { UnitId = other.Id, TrackingType = TrackingType.Lot }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(factory.Usage.Asked.IsEmpty);
    }

    [Fact]
    public async Task A_save_that_touches_no_unit_or_tracking_does_not_ask_about_stock()
    {
        var (admin, _, product, request) = await StockedCardAsync();
        factory.Usage.Asked.Clear();

        using var response = await admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { Note = "not" }, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.DoesNotContain(product.Id, factory.Usage.Asked.Keys);
    }

    private async Task<(HttpClient Admin, CatalogTestData.Setup Setup, ProductSummary Product, SaveProductRequest Request)> StockedCardAsync()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        var box = await admin.CreateUnitAsync();
        var request = setup.ProductRequest("STOKLU-" + Guid.NewGuid().ToString("N")[..6]) with { Units = [new ProductUnit(box.Id, 12m)] };
        var product = await admin.CreateProductAsync(request);
        factory.Usage.Stocked[product.Id] = true;
        return (admin, setup, product, request);
    }

    private static async Task AssertLockedAsync(HttpResponseMessage response, string field)
    {
        await BranchTests.AssertValidationAsync(response, field);
        Assert.Contains("stok hareketi var", await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }
}

/// <summary>The API with a stand-in for the stock answer the catalog asks before locking a card's units.</summary>
public sealed class StockUsageApiFactory : OtomasyonApiFactory
{
    internal FakeStockUsage Usage { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IStockUsage>(Usage));
    }
}

internal sealed class FakeStockUsage : IStockUsage
{
    public ConcurrentDictionary<Guid, bool> Stocked { get; } = new();

    public ConcurrentDictionary<Guid, bool> Asked { get; } = new();

    public Task<bool> HasStockOrMovementsAsync(Guid productId, CancellationToken cancellationToken = default)
    {
        Asked[productId] = true;
        return Task.FromResult(Stocked.ContainsKey(productId));
    }

    public Task<bool> AnyHasFractionalQuantityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        foreach (var id in productIds)
        {
            Asked[id] = true;
        }

        return Task.FromResult(productIds.Any(Stocked.ContainsKey));
    }
}
