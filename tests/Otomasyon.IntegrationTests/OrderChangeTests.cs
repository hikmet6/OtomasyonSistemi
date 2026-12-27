using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Changing an order (T2-03, K11, K14, K16): its quantities, what lies in Ayrılanlar going back in the same operation,
/// "Tahsis et" and the header; each with the version the form read and answered once per key.
/// </summary>
public sealed class OrderChangeTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static ChangeOrderQuantitiesRequest Quantity(OrderDetail order, Guid productId, decimal quantity, params ReturnLine[] returns) =>
        new(Key, order.Header.Version, [new OrderQuantity(productId, quantity)], returns);

    /// <summary>An order of 6 of which 4 lie in Ayrılanlar and 1 is delivered, turned from a reservation; 5 more are on the shelf.</summary>
    private static async Task<(OrderDetail Order, Guid ProductId)> HeldAsync(StockWorld world)
    {
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 5)))).Order;
        await world.Admin.ActedAsync(reservation.Header.Id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 1)]));
        var converted = await world.Admin.ActedAsync(reservation.Header.Id, "convert", new ConvertOrderRequest(Key, reservation.Header.Version));
        return (converted.Order, product.Id);
    }

    [Fact]
    public async Task Less_frees_what_waits_first_and_then_what_is_allocated_and_more_takes_what_is_free()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 8));
        var id = order.Header.Id;

        var form = Quantity(order, product.Id, 6);
        var six = await world.Admin.ActedAsync(id, "quantities", form);
        var again = await world.Admin.ActedAsync(id, "quantities", form);
        using var otherBody = await world.Admin.OrderActionAsync(id, "quantities", form with { Lines = [new OrderQuantity(product.Id, 7)] });
        var three = await world.Admin.ActedAsync(id, "quantities", Quantity(six.Order, product.Id, 3));
        var four = await world.Admin.ActedAsync(id, "quantities", Quantity(three.Order, product.Id, 4));

        Assert.Equal((6m, 0m, 0m, 5m, 1m, 0m), six.Order.State());
        Assert.Equal((true, (6m, 0m, 0m, 5m, 1m, 0m)), (again.Replayed, again.Order.State()));
        Assert.Equal(HttpStatusCode.Conflict, otherBody.StatusCode);
        Assert.Equal((3m, 0m, 0m, 3m, 0m, 2m), three.Order.State());
        Assert.Equal((4m, 0m, 0m, 4m, 0m, 1m), four.Order.State());
        Assert.Equal([1m], await world.AssertAllocationsAsync(product.Id));
        Assert.Equal(
            [
                (OrderEventKind.Allocated, 3m, 4m), (OrderEventKind.QuantityChanged, 3m, 4m), (OrderEventKind.AllocationReleased, 5m, 3m),
                (OrderEventKind.QuantityChanged, 6m, 3m), (OrderEventKind.QuantityChanged, 8m, 6m), (OrderEventKind.Allocated, 0m, 5m), (OrderEventKind.Created, null, null),
            ],
            four.Order.History.Select(h => (h.Kind, h.Previous, h.Quantity)));
    }

    [Fact]
    public async Task Below_what_is_held_needs_the_goods_back_in_the_same_operation_and_below_the_delivered_never()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var (order, product) = await HeldAsync(world);
        var id = order.Header.Id;
        Assert.Equal((5m, 1m, 4m, 0m, 0m, 5m), order.State());

        using var without = await world.Admin.OrderActionAsync(id, "quantities", Quantity(order, product, 3));
        using var tooFew = await world.Admin.OrderActionAsync(id, "quantities", Quantity(order, product, 3, new ReturnLine(product, 1)));
        using var tooMany = await world.Admin.OrderActionAsync(id, "quantities", Quantity(order, product, 3, new ReturnLine(product, 5)));
        using var delivered = await world.Admin.OrderActionAsync(id, "quantities", Quantity(order, product, 0, new ReturnLine(product, 4)));
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(without)).Field);
        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(tooFew)).Field);
        Assert.Equal("returns[0].quantity", (await StockOperationTestData.FieldErrorAsync(tooMany)).Field);
        Assert.StartsWith("1 teslim edildi", (await StockOperationTestData.FieldErrorAsync(delivered)).Message, StringComparison.Ordinal);
        Assert.Equal((5m, 1m, 4m, 0m, 0m, 5m), (await world.Admin.ReservationAsync(id)).State());

        var form = Quantity(order, product, 3, new ReturnLine(product, 3, world.Bin("A-02").Id));
        var lowered = await world.Admin.ActedAsync(id, "quantities", form);
        var again = await world.Admin.ActedAsync(id, "quantities", form);

        // Three came back, one of them still wanted, so it is allocated to the order on its shelf.
        Assert.Equal((3m, 1m, 1m, 1m, 0m, 7m), lowered.Order.State());
        Assert.Equal((true, (3m, 1m, 1m, 1m, 0m, 7m)), (again.Replayed, again.Order.State()));
        Assert.Equal(3m, await world.QuantityAsync(product, "A-02"));
        Assert.Equal([7m], await world.AssertAllocationsAsync(product));
        var movement = await world.MovementAsync(lowered.Operation!.MovementId);
        Assert.Equal((MovementKind.Unreserve, id), (movement.Kind, movement.DocumentId));
        Assert.All(await world.EventsAsync(id), e => Assert.True(e.MovementId is null || e.MovementId == movement.Id));
    }

    [Fact]
    public async Task Goods_taken_back_without_a_smaller_quantity_are_allocated_to_the_order()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (order, product) = await HeldAsync(world);

        var back = await world.Admin.ActedAsync(order.Header.Id, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3)]));

        Assert.Equal((5m, 1m, 1m, 3m, 0m, 5m), back.Order.State());
        Assert.Equal([5m], await world.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task A_quantity_down_to_the_delivered_closes_the_order_and_none_at_all_is_a_cancellation()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (order, product) = await HeldAsync(world);
        var pure = await world.OrderedAsync((product, 2));

        var closed = await world.Admin.ActedAsync(order.Header.Id, "quantities", Quantity(order, product, 1, new ReturnLine(product, 4)));
        using var late = await world.Admin.OrderActionAsync(order.Header.Id, "quantities", Quantity(closed.Order, product, 4));
        using var none = await world.Admin.OrderActionAsync(pure.Header.Id, "quantities", Quantity(pure, product, 0));
        using var same = await world.Admin.OrderActionAsync(pure.Header.Id, "quantities", Quantity(pure, product, 2));
        using var other = await world.Admin.OrderActionAsync(pure.Header.Id, "quantities", Quantity(pure, (await world.BearingAsync()).Id, 1));

        Assert.Equal((false, (1m, 1m, 0m, 0m, 0m, 7m)), (closed.Order.Header.IsOpen, closed.Order.State()));
        Assert.Equal(("reservation", CustomerOrderService.OrderClosedMessage), await StockOperationTestData.FieldErrorAsync(late));
        Assert.Equal(("lines", CustomerOrderService.CancelInsteadMessage), await StockOperationTestData.FieldErrorAsync(none));
        Assert.Equal(("lines", CustomerOrderService.NothingChangedMessage), await StockOperationTestData.FieldErrorAsync(same));
        Assert.Equal(("lines[0].productId", CustomerOrderService.NotInOrderMessage), await StockOperationTestData.FieldErrorAsync(other));
        Assert.Equal([7m], await world.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task A_product_raised_is_not_taken_back_to_a_shelf_in_the_same_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (order, product) = await HeldAsync(world);

        using var refused = await world.Admin.OrderActionAsync(order.Header.Id, "quantities", Quantity(order, product, 9, new ReturnLine(product, 2)));
        var after = await world.Admin.ReservationAsync(order.Header.Id);

        Assert.Equal(("returns", CustomerOrderService.RaisedAndReturnedMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal((order.State(), order.History.Count), (after.State(), after.History.Count));

        // Raised alone, it takes everything that is free of what it waits for.
        var raised = await world.Admin.ActedAsync(order.Header.Id, "quantities", Quantity(after, product, 9));
        Assert.Equal((9m, 1m, 4m, 4m, 0m, 1m), raised.Order.State());
    }

    [Fact]
    public async Task Goods_that_come_in_are_told_not_allocated_until_someone_asks()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 8));
        var id = order.Header.Id;
        using var early = await world.Admin.OrderActionAsync(id, "allocate", new AllocateOrderRequest(Key, order.Header.Version));

        await world.ReceiveAsync(product.Id, BinAreas.IncomingCode, 10);
        var arrived = await world.Admin.ReservationAsync(id);
        var form = new AllocateOrderRequest(Key, arrived.Header.Version);
        var allocated = await world.Admin.ActedAsync(id, "allocate", form);
        var again = await world.Admin.ActedAsync(id, "allocate", form);

        Assert.Equal(("order", CustomerOrderService.NothingFreeMessage), await StockOperationTestData.FieldErrorAsync(early));
        Assert.Equal((1, 1, (8m, 0m, 0m, 5m, 3m, 10m)), (arrived.Header.WaitingCount, arrived.Header.ArrivedCount, arrived.State()));
        Assert.Equal((0, 0, (8m, 0m, 0m, 8m, 0m, 7m)), (allocated.Order.Header.WaitingCount, allocated.Order.Header.ArrivedCount, allocated.Order.State()));
        Assert.True(again.Replayed);
        Assert.Equal([7m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task Only_the_products_named_are_allocated()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (a, b) = (await world.BearingAsync(), await world.BearingAsync());
        var order = await world.OrderedAsync((a.Id, 1), (b.Id, 1));
        await world.ReceiveAsync(a.Id, "A-01", 1);
        await world.ReceiveAsync(b.Id, "A-01", 1);

        var allocated = await world.Admin.ActedAsync(order.Header.Id, "allocate", new AllocateOrderRequest(Key, order.Header.Version, [b.Id]));

        Assert.Equal((0m, 1m), (allocated.Order.State(a.Id).Allocated, allocated.Order.State(b.Id).Allocated));
    }

    [Fact]
    public async Task The_header_is_corrected_with_the_version_read_and_an_old_date_may_stay()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 1));
        var id = order.Header.Id;
        Task<HttpResponseMessage> PutAsync(Guid to, UpdateOrderRequest request) => world.Admin.PutAsJsonAsync($"/api/orders/{to}", request, Ct);

        using var first = await PutAsync(id, new UpdateOrderRequest(Key, order.Header.Version, OrderPriority.Urgent, OrderTestData.Today.AddDays(2), "Kapıda"));
        var changed = (await StockOperationTestData.ReservationResultAsync(first)).Order;
        using var stale = await PutAsync(id, new UpdateOrderRequest(Key, order.Header.Version, OrderPriority.Normal, null, null));
        Assert.Equal((OrderPriority.Urgent, OrderTestData.Today.AddDays(2), "Kapıda"), (changed.Header.Priority, changed.Header.DeliveryDate, changed.Header.Note));
        Assert.Equal((OrderEventKind.HeaderChanged, $"Öncelik: Normal → Acil · Teslim tarihi: yok → {OrderTestData.Today.AddDays(2):dd.MM.yyyy} · Not değişti"),
            (changed.History[0].Kind, changed.History[0].Note));
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);

        // An order past its day is corrected without giving it a new one.
        await world.MoveDeliveryAsync(id, OrderTestData.Today.AddDays(-4));
        var overdue = await world.Admin.ReservationAsync(id);
        Assert.True(overdue.Header.IsOverdue);
        using var kept = await PutAsync(id, new UpdateOrderRequest(Key, overdue.Header.Version, OrderPriority.Normal, OrderTestData.Today.AddDays(-4), "Kapıda"));
        using var past = await PutAsync(id, new UpdateOrderRequest(Key, (await StockOperationTestData.ReservationResultAsync(kept)).Order.Header.Version,
            OrderPriority.Normal, OrderTestData.Today.AddDays(-1), "Kapıda"));
        Assert.Equal("deliveryDate", (await StockOperationTestData.FieldErrorAsync(past)).Field);

        // A reservation has a priority and a note, no delivery date.
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order;
        using var dated = await PutAsync(reservation.Header.Id, new UpdateOrderRequest(Key, reservation.Header.Version, OrderPriority.Urgent, OrderTestData.Today, null));
        using var urgent = await PutAsync(reservation.Header.Id, new UpdateOrderRequest(Key, reservation.Header.Version, OrderPriority.Urgent, null, null));
        using var quantities = await world.Admin.OrderActionAsync(reservation.Header.Id, "quantities",
            Quantity((await StockOperationTestData.ReservationResultAsync(urgent)).Order, product.Id, 2));
        Assert.Equal(("deliveryDate", CustomerOrderService.DeliveryOnReservationMessage), await StockOperationTestData.FieldErrorAsync(dated));
        Assert.Equal(("reservation", CustomerOrderService.OrdersOnlyMessage), await StockOperationTestData.FieldErrorAsync(quantities));
    }
}
