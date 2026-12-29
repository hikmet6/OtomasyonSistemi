using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The customer gives up, wants less, or the depot cannot send (T2-08, K7): only what is not picked is freed, picked and
/// travelling goods stay where they are until somebody puts them away, and no transfer or allocation is left that nobody can end.
/// </summary>
public sealed class OrderFetchUnhappyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> BoundAsync(decimal stock, decimal quantity) =>
        await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock, quantity);

    /// <summary>The transfer's state, why it was cancelled and what its lines still have allocated.</summary>
    private static async Task<(TransferStatus Status, string? Reason, decimal Allocated)> StateAsync(TransferRoute route) =>
        await route.Source.InventoryAsync(async db =>
        {
            var transfer = await db.Transfers.AsNoTracking().SingleAsync(t => t.Id == route.Document.Id, Ct);
            return (transfer.Status, transfer.CancelReason, await db.TransferLines.Where(l => l.TransferId == transfer.Id).SumAsync(l => l.AllocatedQuantity, Ct));
        });

    private static Task<bool> IsListOpenAsync(TransferRoute route, Guid listId) =>
        route.Source.InventoryAsync(db => db.PickLists.AnyAsync(l => l.Id == listId && l.ClosedAt == null, Ct));

    /// <summary>Why the order waits again, the newest entry first: how much, and the note.</summary>
    private static List<(decimal? Quantity, string? Note)> Released(OrderDetail order) =>
        [.. order.History.Where(h => h.Kind == OrderEventKind.RequestReleased).Select(h => (h.Quantity, h.Note))];

    private static string ComingRefusal(int coming) =>
        $"Geri alınamıyor: siparişe bu üründen {coming} başka lokasyondan geliyor. Siparişe daha fazla mal gerekiyorsa miktarını yeniden artırın; gerekmiyorsa önce o isteği geri çekin ya da malın gelmesini bekleyin.";

    /// <summary>With and without goods of the order in the shop's Gidecekler: they stay there, and the order goes on until they are back.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Cancel_before_picking_closes_the_transfer(bool held)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (product, here) = ((await route.Source.BearingAsync()).Id, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(here, "B-01", 2);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 3), (here, 2)), (product, 3));
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        if (held)
        {
            var own = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
            await route.Target.Admin.PickedAsync(own.Header.Id, new PickLineRequest(own.Lines[0].Id, route.Target.Bin("B-01").Id, 2));
        }

        order = await route.CancelledAsync(order);

        Assert.Equal((TransferStatus.Cancelled, "Sipariş iptal edildi", 0m), await StateAsync(route));
        Assert.False(await IsListOpenAsync(route, list.Header.Id));
        Assert.Equal([(3m, $"{order.Fetches[0].Code} · Geri çekildi")], Released(order));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal((0m, held ? 0m : 2m), await route.AssertAllocationsAsync(here));
        if (held)
        {
            Assert.Null((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);
            await route.PutBackAsync(order, here, 2);
            Assert.Equal((0m, 2m), await route.AssertAllocationsAsync(here));
        }

        Assert.Equal(1, await route.Source.InventoryAsync(db => db.StockMovementLines.CountAsync(l => l.ProductId == product, Ct)));
        Assert.NotNull((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);
    }

    /// <summary>Picked goods stay in Gidecekler until the depot puts them back; the last of them closes the transfer, whichever way they went back.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_picking_nothing_leaves_and_the_return_closes_it(bool undone)
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 5);
        var first = await route.Source.PostedAsync(route.Picking(product, 1));
        var second = await route.Source.PostedAsync(route.Picking(product, 2));
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);

        order = await route.CancelledAsync(order);

        // The two that were not picked are free at once; the three are nobody else's yet.
        Assert.Equal((TransferStatus.Preparing, null, 0m), await StateAsync(route));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal([(2m, $"{order.Fetches[0].Code} · Geri çekildi")], Released(order));
        Assert.False(await IsListOpenAsync(route, list.Header.Id));
        Assert.False((await route.Source.PostAsync(route.Picking(product, 1))).Succeeded);
        using (var refused = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, (await route.ReadAsync()).Departure()))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(TransferService.OrderCancelledMessage, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString());
        }

        async Task PutBackAsync(PostedMovement picked, decimal quantity)
        {
            if (undone)
            {
                Assert.True((await route.Source.ReverseAsync(picked.MovementId, "Müşteri vazgeçti")).Succeeded);
                return;
            }

            using var response = await route.Source.Admin.ReturnTransferAsync(
                route.Document.Id, new ReturnTransferRequest(Key, [new TransferReturnLine(product, quantity, route.Source.Bin("A-01").Id)]));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        await PutBackAsync(first, 1);
        Assert.Equal((TransferStatus.Preparing, null, 0m), await StateAsync(route));
        await PutBackAsync(second, 2);

        Assert.Equal((TransferStatus.Cancelled, "Sipariş iptal edildi", 0m), await StateAsync(route));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal(0m, await route.AtSourceAsync(product, BinKind.Outgoing));
    }

    [Fact]
    public async Task On_the_way_it_lands_in_Gelenler()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 3);

        await route.CancelledAsync(order);

        Assert.Equal((TransferStatus.OnTheWay, null, 0m), await StateAsync(route));
        Assert.Equal((2m, 0m), await route.AssertAllocationsAsync(product));
        var taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);
        Assert.Empty(taken.ForOrder);
        Assert.Equal((0m, 3m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((2m, 3m), await route.AssertAllocationsAsync(product));
        Assert.Equal(TransferStatus.Received, (await StateAsync(route)).Status);
    }

    /// <summary>What came lies in the shop's Gidecekler until it is put back, on a shelf or in Gelenler; a part still on the way goes to Gelenler.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_arrival_it_goes_back_to_a_shelf(bool shelf)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, new TransferGoodsLine(product, (await route.ReadAsync()).Goods[0].ConditionId, 3));

        order = await route.CancelledAsync(order);
        Assert.Equal((3m, 3m, 0m), order.Unwanted(product));
        Assert.Equal(3m, await route.AtShopAsync(product, BinKind.Outgoing));
        await route.PutBackAsync(order, product, 3, incoming: !shelf);

        Assert.Equal(
            shelf ? (0m, 3m, 0m) : (0m, 0m, 3m),
            (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Shelf), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((0m, 3m), await route.AssertAllocationsAsync(product));
        Assert.Equal((TransferStatus.OnTheWay, null, 0m), await StateAsync(route));
        Assert.Empty((await route.Target.Admin.TakenOverAsync(route.Document.Id)).ForOrder);
        Assert.Equal((0m, 5m), await route.AssertAllocationsAsync(product));
        Assert.NotNull((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);
    }

    /// <summary>
    /// Less is wanted: first what waits is given up, then what the shop's shelf has allocated, then what is not picked at the
    /// depots, the newest transfer first. What is picked comes all the same. A transfer with nothing left to bring is closed.
    /// </summary>
    [Fact]
    public async Task Lowering_releases_only_unpicked()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var other = route with { Source = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "A-01") };
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await other.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        var order = await route.Target.OrderedAsync((product, 10));
        (order, route) = await route.FetchedAsync(order, (product, 3));
        await route.Source.PostedAsync(route.Picking(product, 1));
        (order, other) = await other.FetchedAsync(await route.OrderAsync(order), (product, 4));
        var list = await other.Source.Admin.TransferListOpenedAsync(other.Document.Id);

        async Task LoweredAsync(decimal quantity, decimal shop, decimal older, decimal newer, decimal waiting = 0)
        {
            order = await route.ChangedAsync(order, product, quantity);
            Assert.Equal((shop, waiting, older, newer), (
                order.State().Allocated, order.State().Waiting, (await StateAsync(route)).Allocated, (await StateAsync(other)).Allocated));
            Assert.Equal((9m - older, 2m - shop), await route.AssertAllocationsAsync(product));
            Assert.Equal(10m - newer, (await other.AssertAllocationsAsync(product)).Source);
        }

        Assert.Equal(1m, order.State().Waiting);
        await LoweredAsync(9, shop: 2, older: 2, newer: 4);
        await LoweredAsync(8, shop: 1, older: 2, newer: 4);
        await LoweredAsync(5, shop: 0, older: 2, newer: 2);
        Assert.Equal([(2m, $"{(await other.ReadAsync()).Header.Code} · Geri çekildi")], Released(order));
        Assert.Equal(TransferStatus.Preparing, (await StateAsync(other)).Status);
        await LoweredAsync(2, shop: 0, older: 1, newer: 0);
        Assert.Equal((TransferStatus.Cancelled, "Sipariş azaltıldı", 0m), await StateAsync(other));
        Assert.False(await IsListOpenAsync(other, list.Header.Id));
        await LoweredAsync(1, shop: 0, older: 0, newer: 0);

        // The picked one is still to come, and it is all the order wants.
        Assert.Equal((TransferStatus.Preparing, null, 0m), await StateAsync(route));
        Assert.Equal((1m, 0m), order.Fetching());
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        Assert.Equal([new OrderQuantity(product, 1)], (await route.Target.Admin.TakenOverAsync(route.Document.Id)).ForOrder);
        Assert.Equal((9m, 2m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Goods at the shop above the lower quantity stay there; what the depot frees is part of the lowering.</summary>
    [Fact]
    public async Task Lowering_below_the_goods_at_the_shop_frees_the_depot_too()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 3));
        var own = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(own.Header.Id, new PickLineRequest(own.Lines[0].Id, route.Target.Bin("B-01").Id, 2));

        order = await route.ChangedAsync(order, product, 1);

        Assert.Equal(((1m, 0m, 2m, 0m, 0m, 0m), (2m, 1m, 1m)), (order.State(), order.Unwanted(product)));
        Assert.Equal((TransferStatus.Cancelled, "Sipariş azaltıldı", 0m), await StateAsync(route));
        await route.PutBackAsync(order, product, 1);
        Assert.Equal((10m, 1m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>An order lowered to less than is picked: put back, nobody wants the goods, and the transfer they were all of is closed with them.</summary>
    [Fact]
    public async Task Goods_nobody_wants_any_more_close_their_transfer_when_they_go_back()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (product, other) = ((await route.Source.BearingAsync()).Id, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(product, "A-01", 10);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 3), (other, 1)), (product, 3));
        await route.Source.PostedAsync(route.Picking(product, 3));
        order = await route.ChangedAsync(order, product, 0);
        Assert.Equal(TransferStatus.Preparing, (await StateAsync(route)).Status);

        await route.Source.PostedAsync(route.Return(product, 3));

        Assert.Equal((TransferStatus.Cancelled, "Sipariş azaltıldı", 0m), await StateAsync(route));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Null((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);
    }

    /// <summary>The depot cannot send: it cancels with a reason, once nothing is picked, and the order waits again.</summary>
    [Fact]
    public async Task A_cancelled_transfer_leaves_the_order_waiting()
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 1));
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        using (var refused = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok"))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.Equal(TransferService.ReturnFirstMessage, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString());
        }

        Assert.Equal((TransferStatus.Preparing, null, 2m), await StateAsync(route));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        await route.Source.PostedAsync(route.Return(product, 1));
        var version = (await route.OrderAsync(order)).Header.Version;

        // Sent twice, as a lost answer makes it: written once.
        for (var i = 0; i < 2; i++)
        {
            using var cancelled = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok");
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        Assert.Equal((TransferStatus.Cancelled, "Depoda yok", 0m), await StateAsync(route));
        Assert.False(await IsListOpenAsync(route, list.Header.Id));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
        order = await route.OrderAsync(order);
        Assert.Equal((0m, 3m), order.Fetching());
        Assert.Equal([(3m, $"{order.Fetches[0].Code} · Depo iptal etti")], Released(order));
        Assert.NotEqual(version, order.Header.Version);

        // The order asks again, from the same place or another.
        await route.FetchedAsync(order, (product, 3));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Goods that came with a transfer are the order's like picked ones: a delivery of them undone, and what it had, count them.</summary>
    [Fact]
    public async Task A_delivery_of_fetched_goods_is_undone_and_they_go_back()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 3);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        var delivered = (await route.DeliveredAsync(order, product, 3)).Operation!;

        Assert.True((await route.Target.ReverseAsync(delivered.MovementId, "Müşteri almadı")).Succeeded);

        order = await route.OrderAsync(order);
        Assert.Equal((3m, 0m, 3m, 0m, 0m, 0m), order.State());
        Assert.Null((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);

        // One goes back after a lower quantity; undone, it is there again and the order wants two.
        await route.ChangedAsync(order, product, 2);
        var back = await route.PutBackAsync(order, product, 1);
        Assert.Equal((2m, 1m), ((await route.OrderAsync(order)).State().Held, (await route.AssertAllocationsAsync(product)).Target));
        Assert.True((await route.Target.ReverseAsync(back, "Yanlış")).Succeeded);
        order = await route.OrderAsync(order);
        Assert.Equal(((2m, 0m, 3m, 0m, 0m, 0m), (3m, 1m, 2m)), (order.State(), order.Unwanted(product)));

        await route.CancelledAsync(order);
        await route.PutBackAsync(order, product, 3);
        Assert.Equal((0m, 3m), (await route.AtShopAsync(product, BinKind.Outgoing), (await route.AssertAllocationsAsync(product)).Target));
    }

    /// <summary>
    /// "Rafa geri al" undone would take the goods from the shelf for the order again. Since then the order asked the depot for
    /// them: undone too, it would have them twice, close, and leave the transfer to nobody.
    /// </summary>
    [Fact]
    public async Task A_put_back_is_not_undone_while_the_same_goods_are_coming()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 3);
        await route.Target.ReceiveAsync(product, "B-01", 3);
        var order = await route.Target.OrderedAsync((product, 3));
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, 3));
        var back = await route.Target.Admin.ActedAsync(order.Header.Id, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, route.Target.Bin("B-01").Id)]));
        var sale = await route.Target.PostedAsync(
            new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 3, route.Target.Bin("B-01").Id)], OverrideAllocation: true),
            route.Target.Actor with { MayOverrideAllocation = true });
        (_, route) = await route.FetchedAsync(await route.OrderAsync(order), (product, 3));
        await route.Target.ReverseByApiAsync(sale.MovementId);

        var refused = await route.Target.ReverseAsync(back.Operation!.MovementId, "Yanlış");

        Assert.Equal(
            (PostingFailureCode.Conflict, ComingRefusal(3)),
            (refused.Failure!.Code, refused.Failure.Message));
        order = await route.OrderAsync(order);
        Assert.Equal((0m, 3m, 0m), (order.State().Held, order.Fetching().Coming, order.State().Waiting));
        Assert.Equal((0m, 3m), await route.AssertAllocationsAsync(product));

        // As the refusal says: without the request it may be undone.
        await route.WithdrawnAsync(order.Header.Id, route.Document.Id);
        Assert.True((await route.Target.ReverseAsync(back.Operation.MovementId, "Yanlış")).Succeeded);
        Assert.Equal((3m, 0m, 3m, 0m, 0m, 0m), (await route.OrderAsync(order)).State());
        Assert.Equal((3m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// An order can be delivered in full while another of its transfers still waits at the depot, when more turned up in the first
    /// one's vehicle. The depot ends it in every way it ends one: it cancels, puts the goods back, or sends them, and then they are
    /// anybody's at the shop.
    /// </summary>
    [Theory]
    [InlineData("cancel")]
    [InlineData("return")]
    [InlineData("send")]
    public async Task The_depot_ends_a_transfer_of_a_delivered_order(string way)
    {
        var (order, route, product, _) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked: way != "cancel");

        switch (way)
        {
            case "cancel":
                using (var cancelled = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Gerek kalmadı"))
                {
                    Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
                }

                break;
            case "return":
                await route.Source.PostedAsync(route.Return(product, 1));
                break;
            default:
                await route.Source.Admin.DispatchedAsync(route.Document.Id);
                Assert.Empty((await route.Target.Admin.TakenOverAsync(route.Document.Id)).ForOrder);
                break;
        }

        Assert.Equal((way == "send" ? TransferStatus.Received : TransferStatus.Cancelled, 0m), ((await StateAsync(route)).Status, (await StateAsync(route)).Allocated));
        Assert.Equal(way == "return" ? "Sipariş teslim edildi" : way == "cancel" ? "Gerek kalmadı" : null, (await StateAsync(route)).Reason);
        order = await route.OrderAsync(order);
        Assert.Equal((false, 3m, 0m), (order.Header.IsOpen, order.State().Delivered, order.Fetching().Coming));
        Assert.Equal(way == "send" ? (1m, 1m) : (2m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>R2-2: the shop gives the request of a delivered order up as well, while nothing of it is picked; the order stays delivered.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_shop_gives_up_the_request_of_a_delivered_order(bool picked)
    {
        var (order, route, product, _) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked);
        var form = new WithdrawFetchRequest(Key, order.Header.Version);

        // Twice, as a lost answer makes it.
        for (var i = 0; i < 2; i++)
        {
            using var response = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, form);
            Assert.Equal(picked ? HttpStatusCode.Conflict : HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal((picked ? TransferStatus.Preparing : TransferStatus.Cancelled, 0m), ((await StateAsync(route)).Status, (await StateAsync(route)).Allocated));
        order = await route.OrderAsync(order);
        Assert.Equal((false, 3m, 0m), (order.Header.IsOpen, order.State().Delivered, order.State().Waiting));
        Assert.Equal((picked ? 1m : 2m, 0m), await route.AssertAllocationsAsync(product)); // The other of the two left there is picked, or free again.
        Assert.Equal(picked ? [] : [(1m, $"{(await route.ReadAsync()).Header.Code} · Geri çekildi")], Released(order));
    }

    /// <summary>A cancelled order has nothing left to give up: what is still there is picked, and the depot puts it back.</summary>
    [Fact]
    public async Task A_cancelled_order_gives_no_request_up()
    {
        var (order, route, product) = await BoundAsync(stock: 5, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        order = await route.CancelledAsync(order);

        using var response = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, new(Key, order.Header.Version));

        Assert.Equal(("reservation", "Bu sipariş kapandı."), await StockOperationTestData.FieldErrorAsync(response));
    }

    /// <summary>R2-4: goods put back after a lowering are not brought back while others are coming, but the quantity can always be raised again.</summary>
    [Fact]
    public async Task An_undone_lowering_is_refused_with_the_way_that_is_open()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).PickedOnBothSidesAsync();
        await route.ChangedAsync(order, product, 2);
        var back = await route.PutBackAsync(order, product, 1);

        var refused = await route.Target.ReverseAsync(back, "Yanlış");

        Assert.Equal(
            (PostingFailureCode.Conflict, ComingRefusal(2)),
            (refused.Failure!.Code, refused.Failure.Message));

        order = await route.ChangedAsync(order, product, 5);
        Assert.Equal((5m, 1m, 2m, 2m, 0m), (order.State().Quantity, order.State().Allocated, order.State().Held, order.Fetching().Coming, order.State().Waiting));
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>
    /// The same for a cancelled order, whose quantity nobody changes any more.
    /// </summary>
    [Fact]
    public async Task An_undone_return_of_a_cancelled_order_is_refused_with_the_way_that_is_open()
    {
        var (order, route, product, _) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked: true, deliver: false);
        await route.CancelledAsync(order);
        var back = await route.PutBackAsync(order, product, 3);

        var refused = await route.Target.ReverseAsync(back, "Yanlış");

        Assert.Equal(
            (PostingFailureCode.Conflict, "Geri alınamıyor: iptal edilen siparişin bu üründen 1 malı başka lokasyonda bekliyor ya da yolda. Önce o mal orada rafa geri alınmalı; müşteri malı yeniden istiyorsa yeni sipariş açın."),
            (refused.Failure!.Code, refused.Failure.Message));
        await route.Source.PostedAsync(route.Return(product, 1));
        Assert.True((await route.Target.ReverseAsync(back, "Yanlış")).Succeeded);
        order = await route.OrderAsync(order);
        Assert.Equal((true, true, (3m, 3m, 0m)), (order.Header.IsOpen, order.Header.CancelledAt is not null, order.Unwanted(product)));
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>
    /// R2-5: a transfer closes when its last goods go back and nobody waits for them, and it names why: the order got them another
    /// way, or was lowered.
    /// </summary>
    [Theory]
    [InlineData(false, "Siparişin beklediği mal başka yerden karşılandı")]
    [InlineData(true, "Sipariş azaltıldı")]
    public async Task A_transfer_nobody_waits_for_says_why_it_was_closed(bool lowered, string reason)
    {
        // All three of the order lie at the shop, more of them than its first transfer was asked for: the second one's piece is over.
        var (order, route, product, _) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked: true, deliver: false);
        if (lowered)
        {
            await route.ChangedAsync(order, product, 2);
            await route.PutBackAsync(order, product, 1);
        }

        await route.Source.PostedAsync(route.Return(product, 1));

        Assert.Equal((TransferStatus.Cancelled, reason, 0m), await StateAsync(route));
        Assert.True((await route.OrderAsync(order)).Header.IsOpen);
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>
    /// R2-5: a count found none of what was set aside. The transfer stays, for the goods may turn up, and asked for a list it says
    /// what may be done instead of naming goods in Gidecekler that are not there.
    /// </summary>
    [Theory]
    [InlineData(0, "Bu transfer için ayrılmış mal kalmadı; toplanacak bir şey yok. Depo transferi iptal edebilir ya da mağaza isteği geri çekebilir.")]
    [InlineData(1, "Bu transfer için ayrılmış mal kalmadı; toplanacak bir şey yok. Gidecekler'deki malı gönderin ya da rafa geri alın.")]
    [InlineData(3, "Bu transferin istediği malın hepsi Gidecekler'de; toplanacak mal yok.")]
    public async Task A_transfer_a_count_emptied_says_what_may_be_done(int picked, string said)
    {
        var (order, route, product) = await BoundAsync(stock: 3, quantity: 3);
        if (picked > 0)
        {
            await route.Source.PostedAsync(route.Picking(product, picked));
        }

        if (picked < 3)
        {
            await route.Source.CountedAndApprovedAsync("A-01");
        }

        using var refused = await route.Source.Admin.OpenTransferListAsync(route.Document.Id);

        Assert.Equal(("transferId", said), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal((TransferStatus.Preparing, null, 0m), await StateAsync(route));
        if (picked == 0)
        {
            await route.WithdrawnAsync(order.Header.Id, route.Document.Id);
            Assert.Equal(TransferStatus.Cancelled, (await StateAsync(route)).Status);
        }
    }

    /// <summary>
    /// Goods that go back to the shop's shelf are allocated to the order again only as far as it wants them and nothing else is
    /// coming for it; to a cancelled order nothing is.
    /// </summary>
    [Fact]
    public async Task Goods_put_back_at_the_shop_are_not_allocated_beyond_what_is_wanted()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, new TransferGoodsLine(product, (await route.ReadAsync()).Goods[0].ConditionId, 3));
        await route.ChangedAsync(order, product, 3);

        // Three wanted, three here and two coming: of the three put back one is still to be given from the shelf.
        await route.Target.Admin.ActedAsync(order.Header.Id, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, route.Target.Bin("B-01").Id)]));

        order = await route.OrderAsync(order);
        Assert.Equal((1m, 2m, 0m), (order.State().Allocated, order.Fetching().Coming, order.State().Waiting));
        Assert.Equal((0m, 2m), await route.AssertAllocationsAsync(product));

        await route.CancelledAsync(order);
        Assert.Equal((0m, 3m), await route.AssertAllocationsAsync(product));
    }
}
