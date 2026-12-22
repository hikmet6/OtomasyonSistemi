using System.Net;
using System.Net.Http.Json;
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
