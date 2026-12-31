using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The other live topics (issue 17, K3, K14): every count and reservation endpoint that changes something sends its topic
/// with the document after it answered with success, and only then; a device waiting for approval, approved or revoked
/// sends Devices; cards, definitions and imports send Catalog, a bulk import once. Over the real hub, as the administrator.
/// </summary>
public sealed class LiveWorkSignalTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    private async Task<(StockWorld World, BrowserClient Admin)> WorldAsync(params string[] shelves)
    {
        var admin = await factory.AdministratorAsync();
        return (await StockWorld.CreateAsync(factory, admin.Http, true, shelves), admin);
    }

    private static Func<LiveSignal, bool> Of(LiveTopic topic, Guid document) => s => s.Topic == topic && s.DocumentId == document;

    [Fact]
    public async Task Every_step_of_a_goods_receipt_sends_receiving_with_the_receipt()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;

        var receipt = await http.OpenedReceiptAsync(ReceiptTestData.Open(world));
        await listener.WaitForAsync(Of(LiveTopic.Receiving, receipt.Id));
        await listener.WaitForNewAsync(Of(LiveTopic.Receiving, receipt.Id), async () =>
            receipt = await http.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(product.Id, 3, 2, 0)));
        await listener.WaitForNewAsync(Of(LiveTopic.Receiving, receipt.Id), async () => receipt = await http.ControlledAsync(receipt));
        await listener.WaitForNewAsync(Of(LiveTopic.Receiving, receipt.Id), async () =>
            await http.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Stock);
    }

    [Fact]
    public async Task Writing_the_lines_of_a_receipt_waiting_for_its_control_sends_stock_for_Kontrolde()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;
        var receipt = await http.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var lineId = Guid.NewGuid();
        Func<LiveSignal, bool> kontrolde = s => s.Topic == LiveTopic.Stock && s.ProductIds.Contains(product.Id) && s.BranchIds.Contains(world.Branch.Id);

        await listener.WaitForNewAsync(kontrolde, async () => receipt = await http.SavedLineAsync(receipt.Id, lineId, ReceiptTestData.Line(product.Id, 3)));
        await listener.WaitForNewAsync(kontrolde, async () =>
        {
            using var deleted = await http.DeleteAsync($"/api/receipts/{receipt.Id}/lines/{lineId}", Ct);
            Assert.Equal(HttpStatusCode.OK, deleted.StatusCode);
        });
        await http.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(product.Id, 2));
        await listener.WaitForNewAsync(kontrolde, async () =>
        {
            using var cancelled = await http.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        });
    }

    [Fact]
    public async Task A_batch_price_written_later_sends_stock_with_its_card_and_location()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var received = await world.ReceiveAsync(product.Id, "A-01", 2);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Stock && s.ProductIds.Contains(product.Id) && s.BranchIds.Contains(world.Branch.Id), async () =>
        {
            using var written = await world.Admin.PostAsJsonAsync($"/api/stock/batches/{received.Lines[0].BatchId}/cost", new SetBatchCostRequest(5m), Ct);
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        });
    }

    [Fact]
    public async Task A_corrected_sale_price_sends_stock_with_its_card_and_location_and_no_price()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        var sale = await world.SellAsync(product.Id, "A-01", 1, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Stock && s.ProductIds.Contains(product.Id) && s.BranchIds.Contains(world.Branch.Id), async () =>
        {
            using var written = await world.Admin.PostAsJsonAsync(
                $"/api/stock/movements/{sale.MovementId}/sale-price/{product.Id}", new SetSalePriceRequest(0, 5m), Ct);
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        });
    }

    [Fact]
    public async Task A_rate_of_a_slip_sends_stock_with_its_cards_and_location()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        var sale = await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(),
            [new OperationLine(product.Id, 1, UnitPrice: 5, Currency: "USD")], world.Branch.Id, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Stock && s.ProductIds.Contains(product.Id) && s.BranchIds.Contains(world.Branch.Id), async () =>
        {
            using var written = await world.Admin.PostAsJsonAsync(
                $"/api/delivery-notes/{sale.DeliveryNoteId}/rates", new SetSlipRatesRequest([new("USD", 41)], [new(product.Id, "USD", 0)]), Ct);
            Assert.Equal(HttpStatusCode.OK, written.StatusCode);
        });
    }

    [Fact]
    public async Task Every_step_of_a_count_sends_counts_with_the_count()
    {
        var (world, admin) = await WorldAsync("A-01", "A-02", "A-03");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5, condition: world.Boxed);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;

        var count = await http.StartedAsync(world.Bin("A-01").Id);
        var id = count.Header.Id;
        await listener.WaitForAsync(Of(LiveTopic.Counts, id));
        var counted = default(CountDetail);
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, id), async () => counted = await http.CountedAsync(id, Pile(product.Id, 4, world.Boxed)));
        var lineId = Assert.Single(counted!.Lines).LineId;
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, id), async () =>
        {
            using var change = await http.PutAsJsonAsync($"/api/counts/{id}/lines/{lineId}", new ChangeCountLineRequest(3), Ct);
            Assert.True(change.IsSuccessStatusCode);
        });
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, id), async () =>
        {
            using var delete = await http.DeleteAsync($"/api/counts/{id}/lines/{lineId}", Ct);
            Assert.True(delete.IsSuccessStatusCode);
        });
        await http.CountedAsync(id, Pile(product.Id, 4, world.Boxed));
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, id), () => http.SubmittedAsync(id));
        var review = await http.ReviewAsync(id);
        var reason = await http.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, id), () => http.ApprovedAsync(id, new ApproveCountRequest(StockOperationTestData.NewKey(), review.Stamp, reason.Id)));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id));

        var returned = (await http.StartedAsync(world.Bin("A-02").Id)).Header.Id;
        await http.CountedAsync(returned, Pile(product.Id, 1, world.Boxed));
        await http.SubmittedAsync(returned);
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, returned), async () =>
        {
            using var back = await http.ReturnCountAsync(returned, "Bir daha say");
            Assert.True(back.IsSuccessStatusCode);
        });
        var cancelled = (await http.StartedAsync(world.Bin("A-03").Id)).Header.Id;
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, cancelled), async () =>
        {
            using var cancel = await http.CancelCountAsync(cancelled);
            Assert.True(cancel.IsSuccessStatusCode);
        });
    }

    [Fact]
    public async Task Every_step_of_a_reservation_sends_reservations_and_delivery_and_cancel_also_stock()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;

        var opened = await http.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)));
        var id = opened.Order.Header.Id;
        await listener.WaitForAsync(Of(LiveTopic.Reservations, id));
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, id), () => Ok(http.PostAsJsonAsync(
            $"/api/orders/{id}/lines", new AddOrderLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2)]), Ct)));
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, id), () => Ok(http.PostAsJsonAsync(
            $"/api/orders/{id}/extend", new ExtendOrderRequest(Today.AddDays(30)), Ct)));
        var stockBefore = listener.Received.Count(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id));
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, id), () => Ok(http.PostAsJsonAsync(
            $"/api/orders/{id}/deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)]), Ct)));
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, id), () => Ok(http.PostAsJsonAsync(
            $"/api/orders/{id}/return", new ReturnOrderRequest(StockOperationTestData.NewKey()), Ct)));
        await Task.Delay(LiveListener.Quiet, Ct);

        Assert.True(listener.Received.Count(s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id)) >= stockBefore + 1);
        Assert.Contains(listener.Received, s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id) && s.TouchesBranch(world.Branch.Id));
    }

    [Fact]
    public async Task What_changes_an_allocation_sends_the_order_and_stock_with_its_products_and_location()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;
        static string Key() => StockOperationTestData.NewKey();
        Func<LiveSignal, bool> stock = s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id) && s.TouchesBranch(world.Branch.Id);

        var order = await world.OrderedAsync((product.Id, 8));
        var id = order.Header.Id;
        Func<LiveSignal, bool> orders = s => Of(LiveTopic.Reservations, id)(s) && s.TouchesProduct(product.Id) && s.TouchesBranch(world.Branch.Id);
        async Task BothAsync(string action, Func<byte[], object> request) => await listener.WaitForNewAsync(stock, () => listener.WaitForNewAsync(orders, async () =>
            order = (await http.ActedAsync(id, action, request(order.Header.Version))).Order));

        // Nothing moved in any of these, and still Satılabilir did.
        await listener.WaitForAsync(orders);
        await listener.WaitForAsync(stock);
        await BothAsync("quantities", v => new ChangeOrderQuantitiesRequest(Key(), v, [new OrderQuantity(product.Id, 7)]));
        await world.ReceiveAsync(product.Id, "A-01", 1);
        await BothAsync("allocate", v => new AllocateOrderRequest(Key(), v));
        await BothAsync("lines", v => new AddOrderLinesRequest(Key(), [new OperationLine(product.Id, 1)]) { Version = v });
        await BothAsync("cancel", v => new CancelOrderRequest(Key(), v));

        // The header says nothing about stock.
        var other = await world.OrderedAsync((product.Id, 1));
        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count(stock);
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, other.Header.Id), () => Ok(http.PutAsJsonAsync(
            $"/api/orders/{other.Header.Id}", new UpdateOrderRequest(Key(), other.Header.Version, OrderPriority.Urgent, null, null), Ct)));
        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(before, listener.Received.Count(stock));
    }

    [Fact]
    public async Task Every_step_of_a_pick_list_sends_picking_and_a_picking_its_order_and_stock_too()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = (await world.OrderedAsync((product.Id, 4))).Header.Id;
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        var http = world.Admin;
        Func<LiveSignal, bool> stock = s => s.Topic == LiveTopic.Stock && s.TouchesProduct(product.Id) && s.TouchesBranch(world.Branch.Id);

        // The engine sends the orders topic too when an allocation moves; merged with it the order's own signal names none.
        Func<LiveSignal, bool> orders = s => s.Topic == LiveTopic.Reservations && (s.DocumentId is null || s.DocumentId == order);

        var list = await http.PickListOpenedAsync(order);
        var id = list.Header.Id;
        await listener.WaitForAsync(Of(LiveTopic.Picking, id));
        PickResult? picked = null;
        await listener.WaitForNewAsync(stock, () => listener.WaitForNewAsync(orders, () => listener.WaitForNewAsync(Of(LiveTopic.Picking, id), async () =>
            picked = await http.PickedAsync(id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 1)))));
        await listener.WaitForNewAsync(orders, () => listener.WaitForNewAsync(Of(LiveTopic.Picking, order), () => world.ReverseByApiAsync(picked!.Operation.MovementId)));
        await listener.WaitForNewAsync(Of(LiveTopic.Picking, id), () => Ok(http.ClosePickListAsync(id, "Yarın")));

        // Cancelling closes the order's open list, which whoever sees only the pick lists has to hear.
        await http.PickListOpenedAsync(order);
        var version = (await http.ReservationAsync(order)).Header.Version;
        await listener.WaitForNewAsync(Of(LiveTopic.Picking, order), () => http.ActedAsync(order, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version)));
    }

    /// <summary>T2-09, K7: Gidecekler names the list of an order, so whoever reads the orders hears of one made or closed; a refused one tells nobody.</summary>
    [Fact]
    public async Task A_distribution_list_made_and_closed_sends_the_orders_of_its_location()
    {
        var (world, admin) = await WorldAsync("A-01");
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        await Task.Delay(LiveListener.Quiet, Ct);

        var list = (await world.DistributedAsync(order)).Header.Id;
        var made = await listener.WaitForAsync(Of(LiveTopic.Reservations, list));
        Assert.Equal([world.Branch.Id], made.BranchIds);
        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count;
        using (await world.Admin.DistributeAsync(new CreateDistributionListRequest(StockOperationTestData.NewKey(), world.Branch.Id, [order])))
        {
        }

        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(before, listener.Received.Count);
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, list), () => world.ListClosedAsync(list));
    }

    /// <summary>T2-10: its page and the counts of its location hear of it, by its own id; a refused one says nothing.</summary>
    [Fact]
    public async Task A_full_count_begun_and_ended_sends_counts_to_its_location()
    {
        var (world, admin) = await WorldAsync("A-01");
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var round = (await world.RoundStartedAsync()).Header.Id;
        Assert.Equal([world.Branch.Id], (await listener.WaitForAsync(Of(LiveTopic.Counts, round))).BranchIds);
        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count;
        using (var second = await world.Admin.StartRoundAsync(world.Branch.Id))
        using (var unconfirmed = await world.Admin.CloseRoundAsync(round))
        {
            Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.BadRequest), (second.StatusCode, unconfirmed.StatusCode));
        }

        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(before, listener.Received.Count);
        await listener.WaitForNewAsync(Of(LiveTopic.Counts, round), () => world.RoundClosedAsync(round));
    }

    /// <summary>T2-05, K13: the order the shelves are suggested in changes on every list there, so no list is named.</summary>
    [Fact]
    public async Task A_mark_and_its_withdrawal_send_picking_without_a_document_and_counts()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var list = await world.ListedAsync((product.Id, 4));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        Func<LiveTopic, Func<LiveSignal, bool>> sent = topic => s => s.Topic == topic && s.DocumentId is null && s.BranchIds.SequenceEqual([world.Branch.Id]);
        PickListDetail? marked = null;

        // What the setup sent is still on its way.
        await Task.Delay(LiveListener.Quiet, Ct);
        var stock = listener.Received.Count(s => s.Topic == LiveTopic.Stock);

        await listener.WaitForNewAsync(sent(LiveTopic.Counts), () => listener.WaitForNewAsync(sent(LiveTopic.Picking), async () =>
            marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id)));
        await listener.WaitForNewAsync(sent(LiveTopic.Counts), () => listener.WaitForNewAsync(sent(LiveTopic.Picking), () =>
            world.Admin.WithdrawnMissAsync(list.Header.Id, marked!.Lines[0].Misses.Single().Id)));
        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(stock, listener.Received.Count(s => s.Topic == LiveTopic.Stock));
    }

    /// <summary>
    /// T2-05, K6: a shelf made inactive closes its count task, so whoever counts hears of it, and whoever picks there: their
    /// lists are sent elsewhere no more, and a picker need not see the counts (P-4). One without a task closes nothing.
    /// </summary>
    [Fact]
    public async Task A_shelf_made_inactive_with_a_task_sends_counts_and_picking()
    {
        var (world, admin) = await WorldAsync("A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var list = await world.ListedAsync((product.Id, 4));
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id);
        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 5, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        await Task.Delay(LiveListener.Quiet, Ct);
        Func<LiveTopic, Func<LiveSignal, bool>> sent = topic => s => s.Topic == topic && s.DocumentId is null && s.BranchIds.SequenceEqual([world.Branch.Id]);
        Func<bool, Task> activeAsync = active => Ok(world.Admin.PutAsJsonAsync($"/api/bins/{world.Bin("A-01").Id}", new UpdateBinRequest("A-01", null, active), Ct));

        await listener.WaitForNewAsync(sent(LiveTopic.Counts), () => listener.WaitForNewAsync(sent(LiveTopic.Picking), () => activeAsync(false)));

        await activeAsync(true);
        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count(sent(LiveTopic.Picking));
        await activeAsync(false);
        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(before, listener.Received.Count(sent(LiveTopic.Picking)));
    }

    /// <summary>P-4: a count that closed a task, with a difference or without, sends the location's pick lists; one without a task does not.</summary>
    [Theory]
    [InlineData(5)]
    [InlineData(3)]
    public async Task A_count_that_closes_a_task_sends_picking(int found)
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var list = await world.ListedAsync((product.Id, 2));
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        await Task.Delay(LiveListener.Quiet, Ct);
        Func<LiveSignal, bool> sent = s => s.Topic == LiveTopic.Picking && s.DocumentId is null && s.BranchIds.SequenceEqual([world.Branch.Id]);
        Func<Task> countAsync = () => world.CountedAndApprovedAsync("A-01", CountTestData.Pile(product.Id, found, list.Lines[0].ConditionId));

        await listener.WaitForNewAsync(sent, countAsync);

        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count(sent);
        await countAsync(); // no task any more
        await Task.Delay(LiveListener.Quiet, Ct);
        Assert.Equal(before, listener.Received.Count(sent));
    }

    [Fact]
    public async Task A_refused_picking_sends_nothing()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = (await world.OrderedAsync((product.Id, 4))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count;

        using var refused = await world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 9));
        await Task.Delay(LiveListener.Quiet, Ct);

        Assert.False(refused.IsSuccessStatusCode);
        Assert.Equal(before, listener.Received.Count);
    }

    [Fact]
    public async Task A_product_taken_off_an_open_order_is_named_too()
    {
        // The answer lists the products the order still wants; screens that show the other one need the signal as much.
        var (world, admin) = await WorldAsync("A-01");
        var (kept, gone) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(gone.Id, "A-01", 5);
        var order = await world.OrderedAsync((kept.Id, 1), (gone.Id, 3));
        var id = order.Header.Id;
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var after = await world.Admin.ActedAsync(id, "quantities",
            new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(gone.Id, 0)]));

        Assert.True(after.Order.Header.IsOpen);
        await listener.WaitForAsync(s => Of(LiveTopic.Reservations, id)(s) && s.ProductIds.Contains(gone.Id) && s.ProductIds.Contains(kept.Id));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Stock && s.ProductIds.Contains(gone.Id) && s.TouchesBranch(world.Branch.Id));
    }

    [Fact]
    public async Task Undoing_a_delivery_under_a_reservation_sends_reservations_with_the_reservation()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order.Header.Id;
        using (var deliver = await world.Admin.PostAsJsonAsync($"/api/orders/{id}/deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, deliver.StatusCode);
        }

        var delivered = (await world.Admin.MovementsAsync($"?documentKind=CustomerOrder&documentId={id}&kind=Deliver")).Items.Single();
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        // Geri al reopens the reservation: its list, its detail and the bell read it again (review 17 engine I-1).
        await listener.WaitForNewAsync(Of(LiveTopic.Reservations, id), () => Ok(world.Admin.PostAsJsonAsync(
            $"/api/stock/movements/{delivered.Id}/reverse", new ReverseMovementRequest(wrong.Id, null), Ct)));
    }

    [Fact]
    public async Task Refused_answers_and_reads_send_nothing()
    {
        var (world, admin) = await WorldAsync("A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order.Header.Id;
        var readerUser = await LiveDevices.CreateUserAsync(admin, "canli.okur", LiveDevices.Grant(InventoryPermissions.ReservationsView), LiveDevices.Grant(InventoryPermissions.CountsView));
        await LiveDevices.SetBranchesAsync(admin, readerUser.Id, world.Branch.Id);
        var (readerBrowser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, "canli.okur");
        using var reader = readerBrowser;
        using var stranger = factory.CreateClient();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        using var past = await world.Admin.PostAsJsonAsync($"/api/orders/{id}/extend", new ExtendOrderRequest(Today.AddDays(-1)), Ct);
        using var forbidden = await reader.PostAsJsonAsync($"/api/orders/{id}/extend", new ExtendOrderRequest(Today.AddDays(9)));
        using var unauthorized = await stranger.PostAsJsonAsync($"/api/orders/{id}/extend", new ExtendOrderRequest(Today.AddDays(9)), Ct);
        using var badCount = await world.Admin.StartCountAsync(Guid.NewGuid());
        using var read = await world.Admin.GetAsync($"/api/orders/{id}", Ct);
        using var list = await world.Admin.GetAsync("/api/counts", Ct);

        Assert.Equal(
            [HttpStatusCode.BadRequest, HttpStatusCode.Forbidden, HttpStatusCode.Unauthorized, HttpStatusCode.OK, HttpStatusCode.OK],
            [past.StatusCode, forbidden.StatusCode, unauthorized.StatusCode, read.StatusCode, list.StatusCode]);
        Assert.False(badCount.IsSuccessStatusCode);
        await listener.AssertNoneAsync(s => s.Topic is LiveTopic.Reservations or LiveTopic.Counts);
    }

    [Fact]
    public async Task A_device_waiting_for_approval_and_its_approval_and_revocation_send_devices()
    {
        var admin = await factory.AdministratorAsync();
        await LiveDevices.CreateUserAsync(admin, "canli.yenicihaz");
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        using var browser = new BrowserClient(factory);

        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Devices, async () =>
        {
            using var waiting = await browser.LoginAsync("canli.yenicihaz", LiveDevices.Password);
            Assert.Equal(HttpStatusCode.Forbidden, waiting.StatusCode);
        });
        var devices = await admin.GetFromJsonAsync<List<Otomasyon.Modules.Identity.Contracts.RegisteredDeviceSummary>>("/api/devices");
        var device = devices.Single(d => d.RequestedBy?.UserName == "canli.yenicihaz");
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Devices, () => LiveDevices.ApproveAsync(admin, device.Id, Otomasyon.Modules.Identity.Contracts.Channels.Computer));
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Devices, () => LiveDevices.RevokeAsync(admin, device.Id));
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Access);
    }

    [Fact]
    public async Task A_saved_card_a_definition_and_an_import_send_catalog_and_a_bulk_import_sends_it_once()
    {
        var admin = await factory.AdministratorAsync();
        var http = admin.Http;
        var setup = await http.CreateSetupAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var card = await http.CreateProductAsync(setup.ProductRequest("6204 " + Guid.NewGuid().ToString("N")[..4]));
        await listener.WaitForAsync(s => s.Topic == LiveTopic.Catalog && !s.Wide && s.ProductIds.Contains(card.Id));
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Catalog && s.Wide, () => http.CreateBrandAsync());

        await Task.Delay(LiveListener.Quiet, Ct);
        var before = listener.Received.Count(s => s.Topic == LiveTopic.Catalog);
        var widesBefore = listener.Received.Count(s => s.Topic == LiveTopic.Catalog && s.Wide);
        var report = default(Otomasyon.SharedKernel.Excel.ImportReport);
        string[] headers = ["Marka", "Kategori", "Tam kod", "Ad", "Birim", "Takip tipi", "Barkodlar", "Alternatif kodlar", "Tercih edilen tedarikçi", "Liste fiyatı", "Para birimi", "Not", "Aktif", "İç kod"];
        var rows = Enumerable.Range(0, 60)
            .Select(i => new[] { setup.Brand.Name, setup.Category.Name, $"NU{i:000} {Guid.NewGuid().ToString("N")[..4]}", "", setup.Unit.Name, "", "", "", "", "", "", "", "", "" })
            .ToArray();
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Catalog && s.Wide, async () => report = await http.ImportAsync("urun-kartlari", ExcelTestData.Xlsx(headers, rows)));
        await Task.Delay(LiveListener.Quiet, Ct);

        // One wide message for the import, not one per card (a background equivalence recompute may add one more).
        Assert.Equal(60, report!.Created);
        Assert.InRange(listener.Received.Count(s => s.Topic == LiveTopic.Catalog && s.Wide) - widesBefore, 1, 2);
        Assert.InRange(listener.Received.Count(s => s.Topic == LiveTopic.Catalog) - before, 1, 4);
    }

    /// <summary>T2-07: the replenishment pages follow a new min or max, on the card's screen and from the min/max file.</summary>
    [Fact]
    public async Task A_card_saved_with_only_another_level_sends_catalog()
    {
        var admin = await factory.AdministratorAsync();
        var http = admin.Http;
        var setup = await http.CreateSetupAsync();
        var branch = await http.CreateBranchAsync();
        var request = setup.ProductRequest("6204 " + Guid.NewGuid().ToString("N")[..4]) with { LocationLevels = [new(branch.Id, 1, 2)] };
        var card = await http.CreateProductAsync(request);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Catalog && s.ProductIds.Contains(card.Id), () => Ok(http.PutAsJsonAsync(
            $"/api/products/{card.Id}", request with { LocationLevels = [new(branch.Id, 1, 3)], RowVersion = card.RowVersion }, Ct)));
        await listener.WaitForNewAsync(s => s.Topic == LiveTopic.Catalog && s.Wide, () => http.ImportAsync(
            "min-maks", ExcelTestData.Xlsx(["İç kod", "Marka", "Tam kod", "Lokasyon kodu", "Min", "Maks"], [card.InternalCode, "", "", branch.Code, "1", "4"])));
    }

    private static async Task Ok(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
    }
}
