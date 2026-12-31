using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stored notifications (T2-13): one row per event and location, written with the event or not at all, never twice for a
/// repeated request; the live signal goes out once the row stands.
/// </summary>
public sealed class NotificationWriterTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<CreateOrderRequest> FormAsync(StockWorld world, Guid product, decimal quantity, OrderPriority priority = OrderPriority.Urgent)
    {
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        return OrderTestData.Order(world, customer.Id, new OperationLine(product, quantity)) with { Priority = priority };
    }

    /// <summary>Saves the order's header as it stands with this priority (and note).</summary>
    private static async Task<OrderDetail> PrioritizedAsync(StockWorld world, Guid orderId, OrderPriority priority, string? note = null)
    {
        var header = (await world.Admin.ReservationAsync(orderId)).Header;
        using var response = await world.Admin.PutAsJsonAsync(
            $"/api/orders/{orderId}", new UpdateOrderRequest(Key, header.Version, priority, header.DeliveryDate, note), Ct);
        return (await StockOperationTestData.ReservationResultAsync(response)).Order;
    }

    [Fact]
    public async Task Urgent_order_writes_one_row_and_a_repeated_form_writes_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        var form = await FormAsync(world, product, 3);
        var before = DateTimeOffset.UtcNow;

        var opened = await world.Admin.ReservedAsync(form);
        var again = await world.Admin.ReservedAsync(form);

        Assert.True(again.Replayed);
        var row = Assert.Single(await world.NotificationsAsync());
        Assert.Equal(
            (NotificationKind.UrgentOrder, DocumentKind.CustomerOrder, opened.Order.Header.Id, 1, (Guid?)null, (Guid?)world.AdminId),
            (row.Kind, row.DocumentKind, row.DocumentId, row.Sequence, row.MovementId, row.CreatedBy));
        Assert.InRange(row.CreatedAt, before.AddMinutes(-1), DateTimeOffset.UtcNow.AddMinutes(1));
        Assert.Equal(1, factory.SignalsAt(world));
    }

    /// <summary>The same form sent many times at once.</summary>
    [Fact]
    public async Task An_urgent_form_sent_at_once_writes_one_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var form = await FormAsync(world, (await world.BearingAsync()).Id, 3);

        await StartLine.RunAsync(4, async _ =>
        {
            using var response = await world.Admin.ReserveAsync(form);
            return response.StatusCode;
        });

        Assert.Single(await world.NotificationsAsync());
        Assert.Equal(1, factory.SignalsAt(world));
    }

    [Fact]
    public async Task An_order_or_a_reservation_that_is_not_an_urgent_order_writes_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);

        await world.Admin.ReservedAsync(await FormAsync(world, product, 1, OrderPriority.Normal));
        var urgent = await world.Admin.ReservedAsync((await FormAsync(world, product, 1)) with { Type = CustomerOrderType.Reservation });
        await PrioritizedAsync(world, urgent.Order.Header.Id, OrderPriority.Normal);
        await PrioritizedAsync(world, urgent.Order.Header.Id, OrderPriority.Urgent);

        Assert.Empty(await world.NotificationsAsync());
        Assert.Equal(0, factory.SignalsAt(world));
    }

    [Fact]
    public async Task Raising_to_urgent_writes_a_row_and_saving_urgent_again_does_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var id = (await world.OrderedAsync(((await world.BearingAsync()).Id, 3))).Header.Id;
        await PrioritizedAsync(world, id, OrderPriority.Normal, "Kapıda");
        Assert.Empty(await world.NotificationsAsync());

        await PrioritizedAsync(world, id, OrderPriority.Urgent);
        await PrioritizedAsync(world, id, OrderPriority.Urgent, "Kapıda");

        Assert.Equal([(NotificationKind.UrgentOrder, id, 1)], await world.NotedAsync());
        Assert.Equal(1, factory.SignalsAt(world));
    }

    [Fact]
    public async Task Urgent_normal_urgent_writes_a_second_row_with_the_next_sequence()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var id = (await world.Admin.ReservedAsync(await FormAsync(world, (await world.BearingAsync()).Id, 3))).Order.Header.Id;

        await PrioritizedAsync(world, id, OrderPriority.Normal);
        Assert.Single(await world.NotificationsAsync());
        await PrioritizedAsync(world, id, OrderPriority.Urgent);

        Assert.Equal([(NotificationKind.UrgentOrder, id, 1), (NotificationKind.UrgentOrder, id, 2)], await world.NotedAsync());
    }

    [Fact]
    public async Task A_refused_change_leaves_no_row_and_no_signal()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var order = await world.OrderedAsync(((await world.BearingAsync()).Id, 3));
        await PrioritizedAsync(world, order.Header.Id, OrderPriority.Normal, "Kapıda");

        using var stale = await world.Admin.PutAsJsonAsync(
            $"/api/orders/{order.Header.Id}", new UpdateOrderRequest(Key, order.Header.Version, OrderPriority.Urgent, null, null), Ct);

        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Empty(await world.NotificationsAsync());
        Assert.Equal(0, factory.SignalsAt(world));
    }

    [Fact]
    public async Task Converting_an_urgent_reservation_writes_a_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        async Task<Guid> ConvertedAsync(OrderPriority priority)
        {
            var form = (await FormAsync(world, product, 1, priority)) with { Type = CustomerOrderType.Reservation };
            var header = (await world.Admin.ReservedAsync(form)).Order.Header;
            var convert = new ConvertOrderRequest(Key, header.Version, null);
            await world.Admin.ActedAsync(header.Id, "convert", convert);
            Assert.True((await world.Admin.ActedAsync(header.Id, "convert", convert)).Replayed);
            return header.Id;
        }

        await ConvertedAsync(OrderPriority.Normal);
        var urgent = await ConvertedAsync(OrderPriority.Urgent);

        Assert.Equal([(NotificationKind.UrgentOrder, urgent, 1)], await world.NotedAsync());
    }

    [Fact]
    public async Task Urgent_counter_fetch_writes_the_order_row_and_the_depot_row()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var form = (await FormAsync(route.Target, product, 3)) with { SourceBranchId = route.Source.Branch.Id };

        var opened = await route.Target.Admin.ReservedAsync(form);
        await route.Target.Admin.ReservedAsync(form);

        Assert.Equal([(NotificationKind.UrgentOrder, opened.Order.Header.Id, 1)], await route.Target.NotedAsync());
        var depot = Assert.Single(await route.Source.NotificationsAsync());
        Assert.Equal((NotificationKind.UrgentOrder, DocumentKind.Transfer, opened.TransferId!.Value, 1), (depot.Kind, depot.DocumentKind, depot.DocumentId, depot.Sequence));

        // One signal for both locations.
        var (signal, pace, committed) = Assert.Single(factory.Signals, s => s.Signal.BranchIds.Contains(route.Source.Branch.Id));
        Assert.Equal(new[] { route.Source.Branch.Id, route.Target.Branch.Id }.Order(), signal.BranchIds.Order());
        Assert.Equal((LivePace.Normal, 2), (pace, committed));
        Assert.Equal((0, 0, null, false), (signal.ProductIds.Count, signal.BinIds.Count, signal.DocumentId, signal.Wide));
    }

    [Fact]
    public async Task A_non_urgent_fetch_writes_nothing()
    {
        var (_, route, _) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(5, 3);

        Assert.Empty(await route.Source.NotificationsAsync());
        Assert.Empty(await route.Target.NotificationsAsync());
    }

    [Fact]
    public async Task A_fetch_for_an_urgent_order_writes_the_depot_row_only()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var order = await route.UrgentAsync(product, 3);

        (_, route) = await route.FetchedAsync(order, (product, 3));

        Assert.Equal([(NotificationKind.UrgentOrder, route.Document.Id, 1)], await route.Source.NotedAsync());
        Assert.Equal([(NotificationKind.UrgentOrder, order.Header.Id, 1)], await route.Target.NotedAsync());
    }

    /// <summary>Raised while its goods are asked for: each depot that still prepares is told, the one whose vehicle left is not.</summary>
    [Fact]
    public async Task Raising_to_urgent_tells_the_depot_of_each_transfer_being_prepared()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var product = (await start.Source.BearingAsync()).Id;
        await start.Source.ReceiveAsync(product, "A-01", 5);
        var (order, left) = await start.FetchedAsync(await start.Target.OrderedAsync((product, 3)), (product, 1));
        (order, var first) = await start.FetchedAsync(order, (product, 1));
        (order, var second) = await start.FetchedAsync(order, (product, 1));
        await left.Source.PostedAsync(left.Picking(product, 1));
        await left.Source.Admin.DispatchedAsync(left.Document.Id);

        await PrioritizedAsync(start.Target, order.Header.Id, OrderPriority.Urgent);

        Assert.Equal(
            new[] { first.Document.Id, second.Document.Id }.Order(),
            (await start.Source.NotificationsAsync()).Where(n => n.Kind == NotificationKind.UrgentOrder && n.Sequence == 1).Select(n => n.DocumentId).Order());
        Assert.Contains((NotificationKind.UrgentOrder, order.Header.Id, 1), await start.Target.NotedAsync());
    }

    [Fact]
    public async Task Every_departure_writes_one_incoming_row_the_added_vehicle_too()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        Assert.Empty(await route.Target.NotificationsAsync());

        var sent = await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Source.Admin.TakenOverAsync(route.Document.Id);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        using var reported = await route.Source.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 2));
        var surplus = (await PickingTestData.ReadAsync<TransferDetail>(reported)).Surpluses[0].Id;
        using var response = await route.Source.Admin.AddSurplusAsync(route.Document.Id, surplus, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id));
        var added = await PickingTestData.ReadAsync<TransferOperationResult>(response);

        var rows = await route.Target.NotificationsAsync();
        Assert.Equal([(1, (Guid?)sent.Operation.MovementId), (2, added.Operation.MovementId)], rows.Select(r => (r.Sequence, r.MovementId)));
        Assert.All(rows, r => Assert.Equal((NotificationKind.IncomingTransfer, DocumentKind.Transfer, route.Document.Id), (r.Kind, r.DocumentKind, r.DocumentId)));
        Assert.Empty(await route.Source.NotificationsAsync());
        Assert.Equal((2, 0), (factory.SignalsAt(route.Target), factory.SignalsAt(route.Source)));
    }

    [Fact]
    public async Task A_replayed_dispatch_writes_nothing()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        var form = (await route.ReadAsync()).Departure();

        var answers = await StartLine.RunAsync(3, async _ =>
        {
            using var response = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, form);
            return response.StatusCode;
        });
        using var again = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, form);

        Assert.Contains(HttpStatusCode.OK, answers);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.Single(await route.Target.NotificationsAsync());
        Assert.Equal(1, factory.SignalsAt(route.Target));
    }

    [Fact]
    public async Task A_refused_departure_leaves_no_row_and_no_number()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        var form = (await route.ReadAsync()).Departure();
        await route.PickedAsync(product, 1, receive: true);

        using var refused = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, form);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Empty(await route.Target.NotificationsAsync());
        Assert.Empty((await route.ReadAsync()).Slips);
        Assert.Equal(0, factory.SignalsAt(route.Target));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Control_with_a_difference_writes_one_row_also_when_nothing_came(bool nothing)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (first, second) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        var receipt = await world.Admin.ReceiptWithAsync(
            world, ReceiptTestData.Line(first, 5, nothing ? 0 : 3, 0), ReceiptTestData.Line(second, 2, 0, nothing ? 0 : 2));

        await world.Admin.ControlledAsync(receipt);
        await world.Admin.ControlledAsync(receipt);

        var row = Assert.Single(await world.NotificationsAsync());
        Assert.Equal(
            (NotificationKind.ReceiptDiscrepancy, DocumentKind.GoodsReceipt, receipt.Id, 1, (Guid?)world.AdminId),
            (row.Kind, row.DocumentKind, row.DocumentId, row.Sequence, row.CreatedBy));
        Assert.Equal(1, Assert.Single(factory.Signals, s => s.Signal.BranchIds.Contains(world.Branch.Id)).Committed);
    }

    [Fact]
    public async Task Control_without_difference_writes_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line((await world.BearingAsync()).Id, 5, 5, 0));

        await world.Admin.ControlledAsync(receipt);

        Assert.Empty(await world.NotificationsAsync());
        Assert.Equal(0, factory.SignalsAt(world));
    }

    /// <summary>A shelf and an area (Gelenler): the area opens again before the approval, and is told of all the same.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_count_with_differences_writes_a_row_again_after_it_was_returned(bool area)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var count = (await world.Admin.StartedAsync(area ? world.Area(BinKind.Incoming).Id : world.Bin("A-01").Id)).Header.Id;
        await world.Admin.CountedAsync(count, CountTestData.Pile(product, 4, world.Boxed));

        await world.Admin.SubmittedAsync(count);
        await world.Admin.SubmittedAsync(count);
        Assert.Equal([(NotificationKind.CountApproval, count, 1)], await world.NotedAsync());

        using (var returned = await world.Admin.ReturnCountAsync(count, "Bir daha sayın"))
        {
            Assert.True(returned.IsSuccessStatusCode);
        }

        if (area)
        {
            await world.Admin.CountedAsync(count, CountTestData.Pile(product, 4, world.Boxed));
        }

        Assert.Single(await world.NotificationsAsync());
        await world.Admin.SubmittedAsync(count);

        Assert.Equal([(NotificationKind.CountApproval, count, 1), (NotificationKind.CountApproval, count, 2)], await world.NotedAsync());
        Assert.All(await world.NotificationsAsync(), n => Assert.Equal((DocumentKind.CountSession, (Guid?)world.AdminId), (n.DocumentKind, n.CreatedBy)));
        Assert.Equal([1, 2], factory.Signals.Where(s => s.Signal.BranchIds.Contains(world.Branch.Id)).Select(s => s.Committed));
    }

    [Fact]
    public async Task A_count_without_difference_writes_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var count = (await world.Admin.StartedAsync(world.Bin("A-01").Id)).Header.Id;

        await world.Admin.SubmittedAsync(count, confirmEmpty: true);

        Assert.Empty(await world.NotificationsAsync());
        Assert.Equal(0, factory.SignalsAt(world));
    }

    /// <summary>Where the notification cannot be written the event is not either: they are one transaction.</summary>
    [Fact]
    public async Task A_rolled_back_event_leaves_no_row_and_no_signal()
    {
        await using var own = new NotificationApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        var order = await FormAsync(route.Source, product, 1);
        var receipt = await route.Source.Admin.ReceiptWithAsync(route.Source, ReceiptTestData.Line(product, 5, 3, 0));
        var empty = await route.Source.Admin.ReceiptWithAsync(route.Source, ReceiptTestData.Line(product, 5, 0, 0));
        var count = (await route.Source.Admin.StartedAsync(route.Source.Bin("A-02").Id)).Header.Id;
        await route.Source.Admin.CountedAsync(count, CountTestData.Pile(product, 1, route.Source.Boxed));
        var departure = (await route.ReadAsync()).Departure();
        await route.Source.InventoryAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE inventory.Notifications ADD CONSTRAINT CK_Notifications_Refused CHECK (Sequence < 0)", Ct));

        await FailsAsync(route.Source.Admin.DispatchTransferAsync(route.Document.Id, departure));
        await FailsAsync(route.Source.Admin.ReserveAsync(order));
        await FailsAsync(route.Source.Admin.ControlAsync(receipt));
        await FailsAsync(route.Source.Admin.ControlAsync(empty));
        await FailsAsync(route.Source.Admin.SubmitCountAsync(count));

        Assert.Equal((TransferStatus.Preparing, 4m, 0m), (
            (await route.ReadAsync()).Header.Status, await route.AtSourceAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.InTransit)));
        Assert.Equal(0, await route.Source.InventoryAsync(db => db.CustomerOrders.CountAsync(o => o.PartyId == order.PartyId, Ct)));
        Assert.Equal(ReceiptStatus.AwaitingControl, (await route.Source.Admin.ReceiptAsync(receipt.Id)).Status);
        Assert.Equal(ReceiptStatus.AwaitingControl, (await route.Source.Admin.ReceiptAsync(empty.Id)).Status);
        Assert.Equal(CountStatus.Counting, (await route.Source.Admin.CountAsync(count)).Header.Status);
        Assert.Empty(own.Signals);

        // The same forms, once they can be written.
        await route.Source.InventoryAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE inventory.Notifications DROP CONSTRAINT CK_Notifications_Refused", Ct));
        using (var sent = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, departure))
        {
            Assert.Equal(HttpStatusCode.OK, sent.StatusCode);
        }

        Assert.Single(await route.Target.NotificationsAsync());

        static async Task FailsAsync(Task<HttpResponseMessage> call)
        {
            try
            {
                using var response = await call;
                Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            }
            catch (DbUpdateException)
            {
                // The test server hands an unhandled exception on.
            }
        }
    }
}
