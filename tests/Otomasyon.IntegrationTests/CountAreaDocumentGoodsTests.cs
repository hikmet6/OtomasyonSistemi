using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using State = Otomasyon.Modules.Inventory.Contracts.CountDocumentState;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What stands in Gelenler or Hasarlı is not only what the book has there free (T2-10, second review round): for every product an
/// area's count found too many or too few of, the approver is shown its goods that are in a document or on their way at the
/// location, and approves on no older picture of them than the present one.
/// </summary>
public sealed class CountAreaDocumentGoodsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string StampMessage = "Sayım siz bakarken değişti; ekranı yenileyin.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<Guid> FinishedAsync(StockWorld world, Guid area, params CountLineInput[] piles)
    {
        var id = (await world.Admin.StartedAsync(area)).Header.Id;
        await world.Admin.CountedAsync(id, piles);
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(id)).Status);
        return id;
    }

    private static Task<Guid> FinishedAsync(StockWorld world, params CountLineInput[] piles) => FinishedAsync(world, world.Incoming(), piles);

    private static async Task<IEnumerable<(string, State, decimal)>> GoodsAsync(StockWorld world, Guid id) =>
        (await world.Admin.ReviewAsync(id)).InDocuments.Select(g => (g.DocumentCode, g.State, g.Quantity));

    private static async Task<ApproveCountRequest> ApprovalAsync(StockWorld world, Guid id) => new(
        Key, (await world.Admin.ReviewAsync(id)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id);

    private static async Task SucceededAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>A transfer of the shop's own goods on B-01 to the depot, picked; the route's helpers pick from the depot only.</summary>
    private static async Task<TransferDetail> SentBackAsync(TransferRoute route, Guid product, decimal quantity)
    {
        using var opened = await route.Target.Admin.OpenTransferAsync(new OpenTransferRequest(Key, route.Target.Branch.Id, route.Source.Branch.Id, [new TransferProduct(product, quantity)]));
        var transfer = await PickingTestData.ReadAsync<TransferDetail>(opened);
        var document = new DocumentRef(DocumentKind.Transfer, transfer.Header.Id);
        await route.Target.PostedAsync(new PostingRequest(
            MovementKind.Pick,
            [new PostingLine(product, quantity, From: new StockSource(BinId: route.Target.Bin("B-01").Id), To: new StockTarget(route.Target.Area(BinKind.Outgoing).Id, Document: document))],
            Document: document));
        return transfer;
    }

    private static async Task<TransferDetail> PickedAsync(TransferRoute route, Guid product, decimal quantity)
    {
        var transfer = await route.OpenedAsync(new TransferProduct(product, quantity));
        await route.For(transfer).PickedAsync(product, quantity);
        return transfer;
    }

    /// <summary>
    /// One product at a shop in every document it can be in: a receipt not controlled (5), held in Hasarlı (4), in Gidecekler (2)
    /// and Ayrılanlar (1) of an order, on the way here (6, one more reported), picked at the depot for here (3), picked here for the
    /// depot (7), sent from here (8, two more reported) and on a putaway list (9, of which 4 are shelved). Ten more lie free.
    /// </summary>
    [Fact]
    public async Task The_review_names_every_document_the_goods_may_be_in()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        var product = (await shop.GreaseAsync()).Id;
        await depot.ReceiveAsync(product, "A-01", 50);
        await shop.ReceiveAsync(product, "B-01", 50);
        await shop.ReceiveIntoIncomingAsync(product, 14);
        var held = await shop.Admin.ControlledAsync(await shop.Admin.ReceiptWithAsync(shop, ReceiptTestData.Line(product, 4, 0, 4)));
        var open = await shop.Admin.ReceiptWithAsync(shop, ReceiptTestData.Line(product, 5));
        var order = await shop.OrderedAsync((product, 3));
        var document = new DocumentRef(DocumentKind.CustomerOrder, order.Header.Id);
        foreach (var (kind, area, quantity) in new[] { (MovementKind.Pick, BinKind.Outgoing, 2m), (MovementKind.Reserve, BinKind.Reserved, 1m) })
        {
            await shop.PostedAsync(new PostingRequest(
                kind, [new PostingLine(product, quantity, From: new StockSource(BinId: shop.Bin("B-01").Id), To: new StockTarget(shop.Area(area).Id, Document: document))], Document: document));
        }

        var coming = await PickedAsync(route, product, 6);
        await depot.Admin.DispatchedAsync(coming.Header.Id);
        await SucceededAsync(shop.Admin.ReportSurplusAsync(coming.Header.Id, new ReportSurplusRequest(Key, product, 1)));
        var forgotten = await PickedAsync(route, product, 3);
        var waiting = await SentBackAsync(route, product, 7);
        var sent = await SentBackAsync(route, product, 8);
        await shop.Admin.DispatchedAsync(sent.Header.Id);
        await SucceededAsync(shop.Admin.ReportSurplusAsync(sent.Header.Id, new ReportSurplusRequest(Key, product, 2)));
        var list = await shop.Admin.OpenedAsync(PutawayTestData.Open(shop, new PutawayLineRequest(product, shop.Unspecified, 9)));
        await shop.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, shop.Bin("B-01").Id, 4);

        (string, State, decimal)[] both =
        [
            (open.Code, State.AwaitingControl, 5), (held.Code, State.HeldInDamaged, 4), (order.Header.Code, State.InOutgoing, 2), (waiting.Header.Code, State.InOutgoing, 7),
            (order.Header.Code, State.InReserved, 1), (coming.Header.Code, State.ComingHere, 6), (sent.Header.Code, State.SentFromHere, 8),
            (coming.Header.Code, State.SurplusHere, 1), (sent.Header.Code, State.SurplusFromHere, 2),
        ];

        var over = await FinishedAsync(shop, CountTestData.Pile(product, 11));
        Assert.Equal([.. both, (forgotten.Header.Code, State.NotDispatched, 3)], await GoodsAsync(shop, over));
        var review = await shop.Admin.ReviewAsync(over);
        var row = review.Rows.Single();
        Assert.All(review.InDocuments, g => Assert.Equal((row.ProductId, row.InternalCode, row.Designation, row.BaseUnitName), (g.ProductId, g.InternalCode, g.Designation, g.BaseUnitName)));
        Assert.Equal(new DocumentRef(DocumentKind.GoodsReceipt, open.Id), review.InDocuments[0].Document);
        await SucceededAsync(shop.Admin.CancelCountAsync(over));

        var shortOf = await FinishedAsync(shop, CountTestData.Pile(product, 9));
        Assert.Equal([.. both, (list.Header.Code, State.NotShelved, 5)], await GoodsAsync(shop, shortOf));
        await SucceededAsync(shop.Admin.CloseAsync(list.Header.Id, "Vazgeçildi"));
        Assert.Equal(both, await GoodsAsync(shop, shortOf));
        await SucceededAsync(shop.Admin.CancelCountAsync(shortOf));

        // In Hasarlı stands what a receipt holds there, which is named apart, and what an uncontrolled one may have put there.
        var damaged = await FinishedAsync(shop, shop.Area(BinKind.Damaged).Id, CountTestData.Pile(product, 6));
        Assert.Equal([(open.Code, State.AwaitingControl, 5m)], await GoodsAsync(shop, damaged));
        Assert.Equal(4m, Assert.Single((await shop.Admin.ReviewAsync(damaged)).Held).Quantity);
        await SucceededAsync(shop.Admin.CancelCountAsync(damaged));

        var shelf = await FinishedAsync(shop, shop.Bin("B-01").Id, CountTestData.Pile(product, 1));
        Assert.Empty((await shop.Admin.ReviewAsync(shelf)).InDocuments);
        await SucceededAsync(shop.Admin.CancelCountAsync(shelf));

        var right = await FinishedAsync(shop, CountTestData.Pile(product, 10), CountTestData.Pile((await shop.GreaseAsync()).Id, 1));
        Assert.Empty((await shop.Admin.ReviewAsync(right)).InDocuments);
    }

    /// <summary>Of a line both counts are needed: until then the larger of the document's quantity and what was entered counts.</summary>
    [Theory]
    [InlineData(10, 4, null, 10)]
    [InlineData(10, null, 3, 10)]
    [InlineData(0, 3, null, 3)]
    [InlineData(0, null, null, 0)]
    [InlineData(10, null, null, 10)]
    [InlineData(10, 6, 1, 7)]
    [InlineData(10, 0, null, 10)]
    [InlineData(10, 0, 0, null)]
    public async Task A_receipt_not_controlled_is_named_with_what_may_have_come(int documented, int? sound, int? damaged, int? shown)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, documented, sound, damaged));
        var id = await FinishedAsync(world, CountTestData.Pile(product, 4));

        Assert.Equal(shown is { } quantity ? [(receipt.Code, State.AwaitingControl, (decimal)quantity)] : [], await GoodsAsync(world, id));
    }

    /// <summary>Goods carried away and not confirmed yet: the difference takes them, and the confirmation takes them again.</summary>
    [Fact]
    public async Task What_an_open_pick_list_takes_from_Gelenler_is_named_for_a_product_counted_short()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (product, onShelf) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        await world.ReceiveIntoIncomingAsync(product, 10);
        await world.ReceiveAsync(onShelf, "AA01", 5);
        await world.ReceiveIntoIncomingAsync(onShelf, 5);
        var order = await world.OrderedAsync((product, 6), (onShelf, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        var line = list.Lines.Single(l => l.ProductId == product);
        Assert.Equal(world.Incoming(), line.SuggestedBinId);
        var picked = await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Incoming(), 2));

        var id = await FinishedAsync(world, CountTestData.Pile(product, 4), CountTestData.Pile(onShelf, 4));
        var document = new DocumentRef(DocumentKind.CustomerOrder, order.Header.Id);
        Assert.Equal([(product, document, State.InOutgoing, 2m), (product, document, State.NotPicked, 4m)],
            (await world.Admin.ReviewAsync(id)).InDocuments.Select(g => (g.ProductId, g.Document, g.State, g.Quantity)));

        await SucceededAsync(world.Admin.CancelCountAsync(id));
        id = await FinishedAsync(world, CountTestData.Pile(product, 9), CountTestData.Pile(onShelf, 5));
        Assert.Equal([(order.Header.Code, State.InOutgoing, 2m)], await GoodsAsync(world, id));
        await SucceededAsync(world.Admin.CancelCountAsync(id));
        id = await FinishedAsync(world, CountTestData.Pile(product, 4), CountTestData.Pile(onShelf, 5));

        await world.ReverseByApiAsync(picked.Operation.MovementId);
        Assert.Equal([(order.Header.Code, State.NotPicked, 6m)], await GoodsAsync(world, id));

        await SucceededAsync(world.Admin.ClosePickListAsync(list.Header.Id, "Vazgeçildi"));
        Assert.Empty(await GoodsAsync(world, id));
    }

    [Fact]
    public async Task Documents_of_another_location_and_closed_ones_are_not_named()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var third = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01");
        var product = (await third.GreaseAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 20);
        await route.Source.Admin.DispatchedAsync((await PickedAsync(route, product, 5)).Header.Id);
        await PickedAsync(route, product, 5);
        await route.Target.Admin.ReceiptWithAsync(route.Target, ReceiptTestData.Line(product, 5));
        var arrived = await PickedAsync(route with { Target = third }, product, 2);
        await third.Admin.DispatchedAsync(arrived.Header.Id);
        await third.Admin.TakenOverAsync(arrived.Header.Id);
        await SucceededAsync(third.Admin.ReportSurplusAsync(arrived.Header.Id, new ReportSurplusRequest(Key, product, 1)));
        var surplus = Assert.Single((await third.Admin.TransferAsync(arrived.Header.Id)).Surpluses);
        await SucceededAsync(third.Admin.RejectSurplusAsync(arrived.Header.Id, surplus.Id, "Bizden değil"));

        var over = await FinishedAsync(third, CountTestData.Pile(product, 9));
        Assert.Empty(await GoodsAsync(third, over));
        await SucceededAsync(third.Admin.CancelCountAsync(over));

        await route.Target.ReceiveIntoIncomingAsync(product, 4);
        await route.Target.Admin.OpenedAsync(PutawayTestData.Open(route.Target, new PutawayLineRequest(product, third.Unspecified, 4)));
        Assert.Empty(await GoodsAsync(third, await FinishedAsync(third, CountTestData.Pile(product, 1))));
    }

    /// <summary>Nobody approves on an old picture: a document opened, changed or booked since the review is seen first.</summary>
    [Fact]
    public async Task An_approval_is_refused_when_the_goods_in_documents_changed_since_the_review()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Target;
        var (over, shortOf, other) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        await route.Source.ReceiveAsync(over, "A-01", 5);
        var transfer = await PickedAsync(route, over, 5);
        await world.ReceiveIntoIncomingAsync(shortOf, 10);
        await world.ReceiveIntoIncomingAsync(other, 10);
        var id = await FinishedAsync(world, CountTestData.Pile(over, 5), CountTestData.Pile(shortOf, 6), CountTestData.Pile(other, 10));
        ReceiptDetail? receipt = null;
        Func<Task>[] changes =
        [
            async () => receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(shortOf, 3)),
            async () => await world.Admin.SavedLineAsync(receipt!.Id, receipt.Lines[0].LineId, ReceiptTestData.Line(shortOf, 3, 1, 1) with { Version = receipt.Lines[0].Version }),
            async () => await route.Source.Admin.DispatchedAsync(transfer.Header.Id),
            async () => await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(shortOf, 1, world.Incoming())])),
        ];
        foreach (var change in changes)
        {
            var approval = await ApprovalAsync(world, id);
            await change();

            using var refused = await world.Admin.ApproveCountAsync(id, approval);
            Assert.Equal((HttpStatusCode.Conflict, StampMessage), await CountTestData.RefusedAsync(refused));
            Assert.Equal(CountStatus.PendingApproval, (await world.Admin.CountAsync(id)).Header.Status);
        }

        // Goods that did not differ do not disturb the approver.
        var last = await ApprovalAsync(world, id);
        await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(other, 3));
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(other, 1, world.Incoming())]));
        await SucceededAsync(world.Admin.ApproveCountAsync(id, last));
        Assert.Equal((5m, 5m, 9m), (
            await world.QuantityAsync(over, BinAreas.IncomingCode), await world.QuantityAsync(shortOf, BinAreas.IncomingCode), await world.QuantityAsync(other, BinAreas.IncomingCode)));
    }

    private static async Task CancelledAsync(StockWorld world, ReceiptDetail receipt) => await SucceededAsync(world.Admin.CancelReceiptAsync(
        receipt.Id, new CancelReceiptRequest((await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi")).Id)));

    /// <summary>The goods of a receipt cancelled since the finish and entered again are the ones that were counted, though the second is younger.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_whose_receipt_was_entered_again_since_the_finish_are_not_added_again(bool wasControlled)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (product, other) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        var first = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 10, 10, 0));
        var id = await FinishedAsync(world, CountTestData.Pile(product, 10), CountTestData.Pile(other, 1));
        if (wasControlled)
        {
            await world.Admin.ControlledAsync(first);
        }

        await CancelledAsync(world, first);
        var again = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 10, 10, 0)));

        using var refused = await world.Admin.ApproveCountAsync(id, await ApprovalAsync(world, id));

        Assert.Equal((HttpStatusCode.Conflict, CountRules.BookedSinceMessage(again.Code)), await CountTestData.RefusedAsync(refused));
        Assert.Equal(10m, await world.QuantityAsync(product, BinAreas.IncomingCode));
    }

    /// <summary>A receipt that came later has nothing to do with one cancelled before the finish, of other goods, at another location or opened since.</summary>
    [Fact]
    public async Task A_later_receipt_passes_when_no_receipt_of_its_goods_that_stood_there_was_cancelled_since()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var (product, other) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        await CancelledAsync(world, await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 5, 5, 0)));
        var ofOther = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(other, 5, 5, 0));
        var there = await elsewhere.Admin.ReceiptWithAsync(elsewhere, ReceiptTestData.Line(product, 5, 5, 0));
        var id = await FinishedAsync(world, CountTestData.Pile(product, 3));
        await CancelledAsync(world, ofOther);
        await CancelledAsync(elsewhere, there);
        await CancelledAsync(world, await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 5, 5, 0)));
        await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 7, 7, 0)));

        await SucceededAsync(world.Admin.ApproveCountAsync(id, await ApprovalAsync(world, id)));

        Assert.Equal(10m, await world.QuantityAsync(product, BinAreas.IncomingCode));
    }

    private static Task KeptAsync(TransferRoute route, TransferDetail transfer, Guid product, decimal quantity) => SucceededAsync(route.Source.Admin.KeepTransferAsync(
        transfer.Header.Id, new KeepTransferRequest(Key, [new TransferKeptLine(product, route.Source.Unspecified, quantity, route.Source.Bin("A-01").Id)], "Araçta yokmuş")));

    /// <summary>Kept before the finish, of other goods, on the way to another location or sent since: none of them was counted here.</summary>
    [Fact]
    public async Task A_later_transfer_passes_when_none_of_its_goods_that_was_on_the_way_here_was_kept_since()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var elsewhere = route with { Target = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01") };
        var (product, other) = ((await route.Source.GreaseAsync()).Id, (await route.Source.GreaseAsync()).Id);
        await route.Source.ReceiveAsync(product, "A-01", 20);
        await route.Source.ReceiveAsync(other, "A-01", 20);
        async Task<TransferDetail> SentAsync(TransferRoute way, Guid what)
        {
            var transfer = await PickedAsync(way, what, 2);
            await way.Source.Admin.DispatchedAsync(transfer.Header.Id);
            return transfer;
        }

        await KeptAsync(route, await SentAsync(route, product), product, 2);
        var (ofOther, there) = (await SentAsync(route, other), await SentAsync(elsewhere, product));
        var id = await FinishedAsync(route.Target, CountTestData.Pile(product, 3));
        await KeptAsync(route, ofOther, other, 2);
        await KeptAsync(elsewhere, there, product, 2);
        await KeptAsync(route, await SentAsync(route, product), product, 2);
        await route.Target.Admin.TakenOverAsync((await SentAsync(route, product)).Header.Id);

        await SucceededAsync(route.Target.Admin.ApproveCountAsync(id, await ApprovalAsync(route.Target, id)));

        Assert.Equal(5m, await route.AtTargetAsync(product));
    }

    /// <summary>
    /// A take-over cannot be undone and a transfer that left cannot be cancelled, but one said to have stayed at the sender can be
    /// sent again: its goods may be the ones that were counted. Kept and not sent again it stops nothing.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_of_a_transfer_kept_at_the_sender_and_sent_again_since_are_not_added_again(bool isSentAgain)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.GreaseAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var first = await PickedAsync(route, product, 5);
        await route.Source.Admin.DispatchedAsync(first.Header.Id);
        var id = await FinishedAsync(route.Target, CountTestData.Pile(product, 5));
        await KeptAsync(route, first, product, 5);
        if (!isSentAgain)
        {
            await SucceededAsync(route.Target.Admin.ApproveCountAsync(id, await ApprovalAsync(route.Target, id)));
            return;
        }

        var again = await PickedAsync(route, product, 5);
        await route.Source.Admin.DispatchedAsync(again.Header.Id);
        await route.Target.Admin.TakenOverAsync(again.Header.Id);

        using var refused = await route.Target.Admin.ApproveCountAsync(id, await ApprovalAsync(route.Target, id));

        Assert.Equal((HttpStatusCode.Conflict, CountRules.BookedSinceMessage(again.Header.Code)), await CountTestData.RefusedAsync(refused));
        Assert.Equal(5m, await route.AtTargetAsync(product));
    }

    /// <summary>What came and was undone since the finish says nothing; the undoing of what the count saw does.</summary>
    [Fact]
    public async Task A_movement_undone_since_the_finish_is_not_shown_and_an_undoing_of_an_older_one_is()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (over, shortOf) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        var older = await world.ReceiveIntoIncomingAsync(shortOf, 5);
        await world.ReceiveIntoIncomingAsync(shortOf, 5);
        var id = await FinishedAsync(world, CountTestData.Pile(over, 3), CountTestData.Pile(shortOf, 8));
        var before = (await world.Admin.ReviewAsync(id)).Stamp;
        foreach (var product in new[] { over, shortOf })
        {
            var wrong = await world.ReceiveIntoIncomingAsync(product, 4);
            Assert.True((await world.ReverseAsync(wrong.MovementId, "yanlış giriş")).Succeeded);
        }

        var review = await world.Admin.ReviewAsync(id);
        Assert.Empty(review.MovedSinceFinish);
        Assert.Equal(before, review.Stamp);

        Assert.True((await world.ReverseAsync(older.MovementId, "yanlış giriş")).Succeeded);
        var moved = Assert.Single((await world.Admin.ReviewAsync(id)).MovedSinceFinish);
        Assert.Equal((shortOf, MovementKind.Reversal, false, 5m), (moved.ProductId, moved.Kind, moved.CameIn, moved.Quantity));
    }

    /// <summary>A control undone since booked nothing that stands: it does not send the count back.</summary>
    [Fact]
    public async Task A_control_undone_since_does_not_refuse_the_approval()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 10, 10, 0));
        var id = await FinishedAsync(world, CountTestData.Pile(product, 10));
        await world.Admin.ControlledAsync(receipt);
        await CancelledAsync(world, receipt);

        await SucceededAsync(world.Admin.ApproveCountAsync(id, await ApprovalAsync(world, id)));

        Assert.Equal(10m, await world.QuantityAsync(product, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task A_control_at_another_location_does_not_refuse_the_approval()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await elsewhere.Admin.ReceiptWithAsync(elsewhere, ReceiptTestData.Line(product, 10, 10, 0));
        var id = await FinishedAsync(world, CountTestData.Pile(product, 10));
        await elsewhere.Admin.ControlledAsync(receipt);

        await SucceededAsync(world.Admin.ApproveCountAsync(id, await ApprovalAsync(world, id)));
    }

    [Fact]
    public async Task The_review_costs_the_same_whatever_the_number_of_products_and_documents()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        async Task<int> CostAsync(int products)
        {
            var (piles, onList) = (new List<CountLineInput>(), new List<PutawayLineRequest>());
            for (var i = 0; i < products; i++)
            {
                var (over, shortOf) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
                await world.ReceiveIntoIncomingAsync(shortOf, 5);
                await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 5), ReceiptTestData.Line(shortOf, 5));
                piles.AddRange([CountTestData.Pile(over, 1), CountTestData.Pile(shortOf, 1)]);
                onList.Add(new PutawayLineRequest(shortOf, world.Unspecified, 2));
            }

            await world.Admin.OpenedAsync(PutawayTestData.Open(world, [.. onList]));
            var id = await FinishedAsync(world, [.. piles]);
            using var commands = new CommandCounter(factory, nameof(InventoryDbContext));
            Assert.Equal(products * 3, (await world.Admin.ReviewAsync(id)).InDocuments.Count);
            var cost = commands.Count;
            await SucceededAsync(world.Admin.CancelCountAsync(id));
            foreach (var pile in piles)
            {
                if (await world.QuantityAsync(pile.ProductId, BinAreas.IncomingCode) is > 0 and var left)
                {
                    await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(pile.ProductId, left, world.Incoming())]));
                }
            }

            return cost;
        }

        Assert.Equal(await CostAsync(1), await CostAsync(4));
    }
}
