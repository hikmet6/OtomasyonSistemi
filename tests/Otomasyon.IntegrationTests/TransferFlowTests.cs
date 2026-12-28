using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-06, K12, K13: the vehicle leaves with what was picked, and the other location takes it over, all of it or in parts.</summary>
public sealed class TransferFlowTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static string Key => StockOperationTestData.NewKey();

    private Task<TransferRoute> RouteAsync() => TransferRoute.CreateAsync(factory);

    /// <summary>A transfer of a product with that much of it picked.</summary>
    private async Task<(TransferRoute Route, Guid Product)> PickedAsync(decimal wanted, decimal picked)
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, wanted)));
        await route.PickedAsync(product.Id, picked, receive: true);
        return (route, product.Id);
    }

    private static async Task<string> TitleAsync(HttpResponseMessage response) => (await StockOperationTestData.ProblemAsync(response)).GetProperty("title").GetString()!;

    [Fact]
    public async Task Goods_travel_with_their_batches_and_nobody_sells_them_on_the_way()
    {
        var route = await RouteAsync();
        var source = route.Source;
        var product = await source.BearingAsync();
        await source.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 1, 5), source.Boxed);
        await source.ReceiveAsync(product.Id, "A-01", 4, new DateOnly(2026, 2, 5), source.Boxed);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 7)));
        var (id, batches) = (route.Document.Id, (await source.QuantsAsync(product.Id)).ToDictionary(q => q.BatchId, q => q.Quantity));
        async Task TotalAsync() => Assert.Equal(7m, (await source.QuantsAsync(product.Id)).Sum(q => q.Quantity));

        await route.PickedAsync(product.Id, 7);
        await TotalAsync();
        var sent = await source.Admin.DispatchedAsync(id);
        await TotalAsync();

        Assert.Equal((TransferStatus.OnTheWay, true, null), (sent.Transfer.Header.Status, sent.Transfer.Header.DispatchedAt is not null, sent.Transfer.Header.ReceivedAt));
        var goods = Assert.Single(sent.Transfer.Goods);
        Assert.Equal((product.Id, source.Boxed, "Kutulu", 0m, 7m, 0m, 7m),
            (goods.ProductId, goods.ConditionId, goods.ConditionName, goods.InOutgoing!.Value, goods.Sent, goods.Received, goods.OnTheWay));
        Assert.Equal(MovementKind.TransferDispatch, (await source.MovementAsync(sent.Operation.MovementId)).Kind);
        foreach (var world in new[] { source, route.Target })
        {
            var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: world.Branch.Id)]));
            Assert.Equal(PostingFailureCode.InsufficientStock, sale.Failure!.Code);
        }

        // A part: the oldest goods first, each still of its batch, in the receiver's Gelenler under no document.
        var part = await source.Admin.TakenOverAsync(id, new TransferGoodsLine(product.Id, source.Boxed, 5));
        await TotalAsync();
        Assert.Equal((TransferStatus.OnTheWay, 5m, 2m), (part.Transfer.Header.Status, part.Transfer.Goods[0].Received, part.Transfer.Goods[0].OnTheWay));
        var arrived = (await source.QuantsAsync(product.Id)).Where(q => q.BranchId == route.Target.Branch.Id && q.Quantity > 0).ToList();
        Assert.All(arrived, q => Assert.Equal((BinKind.Incoming, DocumentKind.None, source.Boxed), (q.BinKind, q.DocumentKind, q.ConditionId)));
        Assert.Equal([3m, 2m], batches.OrderBy(b => b.Value).Select(b => arrived.Single(q => q.BatchId == b.Key).Quantity));

        // The rest later, "bulundu": the same step again.
        var rest = await source.Admin.TakenOverAsync(id);
        await TotalAsync();
        Assert.Equal((TransferStatus.Received, true, 0m), (rest.Transfer.Header.Status, rest.Transfer.Header.ReceivedAt is not null, rest.Transfer.Goods[0].OnTheWay));
        Assert.Equal(batches.OrderBy(b => b.Key), (await source.QuantsAsync(product.Id)).Where(q => q.BranchId == route.Target.Branch.Id && q.Quantity > 0)
            .ToDictionary(q => q.BatchId, q => q.Quantity).OrderBy(b => b.Key));
        await source.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task What_was_picked_leaves_and_closes_the_list_and_the_rest_is_not_sent()
    {
        var route = await RouteAsync();
        var admin = route.Source.Admin;
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", 10);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 10)));
        var list = await admin.TransferListOpenedAsync(route.Document.Id);
        var pick = new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 1);
        await admin.PickedAsync(list.Header.Id, pick with { Quantity = 7 });

        var sent = (await admin.DispatchedAsync(route.Document.Id)).Transfer;

        // From the tables: a read of either through the API would close the list too, only later.
        var (closed, left) = await route.Source.InventoryAsync(db => Task.FromResult((
            db.PickLists.Single(l => l.Id == list.Header.Id), db.Transfers.Single(t => t.Id == route.Document.Id))));
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal<(PickCloseKind?, DateTimeOffset?)>((PickCloseKind.SourceDone, left.DispatchedAt), (closed.CloseKind, closed.ClosedAt));
        Assert.Equal((10m, 7m, 0m), (sent.Lines[0].Quantity, sent.Lines[0].Sent, sent.Lines[0].InOutgoing!.Value));
        Assert.Null(sent.OpenPickList);
        Assert.Equal(3m, await route.AtSourceAsync(product.Id, BinKind.Shelf));
        using var late = await admin.PickAsync(list.Header.Id, pick);
        using var again = await admin.OpenTransferListAsync(route.Document.Id);
        using var back = await admin.ReturnTransferAsync(route.Document.Id, new ReturnTransferRequest(Key, [new TransferReturnLine(product.Id, 1, pick.FromBinId)]));
        using var cancelled = await admin.CancelTransferAsync(route.Document.Id, "Vazgeçildi");
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.BadRequest, HttpStatusCode.Conflict, HttpStatusCode.Conflict),
            (late.StatusCode, again.StatusCode, back.StatusCode, cancelled.StatusCode));
    }

    /// <summary>K8: the form names what the screen showed; Gidecekler holding more, less or something else sends nothing.</summary>
    [Fact]
    public async Task A_vehicle_leaves_only_with_what_the_screen_showed()
    {
        var (route, product) = await PickedAsync(10, 4);
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var shown = (await route.ReadAsync()).Departure();
        TransferGoodsLine line = shown.Lines![0];

        await route.PickedAsync(product, 1, receive: true);
        foreach (var lines in new[] { shown.Lines, [line with { Quantity = 6 }], [line with { Quantity = 5, ConditionId = route.Source.Open }] })
        {
            using var changed = await admin.DispatchTransferAsync(id, new DispatchTransferRequest(Key, lines));
            Assert.Equal((HttpStatusCode.Conflict, TransferService.OutgoingChangedMessage), (changed.StatusCode, await TitleAsync(changed)));
        }

        Assert.Equal((TransferStatus.Preparing, 5m), ((await route.ReadAsync()).Header.Status, await route.AtSourceAsync(product, BinKind.Outgoing)));
        using (var empty = await admin.DispatchTransferAsync(id, shown with { Lines = [] }))
        {
            Assert.Equal("lines", (await StockOperationTestData.FieldErrorAsync(empty)).Field);
        }

        using (var keyless = await admin.DispatchTransferAsync(id, shown with { IdempotencyKey = " " }))
        {
            Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(keyless)).Field);
        }

        await admin.DispatchedAsync(id);
        using var second = await admin.DispatchTransferAsync(id, shown with { IdempotencyKey = Key });
        Assert.Equal((HttpStatusCode.Conflict, TransferService.AlreadyLeftMessage), (second.StatusCode, await TitleAsync(second)));
    }

    [Fact]
    public async Task No_more_is_taken_over_than_is_on_the_way()
    {
        var (route, product) = await PickedAsync(4, 4);
        var (admin, id, condition) = (route.Source.Admin, route.Document.Id, (await route.ReadAsync()).Goods[0].ConditionId);
        ReceiveTransferRequest Take(decimal quantity, string? key = "") => new(key == string.Empty ? Key : key, [new TransferGoodsLine(product, condition, quantity)]);

        using (var early = await admin.ReceiveTransferAsync(id, Take(1)))
        {
            Assert.Equal((HttpStatusCode.Conflict, TransferService.NothingOnTheWayMessage), (early.StatusCode, await TitleAsync(early)));
        }

        await admin.DispatchedAsync(id);
        await admin.TakenOverAsync(id, new TransferGoodsLine(product, condition, 1));
        using (var over = await admin.ReceiveTransferAsync(id, Take(4)))
        {
            var problem = await StockOperationTestData.ProblemAsync(over);
            Assert.Equal((HttpStatusCode.Conflict, "En çok 3 yolda.", "lines[0].quantity", 3m),
                (over.StatusCode, problem.GetProperty("title").GetString(), problem.GetProperty("field").GetString(), problem.GetProperty("available").GetDecimal()));
        }

        foreach (var (form, field) in new[]
        {
            (Take(0), "lines[0].quantity"), (Take(1, null), "idempotencyKey"), (new ReceiveTransferRequest(Key, []), "lines"), (new ReceiveTransferRequest(Key, null), "lines"),
        })
        {
            using var wrong = await admin.ReceiveTransferAsync(id, form);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(wrong)).Field);
        }

        Assert.Equal((3m, 1m), (await route.AtSourceAsync(product, BinKind.InTransit), await route.AtTargetAsync(product)));
        await admin.TakenOverAsync(id);
        using var after = await admin.ReceiveTransferAsync(id, Take(1));
        Assert.Equal((HttpStatusCode.Conflict, TransferService.NothingOnTheWayMessage), (after.StatusCode, await TitleAsync(after)));
    }

    [Fact]
    public async Task A_form_sent_again_gets_its_first_answer_whatever_happened_since()
    {
        var (route, product) = await PickedAsync(5, 5);
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var departure = (await route.ReadAsync()).Departure();
        async Task<TransferOperationResult> ReadAsync(Task<HttpResponseMessage> sending)
        {
            using var response = await sending;
            return await PickingTestData.ReadAsync<TransferOperationResult>(response);
        }

        var sent = await ReadAsync(admin.DispatchTransferAsync(id, departure));
        var arrival = sent.Transfer.Arrival();
        var taken = await ReadAsync(admin.ReceiveTransferAsync(id, arrival));
        var sentAgain = await ReadAsync(admin.DispatchTransferAsync(id, departure));
        var takenAgain = await ReadAsync(admin.ReceiveTransferAsync(id, arrival));

        Assert.Equal((sent.Operation.MovementId, true, TransferStatus.Received), (sentAgain.Operation.MovementId, sentAgain.Operation.AlreadyPosted, sentAgain.Transfer.Header.Status));
        Assert.Equal((taken.Operation.MovementId, true), (takenAgain.Operation.MovementId, takenAgain.Operation.AlreadyPosted));
        Assert.Equal(5m, await route.AtTargetAsync(product));
        using var otherBody = await admin.ReceiveTransferAsync(id, arrival with { Lines = [arrival.Lines![0] with { Quantity = 1 }] });
        using var otherStep = await admin.DispatchTransferAsync(id, departure with { IdempotencyKey = arrival.IdempotencyKey });
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (otherBody.StatusCode, otherStep.StatusCode));
        Assert.Equal((StockPosting.KeyReusedMessage, StockPosting.KeyReusedMessage), (await TitleAsync(otherBody), await TitleAsync(otherStep)));
    }

    /// <summary>
    /// The batch keeps its goods receipt (K13), so the receiver's own putaway list takes the goods, and the receipt that brought
    /// them, shelved long ago, does not wait to be shelved again (D-7).
    /// </summary>
    [Fact]
    public async Task Goods_taken_over_wait_for_the_receivers_putaway_list_and_not_for_the_senders_receipt()
    {
        var route = await RouteAsync();
        var (source, admin) = (route.Source, route.Source.Admin);
        var product = await source.BearingAsync();
        var receipt = await admin.ControlledAsync(await admin.ReceiptWithAsync(source, ReceiptTestData.Line(product.Id, 4, 4, 0)));
        async Task<(ShelvingState, ShelvingState)> ShelvingAsync()
        {
            var listed = await System.Net.Http.Json.HttpClientJsonExtensions.GetFromJsonAsync<ReceiptList>(
                admin, $"/api/receipts?branchId={source.Branch.Id}&state=all", TestContext.Current.CancellationToken);
            return ((await admin.ReceiptAsync(receipt.Id)).Shelving, Assert.Single(listed!.Items).Shelving);
        }

        Assert.Equal((ShelvingState.Waiting, ShelvingState.Waiting), await ShelvingAsync());
        var list = await admin.OpenedAsync(PutawayTestData.Open(source));
        await admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, source.Bin("A-01").Id, 4);
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 4)));
        await route.PickedAsync(product.Id, 4);
        await admin.DispatchedAsync(route.Document.Id);
        await admin.TakenOverAsync(route.Document.Id);

        Assert.Equal((ShelvingState.Shelved, ShelvingState.Shelved), await ShelvingAsync());
        var there = await admin.OpenedAsync(PutawayTestData.Open(route.Target));
        Assert.Equal((product.Id, 4m), (Assert.Single(there.Lines).ProductId, there.Lines[0].Planned));
        await admin.ShelvedAsync(there.Header.Id, there.Lines[0].Id, route.Target.Bin("B-01").Id, 4);
        Assert.Equal(4m, await route.Target.QuantityAsync(product.Id, "B-01"));
        Assert.Equal((ShelvingState.Shelved, ShelvingState.Shelved), await ShelvingAsync());
    }
}
