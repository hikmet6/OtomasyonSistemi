using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Turning a reservation into an order (T2-03, K13): one way, the code, the goods in Ayrılanlar and the history stay; an
/// old AYR- reservation too. The converted order is delivered and taken back like the reservation was.
/// </summary>
public sealed class OrderConvertTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_code_the_goods_and_the_history_stay_and_the_order_wants_what_there_was(bool old)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var gone = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        await world.ReceiveAsync(gone.Id, "A-01", 1);
        var form = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 6), new OperationLine(gone.Id, 1)) with { Note = "Tezgâhta" };
        var code = "AYR-" + Random.Shared.Next(100_000, 999_999);
        var id = old ? await world.OldReservationAsync(form, code) : (await world.Admin.ReservedAsync(form)).Order.Header.Id;
        await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 2)]));
        await world.Admin.ActedAsync(id, "return", new ReturnOrderRequest(Key, [new ReturnLine(gone.Id, 1)]));
        var before = await world.Admin.ReservationAsync(id);
        var movements = (await world.LinesAsync(product.Id)).Count;
        var available = await world.AssertAllocationsAsync(product.Id);

        var convert = new ConvertOrderRequest(Key, before.Header.Version, OrderTestData.Today.AddDays(5));
        var converted = await world.Admin.ActedAsync(id, "convert", convert);
        var again = await world.Admin.ActedAsync(id, "convert", convert);

        var header = converted.Order.Header;
        Assert.Null(converted.Operation);
        Assert.Equal((before.Header.Code, before.Header.DocumentKind, CustomerOrderType.Order, "Tezgâhta"), (header.Code, header.DocumentKind, header.Type, header.Note));
        Assert.Equal(old ? DocumentKind.Reservation : DocumentKind.CustomerOrder, header.DocumentKind);
        Assert.Equal((null, OrderTestData.Today.AddDays(5), true), (header.ExpiresAt, header.DeliveryDate, header.IsOpen));
        Assert.NotNull(header.ConvertedAt);
        Assert.Equal((6m, 2m, 4m, 0m, 0m, 4m), converted.Order.State(product.Id));
        Assert.Equal(0m, converted.Order.State(gone.Id).Quantity);
        Assert.Equal(available, await world.AssertAllocationsAsync(product.Id));
        Assert.Equal(movements, (await world.LinesAsync(product.Id)).Count);
        Assert.Equal(before.Header.ExpiresAt!.Value.ToString("'Son gün: 'dd.MM.yyyy"), converted.Order.History[0].Note);
        Assert.True(again.Replayed);

        // One way, once.
        using var twice = await world.Admin.OrderActionAsync(id, "convert", convert with { IdempotencyKey = Key, Version = header.Version });
        using var extend = await world.Admin.PostAsJsonAsync($"/api/orders/{id}/extend", new ExtendOrderRequest(OrderTestData.Today.AddDays(20)), Ct);
        Assert.Equal(("reservation", CustomerOrderService.AlreadyOrderMessage), await StockOperationTestData.FieldErrorAsync(twice));
        Assert.Equal(("expiresAt", ReservationRules.NoExpiryMessage), await StockOperationTestData.FieldErrorAsync(extend));

        // Part goes to the customer, part back to the shelf where it stays set aside for the order (K14).
        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 1)]));
        Assert.Equal((6m, 3m, 3m, 0m, 0m, 4m), delivered.Order.State(product.Id));
        var back = await world.Admin.ActedAsync(id, "return", new ReturnOrderRequest(Key, [new ReturnLine(product.Id, 2)]));
        Assert.Equal((6m, 3m, 1m, 2m, 0m, 4m), back.Order.State(product.Id));
        Assert.Equal([4m], await world.AssertAllocationsAsync(product.Id));

        // Neither the list nor the summary closes it, though little lies in Ayrılanlar (K15).
        await world.Admin.ActedAsync(id, "return", new ReturnOrderRequest(Key));
        await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?state=all&branchId={world.Branch.Id}", Ct);
        await world.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={world.Branch.Id}", Ct);
        var after = await world.Admin.ReservationAsync(id);
        Assert.Equal((true, (6m, 3m, 0m, 3m, 0m, 4m)), (after.Header.IsOpen, after.State(product.Id)));
    }

    [Fact]
    public async Task A_converted_order_delivered_in_full_closes_and_an_undone_delivery_opens_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 3);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)))).Order;
        var id = reservation.Header.Id;
        await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, reservation.Header.Version));

        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key));
        await world.ReverseAsync(delivered.Operation!.MovementId, "Yanlış girildi");
        var reopened = await world.Admin.ReservationAsync(id);

        Assert.Equal((false, (3m, 3m, 0m, 0m, 0m, 0m)), (delivered.Order.Header.IsOpen, delivered.Order.State()));
        Assert.Equal((true, (3m, 0m, 3m, 0m, 0m, 0m)), (reopened.Header.IsOpen, reopened.State()));
    }

    [Fact]
    public async Task A_closed_reservation_and_a_form_read_before_a_change_are_not_converted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var closed = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order;
        await world.Admin.ActedAsync(closed.Header.Id, "deliver", new DeliverOrderRequest(Key));
        var open = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order;
        using (var extend = await world.Admin.PostAsJsonAsync($"/api/orders/{open.Header.Id}/extend", new ExtendOrderRequest(open.Header.ExpiresAt!.Value.AddDays(1)), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, extend.StatusCode);
        }

        using var done = await world.Admin.OrderActionAsync(closed.Header.Id, "convert", new ConvertOrderRequest(Key, closed.Header.Version));
        using var stale = await world.Admin.OrderActionAsync(open.Header.Id, "convert", new ConvertOrderRequest(Key, open.Header.Version));
        using var blind = await world.Admin.OrderActionAsync(open.Header.Id, "convert", new ConvertOrderRequest(Key, null));

        Assert.Equal(("reservation", ReservationRules.ClosedMessage), await StockOperationTestData.FieldErrorAsync(done));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(CustomerOrderService.ChangedMessage, (await StockOperationTestData.ProblemAsync(stale)).GetProperty("title").GetString());
        Assert.Equal(("version", CustomerOrderService.VersionRequiredMessage), await StockOperationTestData.FieldErrorAsync(blind));
    }
}
