using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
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
    public async Task A_unit_keeps_its_fraction_mark_only_while_its_cards_hold_or_moved_a_fraction()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        async Task<(UnitSummary Unit, ProductSummary Card)> FractionalAsync(string name)
        {
            var unit = await world.Admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName(name), name[..2], AllowsFraction: true));
            var card = await world.Admin.CreateProductAsync(new SaveProductRequest(
                world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, unit.Id));
            return (unit, card);
        }

        Task<HttpResponseMessage> TurnOffAsync(UnitSummary unit) =>
            world.Admin.PutAsJsonAsync($"/api/units/{unit.Id}", new SaveUnitRequest(unit.Name, unit.Symbol, AllowsFraction: false), Ct);

        var (metre, belt) = await FractionalAsync("Metre");
        var (kg, sold) = await FractionalAsync("Kg");
        var (pair, pairs) = await FractionalAsync("Çift");
        var (idle, _) = await FractionalAsync("Litre");
        var whole = await world.Admin.CreateUnitAsync();
        await world.ReceiveAsync(belt.Id, "A-01", 2.5m);
        await world.ReceiveAsync(sold.Id, "A-01", 2.5m);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(sold.Id, 2.5m, world.Bin("A-01").Id)]));
        await world.ReceiveAsync(pairs.Id, "A-01", 2);

        using var balanceOff = await TurnOffAsync(metre);
        using var ledgerOff = await TurnOffAsync(kg);
        using var pairOff = await TurnOffAsync(pair);
        using var idleOff = await TurnOffAsync(idle);
        using var renamed = await world.Admin.PutAsJsonAsync($"/api/units/{metre.Id}", new SaveUnitRequest(metre.Name + " x", metre.Symbol, AllowsFraction: true), Ct);
        using var on = await world.Admin.PutAsJsonAsync($"/api/units/{whole.Id}", new SaveUnitRequest(whole.Name, whole.Symbol, AllowsFraction: true), Ct);

        foreach (var refused in new[] { balanceOff, ledgerOff })
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var body = await refused.Content.ReadAsStringAsync(Ct);
            Assert.Contains("\"allowsFraction\"", body, StringComparison.Ordinal);
            Assert.Contains(Otomasyon.Modules.Catalog.DefinitionEndpoints.FractionLockedMessage, body, StringComparison.Ordinal);
        }

        // A wrong tick on a whole unit (Çift) can be taken back while its cards hold whole quantities only.
        Assert.Equal(HttpStatusCode.OK, pairOff.StatusCode);
        Assert.Equal(HttpStatusCode.OK, idleOff.StatusCode);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.Equal(2.5m, await world.QuantityAsync(belt.Id, "A-01"));
    }

    [Fact]
    public async Task An_open_order_locks_the_card_and_the_unit_without_any_goods()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var metre = await world.Admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName("Metre"), "mt", AllowsFraction: true));
        var other = await world.Admin.CreateUnitAsync();
        var belt = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, metre.Id));
        var orderId = await world.WriteOrderAsync(belt.Id, 1.5m, 0);
        Task<HttpResponseMessage> UnitAsync() => world.Admin.PutAsJsonAsync($"/api/products/{belt.Id}",
            new SaveProductRequest(belt.CategoryId, null, belt.BrandId, belt.Designation, belt.Name, other.Id, RowVersion: belt.RowVersion), Ct);
        Task<HttpResponseMessage> FractionAsync() =>
            world.Admin.PutAsJsonAsync($"/api/units/{metre.Id}", new SaveUnitRequest(metre.Name, metre.Symbol, AllowsFraction: false), Ct);

        using var locked = await UnitAsync();
        using var fraction = await FractionAsync();
        await world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == orderId)
            .ExecuteUpdateAsync(o => o.SetProperty(x => x.ClosedAt, DateTimeOffset.UtcNow), Ct));
        using var fractionAfter = await FractionAsync();
        using var after = await UnitAsync();

        await AssertLockedAsync(locked, "unitId");
        Assert.Equal(HttpStatusCode.BadRequest, fraction.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fractionAfter.StatusCode);
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);
    }

    private static async Task AssertLockedAsync(HttpResponseMessage response, string field)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.Contains($"\"{field}\"", body, StringComparison.Ordinal);
        Assert.Contains(ProductWriter.StockLockedMessage, body, StringComparison.Ordinal);
    }
}
