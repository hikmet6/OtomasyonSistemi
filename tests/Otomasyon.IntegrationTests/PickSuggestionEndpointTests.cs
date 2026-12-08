using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The suggested shelves of Stok Çıkış (<c>GET /api/stock/suggest</c>, issue 11): read only, the chosen location first.</summary>
public sealed class PickSuggestionEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(Guid productId, decimal quantity, Guid? branchId) =>
        $"/api/stock/suggest?productId={productId}&quantity={quantity.ToString(System.Globalization.CultureInfo.InvariantCulture)}"
        + (branchId is { } id ? $"&branchId={id}" : string.Empty);

    [Fact]
    public async Task The_suggestion_follows_the_pick_order_at_the_chosen_location_first_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await world.ReceiveAsync(product.Id, "AA01", 2, today.AddDays(-10), world.Boxed);
        await world.ReceiveAsync(product.Id, "AA02", 1, today.AddDays(-1), world.Open);
        await other.ReceiveAsync(product.Id, "BB01", 5, today.AddDays(-30), world.Open);
        var before = await world.MovementCountAsync();

        var suggestion = (await world.Admin.GetFromJsonAsync<List<PickSuggestionInfo>>(Url(product.Id, 4.5m, world.Branch.Id), Ct))!;

        Assert.Equal(
            [("AA02", 1m, 1m), ("AA01", 2m, 2m), ("BB01", 1.5m, 5m)],
            suggestion.Select(s => (s.BinCode, s.Take, s.Available)));
        Assert.Equal([world.Branch.Id, world.Branch.Id, other.Branch.Id], suggestion.Select(s => s.BranchId));
        Assert.Equal(world.Open, suggestion[0].ConditionId);
        Assert.Equal(before, await world.MovementCountAsync());
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task Only_the_locations_the_caller_may_see_are_suggested()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var hidden = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 1);
        await hidden.ReceiveAsync(product.Id, "BB01", 5);
        using var clerk = await world.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);

        var suggestion = (await clerk.GetFromJsonAsync<List<PickSuggestionInfo>>(Url(product.Id, 3, world.Branch.Id), Ct))!;
        using var elsewhere = await clerk.GetAsync(Url(product.Id, 3, hidden.Branch.Id), Ct);

        Assert.Equal("AA01", Assert.Single(suggestion).BinCode);
        Assert.Equal(HttpStatusCode.Forbidden, elsewhere.StatusCode);
    }

    [Fact]
    public async Task The_suggestion_needs_the_stock_view_and_a_quantity_above_zero()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        using var stranger = await world.OperatorAsync([InventoryPermissions.StockExitSell]);

        using var refused = await stranger.GetAsync(Url(product.Id, 1, world.Branch.Id), Ct);
        using var zero = await world.Admin.GetAsync(Url(product.Id, 0, world.Branch.Id), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("quantity", (await StockOperationTestData.FieldErrorAsync(zero)).Field);
    }
}
