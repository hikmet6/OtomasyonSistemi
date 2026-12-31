using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Cancelling an order (T2-03, K14, K15): its allocation is freed and its goods in Ayrılanlar stay there to be put back
/// (T2-09, K2); undoing that return leaves it cancelled.
/// </summary>
public sealed class OrderCancelTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Fact]
    public async Task An_order_without_goods_in_Ayrilanlar_is_cancelled_without_a_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 8));
        var id = order.Header.Id;
        var form = new CancelOrderRequest(Key, order.Header.Version, " Müşteri vazgeçti ");

        var cancelled = await world.Admin.ActedAsync(id, "cancel", form);
        var again = await world.Admin.ActedAsync(id, "cancel", form);
        using var twice = await world.Admin.OrderActionAsync(id, "cancel", form with { IdempotencyKey = Key, Version = cancelled.Order.Header.Version });

        var header = cancelled.Order.Header;
        Assert.Null(cancelled.Operation);
        Assert.Equal((false, "Müşteri vazgeçti", 0), (header.IsOpen, header.CancelReason, header.WaitingCount));
        Assert.NotNull(header.CancelledAt);
        Assert.Equal((8m, 0m, 0m, 0m, 0m, 5m), cancelled.Order.State());
        Assert.Equal([5m], await world.AssertAllocationsAsync(product.Id));
        Assert.True(again.Replayed);
        Assert.Equal(("reservation", OrderRules.OrderClosedMessage), await StockOperationTestData.FieldErrorAsync(twice));
        Assert.Equal([OrderEventKind.AllocationReleased, OrderEventKind.Cancelled], cancelled.Order.History.Take(2).Select(h => h.Kind));
    }

    [Fact]
    public async Task Goods_in_Ayrilanlar_go_back_after_it_and_undoing_that_leaves_the_order_cancelled()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var (a, b) = (await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(a.Id, "A-01", 10);
        await world.ReceiveAsync(b.Id, "A-01", 2);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(a.Id, 4), new OperationLine(b.Id, 2)))).Order;
        var id = reservation.Header.Id;
        await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(a.Id, 1)]));
        var converted = await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, reservation.Header.Version));
        var raised = await world.Admin.ActedAsync(id, "quantities", new ChangeOrderQuantitiesRequest(Key, converted.Order.Header.Version, [new OrderQuantity(a.Id, 6)]));
        Assert.Equal((6m, 1m, 3m, 2m, 0m, 4m), raised.Order.State(a.Id));

        var cancelled = await world.CancelledAsync(id, "Vazgeçti");
        Assert.True(cancelled.Header.IsOpen);
        Assert.Equal(((6m, 1m, 3m, 0m, 0m, 6m), (2m, 0m, 2m, 0m, 0m, 0m)), (cancelled.State(a.Id), cancelled.State(b.Id)));

        var back = await world.Admin.ActedAsync(id, "return", new ReturnOrderRequest(Key, [new ReturnLine(a.Id, 3), new ReturnLine(b.Id, 2, world.Bin("A-02").Id)]));
        Assert.False(back.Order.Header.IsOpen);
        Assert.Equal((6m, 1m, 0m, 0m, 0m, 9m), back.Order.State(a.Id));
        Assert.Equal(2m, await world.QuantityAsync(b.Id, "A-02"));
        Assert.Equal([9m, 2m], await world.AssertAllocationsAsync(a.Id, b.Id));
        var movement = await world.MovementAsync(back.Operation!.MovementId);
        Assert.Equal((MovementKind.Unreserve, id), (movement.Kind, movement.DocumentId));

        // Geri al on that movement, from the movement history.
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        using var undo = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movement.Id}/reverse", new ReverseMovementRequest(wrong.Id, null), Ct);
        Assert.Equal(HttpStatusCode.OK, undo.StatusCode);
        var after = await world.Admin.ReservationAsync(id);
        Assert.Equal((true, true, "Vazgeçti"), (after.Header.IsOpen, after.Header.CancelledAt is not null, after.Header.CancelReason));
        Assert.Equal((6m, 1m, 3m, 0m, 0m, 6m), after.State(a.Id));
        Assert.Equal(((3m, 3m, 0m), (2m, 2m, 0m)), (after.Unwanted(a.Id), after.Unwanted(b.Id)));
        Assert.DoesNotContain(after.History, h => h.Kind == OrderEventKind.Reopened);
        Assert.Equal([6m, 0m], await world.AssertAllocationsAsync(a.Id, b.Id));
    }

    [Fact]
    public async Task A_cancelled_order_stays_and_a_reservation_is_taken_back_instead()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order;
        var order = await world.OrderedAsync((product.Id, 1));

        using var refused = await world.Admin.OrderActionAsync(reservation.Header.Id, "cancel", new CancelOrderRequest(Key, reservation.Header.Version));
        await world.Admin.ActedAsync(order.Header.Id, "cancel", new CancelOrderRequest(Key, order.Header.Version));
        var closed = await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?state=closed&branchId={world.Branch.Id}", Ct);

        Assert.Equal(("reservation", OrderRules.OrdersOnlyMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal([order.Header.Id], closed!.Items.Select(o => o.Id));
    }
}
