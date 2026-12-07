using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The catalog's unit lock against the real ledger (issue 10): once a card has moved, even when every balance is back
/// to zero, its base unit, tracking and additional units stay; a new additional unit may still be added.
/// </summary>
public sealed class StockUsageLockTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_card_that_moved_keeps_its_units_and_tracking_but_may_gain_a_unit()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var pack = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Paket"));
        var other = await world.Admin.CreateUnitAsync();
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        await world.ReceiveAsync(product.Id, "A-01", 2);
        await world.PostedAsync(new PostingRequest(
            MovementKind.Sale, [StockWorld.Out(product.Id, 2, world.Bin("A-01").Id)]));
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, product.UnitId, Units: product.Units, RowVersion: product.RowVersion);

        using var baseUnit = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { UnitId = other.Id }, Ct);
        using var tracking = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { TrackingType = TrackingType.Lot }, Ct);
        using var removed = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request with { Units = [] }, Ct);
        using var added = await world.Admin.PutAsJsonAsync(
            $"/api/products/{product.Id}", request with { Units = [.. product.Units, new ProductUnit(pack.Id, 6)] }, Ct);

        await AssertLockedAsync(baseUnit, "unitId");
        await AssertLockedAsync(tracking, "trackingType");
        await AssertLockedAsync(removed, "units");
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
    }

    [Fact]
    public async Task A_card_that_never_moved_changes_freely()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await world.Admin.CreateUnitAsync();
        var product = await world.BearingAsync();
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, other.Id, TrackingType.Lot, RowVersion: product.RowVersion);

        using var response = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_unit_whose_cards_moved_keeps_its_fraction_mark_but_may_gain_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var metre = await world.Admin.PostAsync<UnitSummary>(
            "/api/units", new SaveUnitRequest(CatalogTestData.NewName("Metre"), "m", AllowsFraction: true));
        var idle = await world.Admin.PostAsync<UnitSummary>(
            "/api/units", new SaveUnitRequest(CatalogTestData.NewName("Kg"), "kg", AllowsFraction: true));
        var whole = await world.Admin.CreateUnitAsync();
        var belt = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, metre.Id));
        await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, idle.Id));
        var counted = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, whole.Id));
        await world.ReceiveAsync(belt.Id, "A-01", 2.5m);
        await world.ReceiveAsync(counted.Id, "A-01", 2);

        using var off = await world.Admin.PutAsJsonAsync($"/api/units/{metre.Id}", new SaveUnitRequest(metre.Name, metre.Symbol, AllowsFraction: false), Ct);
        using var renamed = await world.Admin.PutAsJsonAsync($"/api/units/{metre.Id}", new SaveUnitRequest(metre.Name + " x", metre.Symbol, AllowsFraction: true), Ct);
        using var idleOff = await world.Admin.PutAsJsonAsync($"/api/units/{idle.Id}", new SaveUnitRequest(idle.Name, idle.Symbol, AllowsFraction: false), Ct);
        using var on = await world.Admin.PutAsJsonAsync($"/api/units/{whole.Id}", new SaveUnitRequest(whole.Name, whole.Symbol, AllowsFraction: true), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, off.StatusCode);
        var body = await off.Content.ReadAsStringAsync(Ct);
        Assert.Contains("\"allowsFraction\"", body, StringComparison.Ordinal);
        Assert.Contains(Otomasyon.Modules.Catalog.DefinitionEndpoints.FractionLockedMessage, body, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, idleOff.StatusCode);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(2.5m, await world.QuantityAsync(belt.Id, "A-01"));
    }

    private static async Task AssertLockedAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains($"\"{field}\"", body, StringComparison.Ordinal);
        Assert.Contains(ProductWriter.StockLockedMessage, body, StringComparison.Ordinal);
    }
}
