using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K1-K3: what the engine does with a transfer's goods. They wait in the sender's Gidecekler, lie in the sender's
/// Yoldaki once the vehicle left, and only their arrival is a movement at two locations.
/// </summary>
public sealed class TransferEngineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<TransferRoute> RouteAsync() => await TransferRoute.CreateAsync(factory);

    [Fact]
    public async Task Goods_leave_the_sender_for_Yoldaki_and_reach_Gelenler_of_the_receiver_with_their_batch()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 1, 5), route.Source.Boxed);
        await route.Source.ReceiveAsync(product.Id, "A-01", 4, new DateOnly(2026, 2, 5), route.Source.Open);
        var before = (await route.Source.QuantsAsync(product.Id)).Select(q => q.BatchId).ToHashSet();

        await route.PickedAsync(product.Id, 7);
        var sent = await route.SentAsync(product.Id, 7);
        Assert.Equal((0m, 0m, 7m), (await route.AtSourceAsync(product.Id, BinKind.Shelf), await route.AtSourceAsync(product.Id, BinKind.Outgoing), await route.AtSourceAsync(product.Id, BinKind.InTransit)));
        var received = await route.ReceivedAsync(product.Id, 5);

        Assert.Equal((2m, 5m), (await route.AtSourceAsync(product.Id, BinKind.InTransit), await route.AtTargetAsync(product.Id)));
        var (dispatch, receipt) = (await route.Source.MovementAsync(sent.MovementId), await route.Source.MovementAsync(received.MovementId));
        Assert.Equal((route.Source.Branch.Id, (Guid?)null), (dispatch.BranchId, dispatch.ToBranchId));
        Assert.Equal((route.Source.Branch.Id, (Guid?)route.Target.Branch.Id, route.Document), (receipt.BranchId, receipt.ToBranchId, new DocumentRef(receipt.DocumentKind, receipt.DocumentId)));
        var arrived = (await route.Source.QuantsAsync(product.Id)).Where(q => q.BranchId == route.Target.Branch.Id && q.Quantity > 0).ToList();
        Assert.Equal((2, true), (arrived.Count, arrived.All(q => before.Contains(q.BatchId) && q.DocumentKind == DocumentKind.None && q.BinKind == BinKind.Incoming)));
        Assert.Equal(new[] { route.Source.Boxed, route.Source.Open }.Order(), arrived.Select(q => q.ConditionId).Order());
        Assert.Equal(7m, (await route.Source.QuantsAsync(product.Id)).Sum(q => q.Quantity));
        await route.Source.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Goods_are_taken_over_at_one_other_location_and_from_one()
    {
        var route = await RouteAsync();
        var third = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01");
        var product = await route.Source.BearingAsync();
        await route.OnTheWayAsync(product.Id, 4);
        PostingLine To(StockWorld world) => route.Arrival(product.Id, 1) with { To = new StockTarget(world.Area(BinKind.Incoming).Id) };
        async Task<(string?, string)> RefusedAsync(params PostingLine[] lines)
        {
            var failure = (await route.Source.PostAsync(new PostingRequest(MovementKind.TransferReceipt, lines, Document: route.Document))).Failure!;
            Assert.Equal(PostingFailureCode.Invalid, failure.Code);
            return (failure.Field, failure.Message);
        }

        Assert.Equal(("lines[0].to", MovementRules.SameBranchMessage), await RefusedAsync(To(route.Source)));
        Assert.Equal(("lines[1].to", MovementRules.OneRouteMessage), await RefusedAsync(To(route.Target), To(third)));
        Assert.Equal(("lines[1].from", MovementRules.OneRouteMessage), await RefusedAsync(
            To(route.Target), To(route.Target) with { From = new StockSource(third.Branch.Id, Document: route.Document) }));

        // Every other kind still stays at one location, the vehicle that left too.
        await route.PickedAsync(product.Id, 1, receive: true);
        var elsewhere = await route.Source.PostAsync(new PostingRequest(MovementKind.TransferDispatch,
            [route.Departure(product.Id, 1) with { To = new StockTarget(route.Target.Area(BinKind.InTransit).Id, Document: route.Document) }], Document: route.Document));
        Assert.Equal(("lines[0].to", MovementRules.CrossBranchMessage), (elsewhere.Failure!.Field, elsewhere.Failure.Message));
        Assert.Equal((4m, 0m), (await route.AtSourceAsync(product.Id, BinKind.InTransit), await route.AtTargetAsync(product.Id)));
    }

    [Fact]
    public async Task Whoever_works_at_the_receiving_location_takes_the_goods_over_and_the_sender_sends_them()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.PickedAsync(product.Id, 4, receive: true);
        var (sender, receiver, watcher) = (await ActorAsync(route.Source), await ActorAsync(route.Target), await ActorAsync(route.Target, BranchAccessLevel.View));

        async Task<PostingFailureCode?> TryAsync(PostingRequest request, PostingActor actor) => (await route.Source.PostAsync(request, actor)).Failure?.Code;
        Assert.Equal(PostingFailureCode.Forbidden, await TryAsync(route.Dispatch(product.Id, 4), receiver));
        Assert.Null(await TryAsync(route.Dispatch(product.Id, 4), sender));
        Assert.Equal(PostingFailureCode.Forbidden, await TryAsync(route.Receipt(product.Id, 1), sender));
        Assert.Equal(PostingFailureCode.Forbidden, await TryAsync(route.Receipt(product.Id, 1), watcher));
        Assert.Null(await TryAsync(route.Receipt(product.Id, 1), receiver));
        Assert.Equal((3m, 1m), (await route.AtSourceAsync(product.Id, BinKind.InTransit), await route.AtTargetAsync(product.Id)));
    }

    [Fact]
    public async Task The_same_key_answers_with_the_first_receipt_for_whoever_works_at_the_receiving_location()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.OnTheWayAsync(product.Id, 4);
        var (sender, receiver) = (await ActorAsync(route.Source), await ActorAsync(route.Target));
        var form = route.Receipt(product.Id, 3) with { IdempotencyKey = StockOperationTestData.NewKey() };

        var first = await route.Source.PostedAsync(form, receiver);
        var again = await route.Source.PostedAsync(form, receiver);
        var other = await route.Source.PostAsync(form, sender);
        var changed = await route.Source.PostAsync(form with { Lines = [route.Arrival(product.Id, 1)] }, receiver);

        Assert.Equal((first.MovementId, true), (again.MovementId, again.AlreadyPosted));
        Assert.Equal((PostingFailureCode.Forbidden, PostingFailureCode.Conflict), (other.Failure!.Code, changed.Failure!.Code));
        Assert.Equal((1m, 3m), (await route.AtSourceAsync(product.Id, BinKind.InTransit), await route.AtTargetAsync(product.Id)));
    }

    [Fact]
    public async Task Two_receipts_at_once_never_take_over_more_than_was_sent()
    {
        var route = await RouteAsync();
        for (var round = 0; round < 10; round++)
        {
            var product = await route.Source.BearingAsync();
            await route.OnTheWayAsync(product.Id, 5);

            var outcomes = await StartLine.RunAsync(2, _ => route.Source.PostAsync(route.Receipt(product.Id, 3)));

            var refused = Assert.Single(outcomes, o => !o.Succeeded);
            Assert.Equal((PostingFailureCode.InsufficientStock, 2m), (refused.Failure!.Code, refused.Failure.Available!.Value));
            Assert.Equal((2m, 3m), (await route.AtSourceAsync(product.Id, BinKind.InTransit), await route.AtTargetAsync(product.Id)));
            await route.Source.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    /// <summary>The goods come from a shelf and may go back to it, so its count holds both up; the vehicle and the arrival touch no shelf.</summary>
    [Fact]
    public async Task A_shelf_being_counted_holds_up_the_picking_and_the_way_back_but_neither_the_vehicle_nor_the_arrival()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 5);
        await route.PickedAsync(product.Id, 2);
        await route.Source.SetCountLockAsync("A-01", Guid.NewGuid());
        await route.Target.SetCountLockAsync("B-01", Guid.NewGuid());

        var picking = (await route.Source.PostAsync(route.Picking(product.Id, 1))).Failure!;
        var back = (await route.Source.PostAsync(route.Return(product.Id, 1))).Failure!;
        Assert.Equal((PostingFailureCode.Invalid, "lines[0].from"), (picking.Code, picking.Field));
        Assert.Equal((PostingFailureCode.Invalid, "lines[0].to"), (back.Code, back.Field));
        await route.SentAsync(product.Id, 2);
        await route.ReceivedAsync(product.Id, 2);

        Assert.Equal(2m, await route.AtTargetAsync(product.Id));
    }

    [Fact]
    public async Task Goods_of_a_transfer_are_not_delivered_reserved_or_thrown_away()
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.PickedAsync(product.Id, 2, receive: true);

        var reserved = new StockTarget(route.Source.Area(BinKind.Reserved).Id, Document: route.Document);
        foreach (var (kind, to) in new[] { (MovementKind.Deliver, null), (MovementKind.Sale, null), (MovementKind.Waste, null), (MovementKind.Reserve, reserved) })
        {
            var failure = (await route.Source.PostAsync(new PostingRequest(
                kind, [new PostingLine(product.Id, 1, From: new StockSource(route.Source.Branch.Id, Document: route.Document), To: to)], Reason: "Deneme", Document: route.Document))).Failure!;
            Assert.Equal((PostingFailureCode.Invalid, "document", MovementRules.NotForTransferMessage), (failure.Code, failure.Field, failure.Message));
        }

        // Nor does a sale find them on its own: they are not on a shelf.
        var sale = await route.Source.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: route.Source.Branch.Id)]));
        Assert.Equal((PostingFailureCode.InsufficientStock, 0m), (sale.Failure!.Code, sale.Failure.Available!.Value));
        await route.SentAsync(product.Id, 2);
        sale = await route.Source.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: route.Source.Branch.Id)]));
        Assert.Equal((PostingFailureCode.InsufficientStock, 0m), (sale.Failure!.Code, sale.Failure.Available!.Value));
    }

    [Fact]
    public async Task A_transfers_picking_leaves_goods_of_orders_alone_and_takes_them_with_the_override()
    {
        var route = await RouteAsync();
        var (source, product) = (route.Source, await route.Source.BearingAsync());
        await source.ReceiveAsync(product.Id, "A-01", 5);
        var order = await source.WriteOrderAsync(product.Id, 4, 4);

        var refused = await source.PostAsync(route.Picking(product.Id, 2));
        Assert.Equal((PostingFailureCode.Allocated, 1m), (refused.Failure!.Code, refused.Failure.Available!.Value));
        await source.PostedAsync(route.Picking(product.Id, 2) with { OverrideAllocation = true }, source.Actor with { MayOverrideAllocation = true });
        Assert.Equal(3m, await source.AllocatedAsync(order, product.Id));

        // On the way and at the other end nothing of it touches what the orders have, at either location.
        var there = await route.Target.WriteOrderAsync(product.Id, 9, 0);
        await route.SentAsync(product.Id, 2);
        await route.ReceivedAsync(product.Id, 2);
        Assert.Equal((3m, 0m), (await source.AllocatedAsync(order, product.Id), await route.Target.AllocatedAsync(there, product.Id)));
        Assert.Equal([0m], await source.AssertAllocationsAsync(product.Id));
        Assert.Equal([2m], await route.Target.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task The_general_undo_leaves_a_transfer_to_its_screen_but_undoes_a_picking()
    {
        var route = await RouteAsync();
        var (source, product) = (route.Source, await route.Source.BearingAsync());
        var picked = await route.PickedAsync(product.Id, 6, receive: true);
        var returned = await source.PostedAsync(route.Return(product.Id, 1));
        var sent = await route.SentAsync(product.Id, 3);
        var received = await route.ReceivedAsync(product.Id, 3);
        var reason = (await source.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);

        foreach (var movement in new[] { returned.MovementId, sent.MovementId, received.MovementId })
        {
            Assert.False((await source.Admin.MovementAsync(movement)).CanReverse);
            using var refused = await source.Admin.PostAsJsonAsync($"/api/stock/movements/{movement}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
            Assert.Equal(("movementId", "Transfer hareketi transfer ekranından düzeltilir."), await StockOperationTestData.FieldErrorAsync(refused));
        }

        // Most of the first picking is gone; one whose goods still wait can be undone.
        Assert.True((await source.Admin.MovementAsync(picked.MovementId)).CanReverse);
        Assert.Equal(PostingFailureCode.InsufficientStock, (await source.ReverseAsync(picked.MovementId, "Yanlış")).Failure!.Code);

        var again = await source.PostedAsync(route.Picking(product.Id, 1));
        Assert.Equal(3m, await route.AtSourceAsync(product.Id, BinKind.Outgoing));
        await source.ReverseByApiAsync(again.MovementId);
        Assert.Equal((2m, 1m), (await route.AtSourceAsync(product.Id, BinKind.Outgoing), await route.AtSourceAsync(product.Id, BinKind.Shelf)));
    }

    private async Task<PostingActor> ActorAsync(StockWorld world, BranchAccessLevel level = BranchAccessLevel.Operate)
    {
        var (user, client) = await InventoryTestData.UserAsync(
            factory, world.Admin, "transfer." + Guid.NewGuid().ToString("N")[..8], [], new UserBranchAccessEntry(world.Branch.Id, level));
        client.Dispose();
        return new PostingActor(user.Id);
    }
}
