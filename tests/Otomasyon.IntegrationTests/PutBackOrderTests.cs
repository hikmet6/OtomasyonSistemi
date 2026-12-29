using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-09, K1 to K4: cancelling an order or lowering it leaves its picked goods where they lie, to be put back on a shelf; they
/// are never delivered, and the order goes on until they are back.
/// </summary>
public sealed class PutBackOrderTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01");

    private static Task<OrderOperationResult> ReturnAsync(StockWorld world, Guid order, Guid product, decimal quantity) =>
        world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, quantity, world.Bin("A-01").Id)]));

    private static async Task<(HttpStatusCode Status, string? Title, decimal? Available)> RefusalAsync(HttpResponseMessage response)
    {
        var problem = await StockOperationTestData.ProblemAsync(response);
        return (response.StatusCode, problem.GetProperty("title").GetString(),
            problem.TryGetProperty("available", out var available) && available.ValueKind == System.Text.Json.JsonValueKind.Number ? available.GetDecimal() : null);
    }

    [Fact]
    public async Task A_cancellation_moves_nothing_and_the_order_goes_on_until_its_goods_are_back()
    {
        var world = await WorldAsync();
        var (product, order, list) = await world.PickedOrderAsync(5, 8);
        Assert.Equal(1, (await world.OrderSummaryAsync()).AwaitingDelivery);
        var movements = (await world.LinesAsync(product)).Count;

        var cancelled = await world.CancelledAsync(order, "Vazgeçti");

        Assert.Equal(movements, (await world.LinesAsync(product)).Count);
        Assert.Equal((5m, 3m), (await world.InAreaAsync(order, BinKind.Outgoing), await world.QuantityAsync(product, "A-01")));
        Assert.True(cancelled.Header is { IsOpen: true, CancelledAt: not null, CancelReason: "Vazgeçti", OnlyPutBack: true });
        Assert.Equal((5m, 0m, 5m, 0m, 0m, 3m), cancelled.State(product));
        Assert.Equal((5m, 5m, 0m), cancelled.Unwanted(product));
        Assert.Equal(0, (await world.OrderSummaryAsync()).AwaitingDelivery);
        var waiting = Assert.Single((await world.OutgoingAsync()).Items);
        Assert.Equal((true, 5m, 0m, 5m), (waiting.IsCancelled, waiting.PutBack, waiting.Deliverable, waiting.Lines[0].PutBack));

        await ReturnAsync(world, order, product, 2);
        Assert.True((await world.Admin.ReservationAsync(order)).Header.IsOpen);
        var done = (await ReturnAsync(world, order, product, 3)).Order;

        Assert.True(done.Header is { IsOpen: false, CancelledAt: not null, OnlyPutBack: false }); // closed: nothing to put back either
        Assert.Equal((5m, 0m, 0m, 0m, 0m, 8m), done.State(product));
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task The_pick_list_closes_with_the_cancellation_though_goods_are_still_there()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2));

        await world.CancelledAsync(order);

        var (closed, cancelledAt) = await world.InventoryAsync(async db => (
            await db.PickLists.AsNoTracking().SingleAsync(l => l.Id == list.Header.Id, Ct),
            await db.CustomerOrders.Where(o => o.Id == order).Select(o => o.CancelledAt).SingleAsync(Ct)));
        Assert.Equal((PickCloseKind.SourceDone, cancelledAt), (closed.CloseKind, closed.ClosedAt));
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Of_a_lowered_order_only_what_it_still_wants_is_delivered_and_it_closes_with_the_rest_back()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var movements = (await world.LinesAsync(product)).Count;

        var lowered = await world.QuantitySetAsync(order, product, 2);

        Assert.Equal(movements, (await world.LinesAsync(product)).Count);
        Assert.Equal((5m, 3m, 2m), lowered.Unwanted(product));
        Assert.Equal(1, (await world.OrderSummaryAsync()).AwaitingDelivery);
        using var tooMuch = await world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 3)]));
        Assert.Equal((HttpStatusCode.Conflict, OrderRules.OverOrderMessage, 2m), await RefusalAsync(tooMuch));

        // "All that is left" is all that is wanted.
        var delivered = await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key));
        Assert.Equal((true, (2m, 2m, 3m, 0m, 0m, 0m)), (delivered.Order.Header.IsOpen, delivered.Order.State(product)));
        Assert.Equal((3m, 3m, 0m), delivered.Order.Unwanted(product));
        Assert.Equal(0, (await world.OrderSummaryAsync()).AwaitingDelivery);
        using var nothing = await world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key));
        Assert.Equal((HttpStatusCode.BadRequest, CustomerOrderService.NothingToDeliverMessage), (nothing.StatusCode, (await StockOperationTestData.FieldErrorAsync(nothing)).Message));

        var done = (await ReturnAsync(world, order, product, 3)).Order;
        Assert.Equal((false, (2m, 2m, 0m, 0m, 0m, 3m)), (done.Header.IsOpen, done.State(product)));
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task Raised_again_the_order_keeps_its_goods_and_takes_nothing_more_from_the_shelf()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 20);
        await world.QuantitySetAsync(order, product, 2);

        var raised = await world.QuantitySetAsync(order, product, 5);
        Assert.Equal((5m, 0m, 5m, 0m, 0m, 15m), raised.State(product));
        Assert.Equal((5m, 0m, 5m), raised.Unwanted(product));

        // Above what it holds, only the difference comes from the shelf.
        await world.QuantitySetAsync(order, product, 2);
        Assert.Equal((7m, 0m, 5m, 2m, 0m, 13m), (await world.QuantitySetAsync(order, product, 7)).State(product));
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task A_product_taken_off_stays_to_be_seen_until_its_goods_are_back_and_what_was_delivered_stays_wanted()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var other = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(other, "A-01", 1);
        await world.Admin.ActedAsync(order, "lines", new AddOrderLinesRequest(Key, [new OperationLine(other, 1)]) { Version = await world.VersionAsync(order) });

        var lowered = await world.QuantitySetAsync(order, product, 0);
        Assert.Equal((0m, (5m, 5m, 0m)), (lowered.State(product).Quantity, lowered.Unwanted(product)));

        await world.QuantitySetAsync(order, product, 5);
        await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 2)]));
        using var below = await world.Admin.OrderActionAsync(order, "quantities",
            new ChangeOrderQuantitiesRequest(Key, await world.VersionAsync(order), [new OrderQuantity(product, 1)]));
        Assert.Equal(("lines[0].quantity", OrderTexts.BelowDelivered("2")), await StockOperationTestData.FieldErrorAsync(below));
        Assert.Equal((3m, 3m, 0m), (await world.QuantitySetAsync(order, product, 2)).Unwanted(product));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_undone_put_back_brings_the_goods_to_the_list_again_and_changes_nothing_the_order_wants(bool cancelled)
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        if (cancelled)
        {
            await world.CancelledAsync(order);
        }
        else
        {
            await world.QuantitySetAsync(order, product, 2);
            await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key));
        }

        var unwanted = cancelled ? 5m : 3m;
        var back = await ReturnAsync(world, order, product, unwanted);
        Assert.False(back.Order.Header.IsOpen);

        await world.ReverseByApiAsync(back.Operation!.MovementId);

        var after = await world.Admin.ReservationAsync(order);
        Assert.Equal((true, cancelled), (after.Header.IsOpen, after.Header.CancelledAt is not null));
        Assert.Equal(cancelled ? 5m : 2m, after.State(product).Quantity);
        Assert.Equal((unwanted, unwanted, 0m), after.Unwanted(product));
        Assert.DoesNotContain(after.History, h => h.Kind is OrderEventKind.Reopened or OrderEventKind.QuantityChanged && h.MovementId is not null);
        await world.AssertAllocationsAsync(product);

        // They go back as before, and the order closes again.
        Assert.False((await ReturnAsync(world, order, product, unwanted)).Order.Header.IsOpen);
    }

    [Fact]
    public async Task Undoing_a_picking_or_a_delivery_of_a_cancelled_order_does_not_revive_it()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var picking = (await world.LinesAsync(product))[^1].MovementId;
        var delivery = (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 2)]))).Operation!.MovementId;
        await world.CancelledAsync(order);

        await world.ReverseByApiAsync(delivery);
        var undelivered = await world.Admin.ReservationAsync(order);
        Assert.Equal((true, true, (5m, 5m, 0m)), (undelivered.Header.IsOpen, undelivered.Header.CancelledAt is not null, undelivered.Unwanted(product)));

        await world.ReverseByApiAsync(picking);
        var unpicked = await world.Admin.ReservationAsync(order);
        Assert.Equal((false, true, (5m, 0m, 0m, 0m, 0m, 5m)), (unpicked.Header.IsOpen, unpicked.Header.CancelledAt is not null, unpicked.State(product)));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task Goods_of_a_product_the_order_never_had_keep_it_open_until_they_are_back()
    {
        var world = await WorldAsync();
        var (kept, gone) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(kept, "A-01", 1);
        await world.ReceiveAsync(gone, "A-01", 3);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(kept, 1), new OperationLine(gone, 3)))).Order.Header.Id;
        var back = (await ReturnAsync(world, id, gone, 3)).Operation!.MovementId;
        await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(Key, await world.VersionAsync(id)));

        await world.ReverseByApiAsync(back);
        Assert.Equal((3m, 3m, 0m), (await world.Admin.ReservationAsync(id)).Unwanted(gone));
        await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(kept, 1)]));
        await world.Admin.PutAsJsonAsync($"/api/orders/{id}", new UpdateOrderRequest(Key, await world.VersionAsync(id), OrderPriority.Urgent, null, null), Ct);

        Assert.True((await world.Admin.ReservationAsync(id)).Header.IsOpen);
        Assert.False((await ReturnAsync(world, id, gone, 3)).Order.Header.IsOpen);
    }

    [Theory]
    [InlineData("named")]
    [InlineData("all")]
    [InlineData("shelf")]
    public async Task Nothing_of_a_cancelled_order_is_delivered(string how)
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 8);
        await world.CancelledAsync(order);

        using var response = await world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key, how switch
        {
            "named" => [new DeliverLine(product, 1)],
            "shelf" => [new DeliverLine(product, 1) { FromBinId = world.Bin("A-01").Id }],
            _ => null,
        }));

        Assert.Equal((HttpStatusCode.Conflict, OrderTake.CancelledMessage), await RefusalAsync(response) is var refusal ? (refusal.Status, refusal.Title) : default);
        Assert.Equal(5m, await world.InAreaAsync(order, BinKind.Outgoing));
    }

    /// <summary>K4: an order that is cancelled and still open takes no change but the return of its goods.</summary>
    [Theory]
    [InlineData("lines")]
    [InlineData("quantities")]
    [InlineData("prices")]
    [InlineData("header")]
    [InlineData("allocate")]
    [InlineData("convert")]
    [InlineData("cancel")]
    [InlineData("fetches")]
    [InlineData("picking")]
    [InlineData("pick")]
    public async Task A_cancelled_order_with_goods_takes_no_change(string action)
    {
        var world = await WorldAsync();
        var (sender, product) = (await StockWorld.CreateAsync(factory, world.Admin, true, "D-01"), (await world.BearingAsync()).Id);
        await world.ReceiveAsync(product, "A-01", 8);
        await sender.ReceiveAsync(product, "D-01", 5);
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        var pick = new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2);
        await world.Admin.PickedAsync(list.Header.Id, pick);
        var version = (await world.CancelledAsync(order)).Header.Version;
        var before = (await world.Admin.ReservationAsync(order)).State(product);

        using var response = action switch
        {
            "lines" => await world.Admin.OrderActionAsync(order, "lines", new AddOrderLinesRequest(Key, [new OperationLine(product, 1)]) { Version = version }),
            "quantities" => await world.Admin.OrderActionAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 9)])),
            "prices" => await world.Admin.PutAsJsonAsync($"/api/orders/{order}/prices", new ChangeOrderPricesRequest(Key, version, [new OrderPrice(product, 10m, "TRY")]), Ct),
            "header" => await world.Admin.PutAsJsonAsync($"/api/orders/{order}", new UpdateOrderRequest(Key, version, OrderPriority.Urgent, null, null), Ct),
            "allocate" => await world.Admin.OrderActionAsync(order, "allocate", new AllocateOrderRequest(Key, version)),
            "convert" => await world.Admin.OrderActionAsync(order, "convert", new ConvertOrderRequest(Key, version)),
            "cancel" => await world.Admin.OrderActionAsync(order, "cancel", new CancelOrderRequest(Key, version)),
            "fetches" => await world.Admin.OrderActionAsync(order, "fetches", new FetchOrderRequest(Key, version, sender.Branch.Id, [new OrderQuantity(product, 1)])),
            "picking" => await world.Admin.OpenPickListAsync(order),
            _ => await world.Admin.PickAsync(list.Header.Id, pick with { Quantity = 1 }),
        };

        Assert.True(response.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, $"{(int)response.StatusCode}");
        Assert.Contains("kapa", System.Text.RegularExpressions.Regex.Unescape(await response.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        var after = await world.Admin.ReservationAsync(order);
        Assert.Equal(before, after.State(product));
        Assert.Equal(version, after.Header.Version);
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task A_cancelled_order_is_nobodys_late_delivery()
    {
        var world = await WorldAsync();
        var (product, late, _) = await world.PickedOrderAsync(5, 5);
        var (_, cancelled, _) = await world.PickedOrderAsync(5, 5);
        await world.MoveDeliveryAsync(late, OrderTestData.Today.AddDays(-1));
        await world.MoveDeliveryAsync(cancelled, OrderTestData.Today.AddDays(-9));

        await world.CancelledAsync(cancelled);

        var summary = await world.OrderSummaryAsync();
        Assert.Equal((2, 1, 1), (summary.Open, summary.DeliveryOverdue, summary.AwaitingDelivery));
        Assert.Equal([late], await world.OrdersAsync("overdue"));
        Assert.Equal([late, cancelled], await world.OrdersAsync("open"));
        Assert.False((await world.Admin.ReservationAsync(cancelled)).Header.IsOverdue);
        Assert.Equal([late, cancelled], (await world.OutgoingAsync()).Items.Select(o => o.OrderId));
    }

    /// <summary>
    /// All the customer wanted is delivered, and the order is open only until what was picked too much is on a shelf: nobody waits for
    /// it, however late and urgent it was. The list, its order, the counts and the header say the same.
    /// </summary>
    [Fact]
    public async Task A_lowered_order_that_was_delivered_is_nobodys_late_or_urgent_delivery()
    {
        var world = await WorldAsync();
        var (product, done, _) = await world.PickedOrderAsync(5, 5);
        var (second, partly, _) = await world.PickedOrderAsync(5, 5);
        foreach (var (order, goods) in new[] { (done, product), (partly, second) })
        {
            using var urgent = await world.Admin.PutAsJsonAsync(
                $"/api/orders/{order}", new UpdateOrderRequest(Key, await world.VersionAsync(order), OrderPriority.Urgent, null, null), Ct);
            Assert.Equal(HttpStatusCode.OK, urgent.StatusCode);
            await world.QuantitySetAsync(order, goods, 2);
            await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(goods, order == done ? 2 : 1)]));
        }

        var (_, plain, _) = await world.PickedOrderAsync(1, 1);
        await world.MoveDeliveryAsync(partly, OrderTestData.Today.AddDays(-1));
        await world.MoveDeliveryAsync(done, OrderTestData.Today.AddDays(-9));
        await world.MoveDeliveryAsync(plain, OrderTestData.Today); // late from tomorrow on

        Assert.Equal([partly], await world.OrdersAsync("overdue"));
        Assert.Equal([partly, done, plain], await world.OrdersAsync("open")); // by its date
        var summary = await world.OrderSummaryAsync();
        Assert.Equal((3, 1, 2), (summary.Open, summary.DeliveryOverdue, summary.AwaitingDelivery));
        Assert.Equal([partly, plain, done], (await world.OutgoingAsync()).Items.Select(o => o.OrderId));
        var (finished, waited) = ((await world.Admin.ReservationAsync(done)).Header, (await world.Admin.ReservationAsync(partly)).Header);
        Assert.Equal((true, false, true), (finished.IsOpen, finished.IsOverdue, finished.OnlyPutBack));
        Assert.Equal((true, true, false), (waited.IsOpen, waited.IsOverdue, waited.OnlyPutBack));

        // Nor does its urgency put it before an order that somebody waits for.
        await world.MoveDeliveryAsync(done, OrderTestData.Today.AddDays(1));
        Assert.Equal([partly, plain, done], await world.OrdersAsync("open"));
        await world.MoveDeliveryAsync(done, OrderTestData.Today.AddDays(-9));

        // Raised again it is late again; cancelled it is open for its goods alone.
        await world.QuantitySetAsync(done, product, 3);
        Assert.Equal([done, partly], await world.OrdersAsync("overdue"));
        await world.CancelledAsync(partly);
        Assert.True((await world.Admin.ReservationAsync(partly)).Header.OnlyPutBack);
    }

    [Fact]
    public async Task A_reservation_has_nothing_to_put_back_and_waits_for_delivery_as_before()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 5)))).Order;

        Assert.Equal((5m, 0m, 5m), reservation.Unwanted(product));
        var waiting = Assert.Single((await world.OutgoingAsync("&includeReserved=true")).Items);
        Assert.Equal((false, 0m, 5m), (waiting.IsCancelled, waiting.PutBack, waiting.Deliverable));
        Assert.False((await world.Admin.ActedAsync(reservation.Header.Id, "deliver", new DeliverOrderRequest(Key))).Order.Header.IsOpen);
    }

    /// <summary>F-8, the counter: what the depot picked for a cancelled order waits for a shelf there, not for the vehicle.</summary>
    [Fact]
    public async Task A_transfer_of_a_cancelled_order_waits_for_no_vehicle()
    {
        var (order, route, _) = await (await TransferRoute.CreateAsync(factory)).PickedOnBothSidesAsync();
        Task<TransferSummary> AtDepotAsync() => route.Source.Admin.TransferSummaryAsync(route.Source.Branch.Id);
        Assert.Equal(1, (await AtDepotAsync()).AwaitingVehicle);

        Assert.True(order.Header.IsFetching);
        Assert.False((await route.CancelledAsync(order)).Header.IsFetching);

        Assert.Equal((0, 0), await AtDepotAsync() is var summary ? (summary.AwaitingVehicle, summary.ToPick) : default);
        Assert.Empty((await route.Source.Admin.TransfersAsync($"state=awaitingvehicle&branchId={route.Source.Branch.Id}")).Items);
    }

    /// <summary>Whichever is first, the customer never gets more than the order wants when it is delivered.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_delivery_against_a_cancellation_or_a_lowering_gives_no_more_than_is_wanted(bool cancels)
    {
        var world = await WorldAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, _) = await world.PickedOrderAsync(5, 5);
            var version = await world.VersionAsync(order);

            var statuses = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0 ? await world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 4)]))
                    : cancels ? await world.Admin.OrderActionAsync(order, "cancel", new CancelOrderRequest(Key, version))
                    : await world.Admin.OrderActionAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 2)]));
                Assert.True((int)response.StatusCode < 500, await response.Content.ReadAsStringAsync(Ct));
                return response.StatusCode;
            });

            // One of them came first and the other found the order changed; both never go through.
            Assert.Single(statuses, s => s == HttpStatusCode.OK);
            var after = await world.Admin.ReservationAsync(order);
            Assert.Equal(statuses[0] == HttpStatusCode.OK ? (5m, 4m, 1m) : (cancels ? 5m : 2m, 0m, 5m), after.State(product) is var s ? (s.Quantity, s.Delivered, s.Held) : default);
            Assert.Equal(statuses[1] == HttpStatusCode.OK && cancels, after.Header.CancelledAt is not null);
        }
    }
}
