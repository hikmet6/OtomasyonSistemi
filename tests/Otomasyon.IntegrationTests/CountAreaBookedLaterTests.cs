using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods that lay in an area when it was counted and were booked afterwards (T2-10, review E-C-1 and E-I-1): a receipt whose
/// control was not finished, a transfer not taken over, a movement written late. The approval refuses to add the first two a
/// second time; before and beside that the approver is shown what may have been counted or booked already.
/// </summary>
public sealed class CountAreaBookedLaterTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string CorrectedMessage = "Sayımdan sonra bu maldan bir kayıt düzeltilmiş; fark iki kez yazılmasın diye 'Yeniden say' ile geri gönderin.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string BookedMessage(string code) =>
        $"Bu maldan sayımdan sonra {code} ile giriş yapılmış; sayılan mal o olabilir. 'Yeniden say' ile geri gönderin.";

    /// <summary>A count of the area (Gelenler when none is named) that found these, finished and waiting for approval.</summary>
    private static async Task<Guid> FinishedAsync(StockWorld world, Guid? area = null, params CountLineInput[] piles)
    {
        var count = await world.Admin.StartedAsync(area ?? world.Incoming());
        if (piles.Length > 0)
        {
            await world.Admin.CountedAsync(count.Header.Id, piles);
        }

        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: piles.Length == 0)).Status);
        return count.Header.Id;
    }

    private static async Task<HttpResponseMessage> ApproveAsync(StockWorld world, Guid id) => await world.Admin.ApproveCountAsync(id, new ApproveCountRequest(
        StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(id)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id));

    private static async Task ApprovedAsync(StockWorld world, Guid id)
    {
        using var approved = await ApproveAsync(world, id);
        Assert.True(approved.IsSuccessStatusCode, await approved.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(HttpStatusCode, string?)> RefusedAsync(StockWorld world, Guid id)
    {
        using var refused = await ApproveAsync(world, id);
        return await CountTestData.RefusedAsync(refused);
    }

    private static Task<decimal> IncomingAsync(StockWorld world, Guid product) => world.QuantityAsync(product, BinAreas.IncomingCode);

    /// <summary>The proven case: ten pieces of a receipt stand in Gelenler, are counted, and the control books them after the finish.</summary>
    [Fact]
    public async Task Goods_whose_receipt_was_controlled_after_the_finish_are_not_added_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 10, 10, 0));
        var id = await FinishedAsync(world, piles: CountTestData.Pile(product, 10));
        await world.Admin.ControlledAsync(receipt);

        Assert.Equal((HttpStatusCode.Conflict, BookedMessage(receipt.Code)), await RefusedAsync(world, id));

        Assert.Equal((10m, CountStatus.PendingApproval), (await IncomingAsync(world, product), (await world.Admin.CountAsync(id)).Header.Status));
        using var returned = await world.Admin.ReturnCountAsync(id, "mal kabul bitti");
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 10));
        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(id)).Status);
        Assert.Equal(10m, await IncomingAsync(world, product));
    }

    /// <summary>A receipt whose goods all go to Hasarlı stood in Gelenler as well until its control.</summary>
    [Fact]
    public async Task Goods_of_a_receipt_that_were_counted_in_Gelenler_and_booked_as_damaged_are_not_added_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 4, 0, 4));
        var id = await FinishedAsync(world, piles: CountTestData.Pile(product, 4));
        await world.Admin.ControlledAsync(receipt);

        Assert.Equal((HttpStatusCode.Conflict, BookedMessage(receipt.Code)), await RefusedAsync(world, id));
    }

    [Fact]
    public async Task Goods_counted_in_Hasarlı_and_booked_there_by_a_control_since_are_not_added_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (damaged, sound) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(damaged, 4, 0, 4), ReceiptTestData.Line(sound, 6, 6, 0));
        var id = await FinishedAsync(world, world.Area(BinKind.Damaged).Id, CountTestData.Pile(damaged, 4), CountTestData.Pile(sound, 1));

        Assert.Equal(2, (await world.Admin.ReviewAsync(id)).InDocuments.Count);
        await world.Admin.ControlledAsync(receipt);

        Assert.Equal((HttpStatusCode.Conflict, BookedMessage(receipt.Code)), await RefusedAsync(world, id));
        using var returned = await world.Admin.ReturnCountAsync(id, "mal kabul bitti");
        await world.Admin.CountedAsync(id, CountTestData.Pile(damaged, 4));
        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(id)).Status);
    }

    /// <summary>What the control put into Gelenler was not standing in Hasarlı: a surplus there is the counter's own find.</summary>
    [Fact]
    public async Task A_control_that_booked_nothing_into_Hasarlı_does_not_stop_its_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 6, 6, 0));
        var id = await FinishedAsync(world, world.Area(BinKind.Damaged).Id, CountTestData.Pile(product, 1));
        await world.Admin.ControlledAsync(receipt);

        await ApprovedAsync(world, id);

        Assert.Equal((6m, 1m), (await IncomingAsync(world, product), await world.QuantityAsync(product, world.Area(BinKind.Damaged).Code)));
    }

    /// <summary>F-9 stays: goods booked before the finish, a receipt opened after it, and the entry of goods that were counted right or short, pass.</summary>
    [Fact]
    public async Task Entries_that_cannot_be_what_was_counted_over_pass()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (over, shortOf, right) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        await world.ReceiveIntoIncomingAsync(shortOf, 5);
        await world.ReceiveIntoIncomingAsync(right, 5);
        await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 2, 2, 0)));
        var before = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(shortOf, 3, 3, 0), ReceiptTestData.Line(right, 3, 3, 0));
        var id = await FinishedAsync(world, piles: [CountTestData.Pile(over, 4), CountTestData.Pile(shortOf, 4), CountTestData.Pile(right, 5)]);
        await world.Admin.ControlledAsync(before);
        await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 7, 7, 0)));
        await world.ReceiveIntoIncomingAsync(over, 1);

        await ApprovedAsync(world, id);

        Assert.Equal((12m, 7m, 8m), (await IncomingAsync(world, over), await IncomingAsync(world, shortOf), await IncomingAsync(world, right)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_of_a_transfer_taken_over_after_the_finish_are_not_added_again(bool leftBefore)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.GreaseAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 5)));
        await route.PickedAsync(product, 5);
        if (leftBefore)
        {
            await route.Source.Admin.DispatchedAsync(route.Document.Id);
        }

        var id = await FinishedAsync(route.Target, piles: CountTestData.Pile(product, 5));
        var named = Assert.Single((await route.Target.Admin.ReviewAsync(id)).InDocuments);
        var code = (await route.ReadAsync()).Header.Code;
        Assert.Equal(
            (new DocumentRef(DocumentKind.Transfer, route.Document.Id), code, leftBefore ? CountDocumentState.ComingHere : CountDocumentState.NotDispatched, product, 5m),
            (named.Document, named.DocumentCode, named.State, named.ProductId, named.Quantity));
        if (!leftBefore)
        {
            await route.Source.Admin.DispatchedAsync(route.Document.Id);
        }

        await route.Target.Admin.TakenOverAsync(route.Document.Id);

        if (leftBefore)
        {
            Assert.Equal((HttpStatusCode.Conflict, BookedMessage(code)), await RefusedAsync(route.Target, id));
            Assert.Equal(5m, await route.AtTargetAsync(product));
        }
        else
        {
            await ApprovedAsync(route.Target, id);
            Assert.Equal(10m, await route.AtTargetAsync(product));
        }
    }

    /// <summary>Goods fetched for an order stand in Gelenler until they are taken over, and go into Gidecekler then.</summary>
    [Fact]
    public async Task Goods_fetched_for_an_order_and_taken_over_since_are_not_added_again()
    {
        var (_, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(3, 3);
        var condition = (await route.Source.QuantsAsync(product)).Single(q => q.Quantity > 0).ConditionId;
        var id = await FinishedAsync(route.Target, piles: CountTestData.Pile(product, 3, condition));
        await route.Target.Admin.TakenOverAsync(route.Document.Id);

        Assert.Equal(0m, await route.AtTargetAsync(product));
        Assert.Equal((HttpStatusCode.Conflict, BookedMessage((await route.ReadAsync()).Header.Code)), await RefusedAsync(route.Target, id));
    }

    /// <summary>Before the control no refusal can help: the approver is told which goods may have been counted.</summary>
    [Fact]
    public async Task The_review_names_the_open_receipts_that_hold_goods_of_a_differing_product()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (over, shortOf, right) = ((await world.BearingAsync()).Id, (await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        await world.ReceiveIntoIncomingAsync(shortOf, 5);
        await world.ReceiveIntoIncomingAsync(right, 5);
        var counted = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 10, 7, 2), ReceiptTestData.Line(shortOf, 3), ReceiptTestData.Line(right, 3));
        var uncounted = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 4, conditionId: world.Boxed), ReceiptTestData.Line(over, 1, conditionId: world.Open));
        await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 6, 0, 0));
        await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 2, 2, 0)));
        var cancelled = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(over, 8));
        using (var gone = await world.Admin.CancelReceiptAsync(cancelled.Id, new CancelReceiptRequest((await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi")).Id)))
        {
            Assert.True(gone.IsSuccessStatusCode, await gone.Content.ReadAsStringAsync(Ct));
        }

        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        await elsewhere.Admin.ReceiptWithAsync(elsewhere, ReceiptTestData.Line(over, 9));
        var id = await FinishedAsync(world, piles: [CountTestData.Pile(over, 11, world.Boxed), CountTestData.Pile(shortOf, 4), CountTestData.Pile(right, 5)]);

        var review = await world.Admin.ReviewAsync(id);

        (DocumentRef, string, Guid ProductId, decimal)[] named =
            [
                (new DocumentRef(DocumentKind.GoodsReceipt, counted.Id), counted.Code, over, 9m), (new DocumentRef(DocumentKind.GoodsReceipt, uncounted.Id), uncounted.Code, over, 5m),
                (new DocumentRef(DocumentKind.GoodsReceipt, counted.Id), counted.Code, shortOf, 3m),
            ];
        Assert.Equal(
            named.OrderBy(n => review.Rows.First(r => r.ProductId == n.ProductId).InternalCode, StringComparer.Ordinal),
            review.InDocuments.Select(g => (g.Document, g.DocumentCode, g.ProductId, g.Quantity)));
        var row = review.Rows.First(r => r.ProductId == over);
        Assert.Equal((row.InternalCode, row.Designation, row.BaseUnitName), review.InDocuments.Where(g => g.ProductId == over).Select(g => (g.InternalCode, g.Designation, g.BaseUnitName)).Distinct().Single());
    }

    /// <summary>
    /// E-I-1: goods taken to a shelf before the count and written down after its finish are taken twice; no rule can tell it from
    /// goods that left after the count (F-9), so the approver sees what moved in the direction of the difference, and only that.
    /// </summary>
    [Fact]
    public async Task The_review_shows_what_moved_since_the_finish_in_the_direction_of_the_difference()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (shortOf, over, right) = ((await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id, (await world.GreaseAsync()).Id);
        foreach (var product in new[] { shortOf, right })
        {
            await world.ReceiveIntoIncomingAsync(product, 6, date: OrderTestData.Today.AddDays(-3));
            await world.ReceiveIntoIncomingAsync(product, 4);
        }

        await world.PostedAsync(Sale(world, shortOf, 1));
        var id = await FinishedAsync(world, piles: [CountTestData.Pile(shortOf, 1), CountTestData.Pile(over, 2), CountTestData.Pile(right, 10)]);
        Assert.Empty((await world.Admin.ReviewAsync(id)).MovedSinceFinish);

        // Out of two batches: one movement, one row.
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(shortOf, world.Unspecified, 7)));
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 7);
        await world.ReceiveIntoIncomingAsync(over, 3);
        await world.PostedAsync(Sale(world, over, 1));
        await world.ReceiveIntoIncomingAsync(shortOf, 9);
        await world.PostedAsync(Sale(world, right, 1));

        var review = await world.Admin.ReviewAsync(id);

        Assert.Equal(
            [
                (shortOf, MovementKind.Move, (string?)list.Header.Code, false, 7m),
                (over, MovementKind.Receipt, null, true, 3m),
            ],
            review.MovedSinceFinish.Select(m => (m.ProductId, m.Kind, m.DocumentCode, m.CameIn, m.Quantity)));
        var (moved, row) = (review.MovedSinceFinish[0], review.Rows.Single(r => r.ProductId == shortOf));
        Assert.Equal((row.InternalCode, row.Designation, row.BaseUnitName), (moved.InternalCode, moved.Designation, moved.BaseUnitName));
        Assert.Equal(new DocumentRef(DocumentKind.PutawayList, list.Header.Id), moved.Document);
        Assert.InRange(moved.At, DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddMinutes(5));

        // It is shown, not refused.
        await ApprovedAsync(world, id);
    }

    /// <summary>Goods whose condition was changed in the area both leave and come: once, for the difference it may explain.</summary>
    [Fact]
    public async Task A_condition_changed_in_the_area_since_is_shown_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (shortOf, over) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        foreach (var product in new[] { shortOf, over })
        {
            await world.ReceiveIntoIncomingAsync(product, 5, world.Boxed);
        }

        var id = await FinishedAsync(world, piles: [CountTestData.Pile(shortOf, 4, world.Boxed), CountTestData.Pile(over, 6, world.Boxed)]);
        foreach (var product in new[] { shortOf, over })
        {
            await world.PostedAsync(new PostingRequest(
                MovementKind.ConditionChange, [new PostingLine(product, 2, From: new StockSource(BinId: world.Incoming(), ConditionId: world.Boxed), To: new StockTarget(world.Incoming(), world.Open))]));
        }

        Assert.Equal(
            [(shortOf, false, 2m), (over, true, 2m)],
            (await world.Admin.ReviewAsync(id)).MovedSinceFinish.Select(m => (m.ProductId, m.CameIn, m.Quantity)));
    }

    [Fact]
    public async Task The_review_names_the_document_of_what_moved_since()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 5, 5, 0));
        var id = await FinishedAsync(world, piles: CountTestData.Pile(product, 5));
        await world.Admin.ControlledAsync(receipt);

        var moved = Assert.Single((await world.Admin.ReviewAsync(id)).MovedSinceFinish);

        Assert.Equal((MovementKind.GoodsReceipt, receipt.Code, true, 5m), (moved.Kind, moved.DocumentCode, moved.CameIn, moved.Quantity));
    }

    [Fact]
    public async Task The_review_of_a_shelf_shows_neither()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 5));
        var id = await FinishedAsync(world, world.Bin("AA01").Id, CountTestData.Pile(product, 5));

        var review = await world.Admin.ReviewAsync(id);

        Assert.Empty(review.InDocuments);
        Assert.Empty(review.MovedSinceFinish);
    }

    /// <summary>The way out of the same mistake: goods sold only on paper lie there and are counted over; the sale undone since puts them back.</summary>
    [Fact]
    public async Task A_surplus_whose_wrong_sale_was_undone_since_is_not_added_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 10);
        var wrong = await world.PostedAsync(Sale(world, product, 2));
        var id = await FinishedAsync(world, piles: CountTestData.Pile(product, 10));
        Assert.True((await world.ReverseAsync(wrong.MovementId, "yanlış satış")).Succeeded);

        Assert.Equal((HttpStatusCode.Conflict, CorrectedMessage), await RefusedAsync(world, id));
        Assert.Equal(10m, await IncomingAsync(world, product));
    }

    [Fact]
    public async Task A_correction_at_another_place_does_not_stop_the_approval()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 10);
        await world.ReceiveAsync(product, "AA01", 3);
        var id = await FinishedAsync(world, piles: CountTestData.Pile(product, 8));
        await world.PostedAsync(new PostingRequest(
            MovementKind.Correction, [new PostingLine(product, 3, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Bin("AA02").Id))], Reason: "Yanlış raf"));

        await ApprovedAsync(world, id);

        Assert.Equal((8m, 3m), (await IncomingAsync(world, product), await world.QuantityAsync(product, "AA02")));
    }

    private static PostingRequest Sale(StockWorld world, Guid product, decimal quantity) =>
        new(MovementKind.Sale, [StockWorld.Out(product, quantity, world.Incoming())]);
}
