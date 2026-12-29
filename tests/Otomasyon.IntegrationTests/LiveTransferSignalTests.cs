using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>The live signals of the transfers (T2-06): every write names the transfer and both of its ends; a refused one tells nobody.</summary>
public sealed class LiveTransferSignalTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    [Fact]
    public async Task Opening_and_cancelling_tell_both_locations_and_a_refused_write_nobody()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = await route.Source.BearingAsync();
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 1))).Header.Id;
        var opened = await listener.WaitForAsync(s => s.Topic == LiveTopic.Transfers);
        using (var refused = await admin.Http.CancelTransferAsync(id, null))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }

        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Transfers && s != opened);
        using (await admin.Http.CancelTransferAsync(id, "Vazgeçildi"))
        {
        }

        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
        var signals = listener.Received.Where(s => s.Topic == LiveTopic.Transfers).ToList();
        Assert.Equal(2, signals.Count);
        Assert.All(signals, s =>
        {
            Assert.Equal((id, false), (s.DocumentId!.Value, s.Wide));
            Assert.Equal([product.Id], s.ProductIds);
            Assert.Equal(new[] { route.Source.Branch.Id, route.Target.Branch.Id }.Order(), s.BranchIds.Order());
        });
    }

    /// <summary>T2-08, K10: goods asked for an order and given up tell both ends of the transfer and the orders; the depot's lists and Satılabilir move too.</summary>
    [Fact]
    public async Task Asking_for_an_orders_goods_and_giving_them_up_tell_both_locations()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var order = await route.Target.OrderedAsync((product, 3));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        async Task ToldAsync(Func<Task<Guid>> write)
        {
            var before = listener.Received.Count;
            var id = await write();
            await listener.WaitForAsync(s => s.Topic == LiveTopic.Picking && s.DocumentId == id);
            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            var signals = listener.Received.Skip(before).ToList();
            foreach (var branch in new[] { route.Source.Branch.Id, route.Target.Branch.Id })
            {
                Assert.Contains(signals, s => s.Topic == LiveTopic.Transfers && s.DocumentId == id && s.TouchesBranch(branch) && s.TouchesProduct(product));
                Assert.Contains(signals, s => s.Topic == LiveTopic.Reservations && s.DocumentId == order.Header.Id && s.TouchesBranch(branch) && s.TouchesProduct(product));
                Assert.Contains(signals, s => s.Topic == LiveTopic.Stock && s.TouchesBranch(branch) && s.TouchesProduct(product));
            }

            Assert.Contains(signals, s => s.Topic == LiveTopic.Picking && s.BranchIds.SequenceEqual([route.Source.Branch.Id]));
        }

        TransferRoute bound = route;
        await ToldAsync(async () =>
        {
            (_, bound) = await route.FetchedAsync(order, (product, 3));
            return bound.Document.Id;
        });
        await ToldAsync(async () =>
        {
            await bound.WithdrawnAsync(order.Header.Id, bound.Document.Id);
            return bound.Document.Id;
        });
    }

    /// <summary>T2-08, K10: what the depot does to a bound transfer's goods changes the shop's order, so the shop's screens read it again.</summary>
    [Fact]
    public async Task What_the_sender_does_to_an_orders_goods_tells_the_orders_location()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var (_, bound, product) = await route.BoundAsync(stock: 6, quantity: 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        Func<LiveSignal, bool> atShop = s => s.Topic == LiveTopic.Reservations && s.TouchesBranch(route.Target.Branch.Id) && s.TouchesProduct(product);
        Task ToldAsync(Func<Task> write) => listener.WaitForNewAsync(atShop, write);

        // Thrown away: the transfer had five, now it has four.
        await ToldAsync(() => route.Source.PostedAsync(new PostingRequest(
            MovementKind.Waste, [StockWorld.Out(product, 2, route.Source.Bin("A-01").Id)], Reason: "Kırık")));
        await ToldAsync(() => bound.Source.PostedAsync(bound.Picking(product, 3)));
        await ToldAsync(() => admin.Http.DispatchedAsync(bound.Document.Id));
        var one = new TransferGoodsLine(product, (await bound.ReadAsync()).Goods[0].ConditionId, 1);
        await ToldAsync(() => admin.Http.TakenOverAsync(bound.Document.Id, one));
        await ToldAsync(async () =>
        {
            using var lost = await admin.Http.LoseTransferAsync(bound.Document.Id, new LoseTransferRequest(StockOperationTestData.NewKey(), [one], "Kayboldu"));
            Assert.Equal(HttpStatusCode.OK, lost.StatusCode);
        });
    }

    /// <summary>T2-08, K10: an order made urgent moves up in the depot's lists, so the depot is told.</summary>
    [Fact]
    public async Task An_order_made_urgent_tells_the_sender()
    {
        var admin = await factory.AdministratorAsync();
        var (order, route, _) = await (await TransferRoute.CreateAsync(factory, admin.Http)).BoundAsync(stock: 6, quantity: 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        await listener.WaitForNewAsync(
            s => s.Topic == LiveTopic.Picking && s.DocumentId == route.Document.Id && s.TouchesBranch(route.Source.Branch.Id),
            async () =>
            {
                using var changed = await admin.Http.PutAsJsonAsync($"/api/orders/{order.Header.Id}", new UpdateOrderRequest(
                    StockOperationTestData.NewKey(), order.Header.Version, OrderPriority.Urgent, null, null), TestContext.Current.CancellationToken);
                Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
            });
    }

    /// <summary>R2-3, R2-2: an order that ends or opens again while a transfer is prepared for it tells the depot, whose screens say so.</summary>
    [Fact]
    public async Task An_order_delivered_or_opened_again_tells_the_sender()
    {
        var admin = await factory.AdministratorAsync();
        var start = await TransferRoute.CreateAsync(factory, admin.Http);
        var (order, route, product, _) = await start.DeliveredWithAnotherAsync(picked: true, deliver: false);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        async Task ToldAsync(Func<Task> write)
        {
            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            var before = listener.Received.Count;
            await write();
            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);

            // Merged with the order's own, which names no location, a signal is for every location and no document.
            var told = listener.Received.Skip(before).Where(s => s.DocumentId is not { } named || named == route.Document.Id).ToList();
            Assert.Contains(told, s => s.Topic == LiveTopic.Transfers && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesBranch(route.Target.Branch.Id));
            Assert.Contains(told, s => s.Topic == LiveTopic.Picking && Web.Ui.Live.LiveMatch.Concerns(s, route.Source.Branch.Id));
        }

        Guid delivery = default;
        await ToldAsync(async () => delivery = (await route.DeliveredAsync(order, product, 3)).Operation!.MovementId);
        await ToldAsync(() => route.Target.ReverseByApiAsync(delivery));

        // Cancelled, its goods at the shop go back to the shelf; undone, they lie there again and the depot reads its own part anew.
        (order, route, _) = await start.PickedOnBothSidesAsync();
        await route.CancelledAsync(order);
        var back = await route.PutBackAsync(order, (await route.OrderAsync(order)).Lines[0].ProductId, 3);
        await ToldAsync(() => route.Target.ReverseByApiAsync(back));
        Assert.True((await route.OrderAsync(order)).Header.IsOpen);
    }

    /// <summary>T2-08, K10: an order the counter opened for goods of the depot shows there by itself: the transfer, the list and what is left to sell.</summary>
    [Fact]
    public async Task An_order_opened_at_the_counter_tells_the_sender()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
        var before = listener.Received.Count;

        var opened = await route.Target.Admin.ReservedAsync(
            OrderTestData.Order(route.Target, customer.Id, new OperationLine(product, 3)) with { SourceBranchId = route.Source.Branch.Id });
        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);

        var told = listener.Received.Skip(before).ToList();
        Assert.Contains(told, s => s.Topic == LiveTopic.Transfers && s.DocumentId == opened.TransferId && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesBranch(route.Target.Branch.Id));
        Assert.Contains(told, s => s.Topic == LiveTopic.Picking && Web.Ui.Live.LiveMatch.Concerns(s, route.Source.Branch.Id));
        Assert.Contains(told, s => s.Topic == LiveTopic.Stock && Web.Ui.Live.LiveMatch.Concerns(s, route.Source.Branch.Id));
    }

    /// <summary>T2-09: what puts goods on "Rafa Geri Al" or takes them off it is told in a topic that page listens to, at the location where they lie.</summary>
    [Fact]
    public async Task What_changes_the_put_back_list_tells_its_location()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, shelves: "A-01");
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        async Task ToldAsync(Func<Task> write, decimal waiting)
        {
            var before = listener.Received.Count;
            await write();
            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            Assert.Contains(listener.Received.Skip(before), s =>
                s.Topic is LiveTopic.Reservations or LiveTopic.Transfers or LiveTopic.Stock or LiveTopic.Picking && Web.Ui.Live.LiveMatch.Concerns(s, world.Branch.Id));
            Assert.Equal(waiting, (await world.Admin.ReservationAsync(order)).Unwanted(product).PutBack);
        }

        await ToldAsync(() => world.QuantitySetAsync(order, product, 3), 2);
        await ToldAsync(() => world.CancelledAsync(order), 5);
        await ToldAsync(async () => await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(
            StockOperationTestData.NewKey(), [new ReturnLine(product, 4, world.Bin("A-01").Id)]) { OnlyUnwanted = true }), 1);
    }

    /// <summary>T2-08, K7: a cancelled or lowered order tells the depot, and a depot that cancels tells the order's location.</summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("lower")]
    [InlineData("depot")]
    public async Task Giving_up_an_orders_goods_tells_the_other_side(string by)
    {
        var admin = await factory.AdministratorAsync();
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory, admin.Http)).BoundAsync(stock: 6, quantity: 5);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);

        switch (by)
        {
            case "cancel":
                await route.CancelledAsync(order);
                break;
            case "lower":
                await route.ChangedAsync(order, product, 4);
                break;
            default:
                using (var cancelled = await admin.Http.CancelTransferAsync(route.Document.Id, "Depoda yok"))
                {
                    Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
                }

                break;
        }

        // Signals of one topic sent close together are joined, and then name no document: every screen of that topic reads.
        static bool Names(LiveSignal signal, Guid id) => signal.DocumentId is not { } named || named == id;

        await listener.WaitForAsync(s => s.Topic == LiveTopic.Picking && Names(s, route.Document.Id) && s.TouchesBranch(route.Source.Branch.Id));
        await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
        var signals = listener.Received;
        foreach (var branch in new[] { route.Source.Branch.Id, route.Target.Branch.Id })
        {
            Assert.Contains(signals, s => s.Topic == LiveTopic.Transfers && Names(s, route.Document.Id) && s.TouchesBranch(branch) && s.TouchesProduct(product));
            Assert.Contains(signals, s => s.Topic == LiveTopic.Reservations && Names(s, order.Header.Id) && s.TouchesBranch(branch) && s.TouchesProduct(product));
        }

        Assert.Contains(signals, s => s.Topic == LiveTopic.Stock && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesProduct(product));
    }

    /// <summary>K12, K13: the vehicle's departure tells both ends and closes the list for whoever watches it; so does each arrival.</summary>
    [Fact]
    public async Task The_vehicle_leaving_and_the_goods_arriving_tell_both_locations()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var http = admin.Http;
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 5))).Header.Id;
        var list = await http.TransferListOpenedAsync(id);
        await http.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 4));
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        Func<LiveSignal, bool> both(LiveTopic topic) => s => s.Topic == topic
            && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesBranch(route.Target.Branch.Id) && s.TouchesProduct(product.Id);
        Func<LiveSignal, bool> picking = s => s.Topic == LiveTopic.Picking && s.DocumentId == id && s.BranchIds.SequenceEqual([route.Source.Branch.Id]);

        await listener.WaitForNewAsync(both(LiveTopic.Transfers), () => listener.WaitForNewAsync(picking, () => http.DispatchedAsync(id)));
        var taken = new TransferGoodsLine(product.Id, (await http.TransferAsync(id)).Goods[0].ConditionId, 1);
        await listener.WaitForNewAsync(both(LiveTopic.Transfers), () => listener.WaitForNewAsync(both(LiveTopic.Stock), () => http.TakenOverAsync(id, taken)));
        await listener.WaitForNewAsync(both(LiveTopic.Transfers), () => http.TakenOverAsync(id));
    }

    /// <summary>
    /// K17-K19: goods sent on from Gelenler, what is decided on missing goods, and a surplus report with its answer tell both ends;
    /// each of them refused tells nobody.
    /// </summary>
    [Fact]
    public async Task Sending_on_deciding_and_reporting_tell_both_locations_and_refused_nobody()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var (http, world, product) = (admin.Http, route.Source, (await route.Source.BearingAsync()).Id);
        await world.ReceiveIntoIncomingAsync(product, 10);
        await world.ReceiveAsync(product, "A-01", 10);
        await world.WriteOrderAsync(product, 20, 20);
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        static string NewKey() => StockOperationTestData.NewKey();

        var form = new SendIncomingRequest(NewKey(), world.Branch.Id, route.Target.Branch.Id, [new(product, 5)]);
        var id = Guid.Empty;
        await StepAsync(true, () => http.SendIncomingAsync(form), async () =>
        {
            var response = await http.SendIncomingAsync(form with { OverrideAllocation = true });
            id = (await PickingTestData.ReadAsync<TransferOperationResult>(response)).Transfer.Header.Id;
            return response;
        });
        var condition = (await http.DispatchedAsync(id)).Transfer.Goods[0].ConditionId;
        await StepAsync(true,
            () => http.LoseTransferAsync(id, new LoseTransferRequest(NewKey(), [new(product, condition, 99)], "Yok")),
            () => http.LoseTransferAsync(id, new LoseTransferRequest(NewKey(), [new(product, condition, 1)], "Yok")));
        await StepAsync(true,
            () => http.KeepTransferAsync(id, new KeepTransferRequest(NewKey(), [new(product, condition, 99, world.Bin("A-02").Id)], "Kaldı")),
            () => http.KeepTransferAsync(id, new KeepTransferRequest(NewKey(), [new(product, condition, 1, world.Bin("A-02").Id)], "Kaldı")));

        async Task<Guid> ReportedAsync()
        {
            await StepAsync(false,
                () => http.ReportSurplusAsync(id, new ReportSurplusRequest(NewKey(), product, 0)), () => http.ReportSurplusAsync(id, new ReportSurplusRequest(NewKey(), product, 1)));
            return (await http.TransferAsync(id)).Surpluses.Single(s => s.State == TransferSurplusState.Open).Id;
        }

        var added = await ReportedAsync();
        await StepAsync(true,
            () => http.AddSurplusAsync(id, added, new AddSurplusRequest(NewKey(), world.Area(BinKind.Damaged).Id)), () => http.AddSurplusAsync(id, added, new AddSurplusRequest(NewKey())));
        var rejected = await ReportedAsync();
        await StepAsync(false, () => http.RejectSurplusAsync(id, rejected, null), () => http.RejectSurplusAsync(id, rejected, "Bizim değil"));

        // Whatever a step writes, its signals name this transfer and touch both ends; one that moves goods tells the stock's screens too.
        async Task StepAsync(bool moves, Func<Task<HttpResponseMessage>> refusedAsync, Func<Task<HttpResponseMessage>> writtenAsync)
        {
            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            var before = listener.Received.Count;
            using (var refused = await refusedAsync())
            {
                Assert.True(refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict, refused.StatusCode.ToString());
            }

            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            Assert.Equal(before, listener.Received.Count);

            using (var written = await writtenAsync())
            {
                Assert.True(written.IsSuccessStatusCode, written.StatusCode.ToString());
            }

            await Task.Delay(LiveListener.Quiet, TestContext.Current.CancellationToken);
            var told = listener.Received.Skip(before).ToList();
            var transfer = Assert.Single(told, s => s.Topic == LiveTopic.Transfers);
            Assert.Equal((id, false), (transfer.DocumentId!.Value, transfer.Wide));
            Assert.Equal([product], transfer.ProductIds);
            Assert.Equal(new[] { world.Branch.Id, route.Target.Branch.Id }.Order(), transfer.BranchIds.Order());
            Assert.Equal(moves, told.Any(s => s.Topic == LiveTopic.Stock && s.TouchesBranch(world.Branch.Id) && s.TouchesProduct(product)));
        }
    }

    /// <summary>K10, K11: what changes the goods in Gidecekler tells both ends of the transfer, and whoever watches the pick list.</summary>
    [Fact]
    public async Task Picking_undoing_it_and_a_return_name_the_transfer_and_cancelling_its_list_too()
    {
        var admin = await factory.AdministratorAsync();
        var route = await TransferRoute.CreateAsync(factory, admin.Http);
        var (http, shelf) = (admin.Http, route.Source.Bin("A-01").Id);
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        var id = (await route.OpenedAsync(new TransferProduct(product.Id, 4))).Header.Id;
        await using var listener = await LiveListener.ConnectAsync(factory, admin);
        Func<LiveSignal, bool> transfer = s => s.Topic == LiveTopic.Transfers && s.DocumentId == id
            && s.TouchesBranch(route.Source.Branch.Id) && s.TouchesBranch(route.Target.Branch.Id);
        Func<LiveSignal, bool> picking(Guid? document) => s => s.Topic == LiveTopic.Picking && (document is null || s.DocumentId == document) && s.TouchesBranch(route.Source.Branch.Id);

        // The transfer's page offers the list, or names the open one: opening and closing it change the transfer as well.
        PickListDetail list = null!;
        async Task OpenListAsync() => list = await http.TransferListOpenedAsync(id);
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(list?.Header.Id), OpenListAsync));
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(list.Header.Id), async () =>
        {
            using var closed = await http.PostAsJsonAsync($"/api/picking/{list.Header.Id}/close", new ClosePickListRequest("Sonra"), TestContext.Current.CancellationToken);
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }));
        await OpenListAsync();

        PickResult? picked = null;
        async Task PickAsync(decimal quantity) => picked = await http.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, shelf, quantity));
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(list.Header.Id), () => PickAsync(4)));
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(id), () => route.Source.ReverseByApiAsync(picked!.Operation.MovementId)));
        await PickAsync(1);
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(id), async () =>
        {
            using var returned = await http.ReturnTransferAsync(id, new ReturnTransferRequest(StockOperationTestData.NewKey(), [new TransferReturnLine(product.Id, 1, shelf)]));
            Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        }));
        await listener.WaitForNewAsync(transfer, () => listener.WaitForNewAsync(picking(id), async () =>
        {
            using var cancelled = await http.CancelTransferAsync(id, "Vazgeçildi");
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }));
        Assert.DoesNotContain(listener.Received, s => s.Topic == LiveTopic.Reservations);
    }
}
