using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>Who may do what with an order (T2-03, K18): more needs Create, less needs Cancel, a price needs the price permission.</summary>
public sealed class OrderPermissionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Fact]
    public async Task Raising_needs_Create_and_lowering_needs_Cancel()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var creator = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate]);
        var canceller = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel]);
        var viewer = await world.OperatorAsync([InventoryPermissions.ReservationsView]);
        var order = await world.OrderedAsync((product.Id, 3));
        var id = order.Header.Id;
        ChangeOrderQuantitiesRequest To(decimal quantity, byte[] version) => new(Key, version, [new OrderQuantity(product.Id, quantity)]);

        using var creatorLess = await creator.OrderActionAsync(id, "quantities", To(2, order.Header.Version));
        using var cancellerMore = await canceller.OrderActionAsync(id, "quantities", To(4, order.Header.Version));
        using var viewerAny = await viewer.OrderActionAsync(id, "quantities", To(4, order.Header.Version));
        var more = await creator.ActedAsync(id, "quantities", To(4, order.Header.Version));
        var less = await canceller.ActedAsync(id, "quantities", To(1, more.Order.Header.Version));

        Assert.All([creatorLess, cancellerMore, viewerAny], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.Equal(CustomerOrderService.LowerForbiddenMessage, (await StockOperationTestData.ProblemAsync(creatorLess)).GetProperty("title").GetString());
        Assert.Equal(1m, less.Order.State().Quantity);
        foreach (var (client, action, request) in new (HttpClient, string, object)[]
        {
            (canceller, "convert", new ConvertOrderRequest(Key, less.Order.Header.Version)),
            (canceller, "allocate", new AllocateOrderRequest(Key, less.Order.Header.Version)),
            (canceller, "lines", new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 1)])),
            (creator, "cancel", new CancelOrderRequest(Key, less.Order.Header.Version)),
        })
        {
            using var refused = await client.OrderActionAsync(id, action, request);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var header = await canceller.PutAsJsonAsync($"/api/orders/{id}", new UpdateOrderRequest(Key, less.Order.Header.Version, OrderPriority.Urgent, null, null), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, header.StatusCode);
    }

    [Theory]
    [InlineData("lines")]
    [InlineData("quantities")]
    [InlineData("allocate")]
    [InlineData("convert")]
    [InlineData("deliver")]
    [InlineData("return")]
    [InlineData("cancel")]
    [InlineData("extend")]
    [InlineData("header")]
    public async Task Every_change_is_refused_for_an_order_of_another_location_or_one_only_seen(string action)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order;
        var id = order.Header.Id;
        if (action is not ("convert" or "extend"))
        {
            // An order with goods in Ayrılanlar, some it waits for, and one that came in for it.
            order = (await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, order.Header.Version))).Order;
            await world.Admin.ActedAsync(id, "lines", new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 10)]) { Version = order.Header.Version });
            await world.ReceiveAsync(product.Id, "A-01", 1);
            order = await world.Admin.ReservationAsync(id);
        }

        var version = order.Header.Version;
        object body = action switch
        {
            "lines" => new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 1)]) { Version = version },
            "quantities" => new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product.Id, 11)]),
            "allocate" => new AllocateOrderRequest(Key, version),
            "convert" => new ConvertOrderRequest(Key, version),
            "deliver" => new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 1)]),
            "return" => new ReturnOrderRequest(Key, [new ReturnLine(product.Id, 1)]),
            "cancel" => new CancelOrderRequest(Key, version),
            "extend" => new ExtendOrderRequest(OrderTestData.Today.AddDays(20)),
            _ => new UpdateOrderRequest(Key, version, OrderPriority.Urgent, null, null),
        };
        Task<HttpResponseMessage> SendAsync(HttpClient client) =>
            action == "header" ? client.PutAsJsonAsync($"/api/orders/{id}", body, Ct) : client.OrderActionAsync(id, action, body);
        string[] all =
        [
            InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsCancel,
            InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsExtend, InventoryPermissions.PriceView,
        ];

        using var elsewhere = await SendAsync(await other.OperatorAsync(all));
        using var onlySeen = await SendAsync(await world.OperatorAsync(all, BranchAccessLevel.View));

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (elsewhere.StatusCode, onlySeen.StatusCode));
        var after = await world.Admin.ReservationAsync(id);
        Assert.Equal(version, after.Header.Version);
        Assert.Equal(order.State(), after.State());

        // The same form is a good one for someone who works there.
        using var here = await SendAsync(await world.OperatorAsync(all));
        Assert.True(here.StatusCode == HttpStatusCode.OK, await here.Content.ReadAsStringAsync(Ct));
    }

    [Fact]
    public async Task A_price_is_written_and_shown_only_with_the_price_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        string[] basic = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate];
        var plain = await world.OperatorAsync(basic);
        var priced = await world.OperatorAsync([.. basic, InventoryPermissions.PriceView]);
        var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 1, UnitPrice: 99, Currency: "EUR", Rate: 48));

        var dropped = (await plain.ReservedAsync(form)).Order;
        var kept = (await priced.ReservedAsync(form with { IdempotencyKey = Key })).Order;
        using var wrong = await priced.ReserveAsync(form with { IdempotencyKey = Key, Lines = [form.Lines[0] with { Currency = "GBP" }] });

        Assert.Null((await priced.ReservationAsync(dropped.Header.Id)).Lines[0].UnitPrice);
        Assert.Equal((99m, "EUR", 48m), (kept.Lines[0].UnitPrice, kept.Lines[0].Currency, kept.Lines[0].Rate));
        Assert.Null((await plain.ReservationAsync(kept.Header.Id)).Lines[0].UnitPrice);
        Assert.Equal("lines[0].currency", (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
    }
}
