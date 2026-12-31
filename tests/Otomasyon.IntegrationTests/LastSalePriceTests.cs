using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>"Son satış" (issue 11): the last priced sale or delivery of a product to a customer, for one who may see prices.</summary>
public sealed class LastSalePriceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<LastSalePrice?> LastAsync(HttpClient client, Guid partyId, Guid productId) =>
        (await client.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={partyId}&productId={productId}", Ct))!.Price;

    private static Task<StockOperationResult> SellAsync(StockWorld world, Guid customer, OperationLine line) =>
        world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(), [line], world.Branch.Id, customer));

    [Fact]
    public async Task The_last_priced_sale_to_the_customer_is_the_answer_and_another_customers_price_is_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var other = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);

        Assert.Null(await LastAsync(world.Admin, customer.Id, product.Id));
        await SellAsync(world, customer.Id, new OperationLine(product.Id, 2, UnitPrice: 120));
        await SellAsync(world, customer.Id, new OperationLine(product.Id, 3, UnitPrice: 125, Currency: "USD", Rate: 35));
        await SellAsync(world, customer.Id, new OperationLine(product.Id, 1));
        await SellAsync(world, other.Id, new OperationLine(product.Id, 1, UnitPrice: 200));

        var last = await LastAsync(world.Admin, customer.Id, product.Id);

        Assert.NotNull(last);
        Assert.Equal((125m, "USD", (decimal?)35m, 3m, (Guid?)world.Piece.Id), (last.UnitPrice, last.Currency, last.Rate, last.Quantity, last.UnitId));
        Assert.Equal(DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime), last.Date);
        Assert.Equal(200m, (await LastAsync(world.Admin, other.Id, product.Id))!.UnitPrice);
    }

    [Fact]
    public async Task A_price_entered_per_box_comes_back_per_box()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 48);

        await SellAsync(world, customer.Id, new OperationLine(product.Id, 2, UnitId: box.Id, UnitPrice: 1400));

        var last = (await LastAsync(world.Admin, customer.Id, product.Id))!;
        Assert.Equal((1400m, (Guid?)box.Id, 2m), (last.UnitPrice, last.UnitId, last.Quantity));
    }

    [Fact]
    public async Task A_priced_delivery_of_a_reservation_counts_and_a_reversed_sale_does_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var document = new DocumentRef(DocumentKind.Reservation, Guid.NewGuid());
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: document))],
            PartyId: customer.Id, Document: document));
        await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document), Price: new LinePrice(130))],
            PartyId: customer.Id, Document: document));

        Assert.Equal(130m, (await LastAsync(world.Admin, customer.Id, product.Id))!.UnitPrice);

        var wrong = await SellAsync(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 999));
        Assert.Equal(999m, (await LastAsync(world.Admin, customer.Id, product.Id))!.UnitPrice);
        Assert.True((await world.ReverseAsync(wrong.MovementId, "Yanlış fiyat")).Succeeded);

        Assert.Equal(130m, (await LastAsync(world.Admin, customer.Id, product.Id))!.UnitPrice);
    }

    [Fact]
    public async Task Without_the_price_permission_the_answer_is_403()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        using var seller = await world.OperatorAsync([InventoryPermissions.StockExitSell, InventoryPermissions.StockView]);

        using var response = await seller.GetAsync($"/api/stock/last-sale-price?partyId={customer.Id}&productId={product.Id}", Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task A_box_sale_picked_from_two_batches_still_counts_in_boxes()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        await world.ReceiveAsync(product.Id, "AA01", 10, today.AddDays(-20));
        await world.ReceiveAsync(product.Id, "AA01", 14, today.AddDays(-10));

        await SellAsync(world, customer.Id, new OperationLine(product.Id, 2, UnitId: box.Id, UnitPrice: 1400));

        var last = (await LastAsync(world.Admin, customer.Id, product.Id))!;
        Assert.Equal((1400m, (Guid?)box.Id, 2m), (last.UnitPrice, last.UnitId, last.Quantity));
    }

    [Fact]
    public async Task Only_what_was_sold_at_the_shown_rate_counts_beside_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);
        OperationLine Line(decimal quantity, decimal? rate) => new(product.Id, quantity, UnitPrice: 125, Currency: "USD", Rate: rate);

        await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(
            StockOperationTestData.NewKey(), [Line(3, 35), Line(4, null), Line(2, 36)], world.Branch.Id, customer.Id));
        var rated = (await LastAsync(world.Admin, customer.Id, product.Id))!;
        await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(
            StockOperationTestData.NewKey(), [Line(3, 35), Line(1, null)], world.Branch.Id, customer.Id));
        var unrated = (await LastAsync(world.Admin, customer.Id, product.Id))!;

        Assert.Equal((125m, (decimal?)36m, 2m), (rated.UnitPrice, rated.Rate, rated.Quantity));
        Assert.Equal((125m, (decimal?)null, 1m), (unrated.UnitPrice, unrated.Rate, unrated.Quantity));
    }

    [Fact]
    public async Task A_sale_at_a_location_the_caller_may_not_see_is_not_the_answer()
    {
        var seen = await StockWorld.CreateAsync(factory, true, "AA01");
        var unseen = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await seen.BearingAsync();
        var customer = await seen.Admin.CreatePartyAsync(isSupplier: false);
        await seen.ReceiveAsync(product.Id, "AA01", 10);
        await unseen.ReceiveAsync(product.Id, "BB01", 10);
        await SellAsync(seen, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 100));
        await SellAsync(unseen, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 125));
        using var seller = await seen.OperatorAsync([InventoryPermissions.PriceView, InventoryPermissions.StockView]);

        Assert.Equal(125m, (await LastAsync(seen.Admin, customer.Id, product.Id))!.UnitPrice);
        Assert.Equal(100m, (await LastAsync(seller, customer.Id, product.Id))!.UnitPrice);
    }
}
