using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-06, K10, K11, K13b: a pick list for a transfer, its goods in Gidecekler, and their way back to a shelf.</summary>
public sealed class TransferPickingTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<TransferRoute> RouteAsync() => TransferRoute.CreateAsync(factory);

    /// <summary>A transfer of one product with that much of it on A-01.</summary>
    private async Task<(TransferRoute Route, Guid Product, TransferDetail Transfer)> OpenedAsync(decimal stock, decimal wanted)
    {
        var route = await RouteAsync();
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", stock);
        var transfer = await route.OpenedAsync(new TransferProduct(product.Id, wanted));
        return (route.For(transfer), product.Id, transfer);
    }

    [Fact]
    public async Task A_list_plans_what_the_transfer_asks_for_and_names_where_it_goes()
    {
        var (route, product, transfer) = await OpenedAsync(5, 8);
        var admin = route.Source.Admin;

        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);

        Assert.Equal((new DocumentRef(DocumentKind.Transfer, transfer.Header.Id), transfer.Header.Code, "→ " + route.Target.Branch.Code, route.Source.Branch.Id, true),
            (list.Header.SourceDocument, list.Header.SourceCode, list.Header.PartyName, list.Header.BranchId, list.CanPick));
        Assert.Equal((null, OrderPriority.Normal), (list.Header.DeliveryDate, list.Header.Priority));
        // What no shelf has is a line of its own: "Raf seçin".
        Assert.Equal([("A-01", 5m), (null, 3m)], list.Lines.Select(l => (l.SuggestedBinCode, l.Planned)));
        Assert.Equal([list.Header.Id], (await admin.PickListsAsync($"branchId={route.Source.Branch.Id}&q={transfer.Header.Code.ToLowerInvariant()}")).Items.Select(l => l.Id));
        Assert.Equal(new OpenPickList(list.Header.Id, list.Header.Code), (await route.ReadAsync()).OpenPickList);

        // Nothing is held until it is picked.
        Assert.Equal([5m], await route.Source.AssertAllocationsAsync(product));
        Assert.Equal(5m, await route.AtSourceAsync(product, BinKind.Shelf));
    }

    [Fact]
    public async Task Picking_moves_the_goods_into_Gidecekler_under_the_transfer_until_all_of_it_is_there()
    {
        var (route, product, transfer) = await OpenedAsync(10, 8);
        var admin = route.Source.Admin;
        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);
        var line = list.Lines.Single().Id;
        var form = new PickRequest(Key, [new PickLineRequest(line, route.Source.Bin("A-01").Id, 3)]);

        using var first = await admin.PickAsync(list.Header.Id, form);
        using var again = await admin.PickAsync(list.Header.Id, form);
        var (picked, replay) = (await PickingTestData.ReadAsync<PickResult>(first), await PickingTestData.ReadAsync<PickResult>(again));
        Assert.Equal((picked.Operation.MovementId, true), (replay.Operation.MovementId, replay.Operation.AlreadyPosted));
        var movement = await route.Source.MovementAsync(picked.Operation.MovementId);
        Assert.Equal((MovementKind.Pick, DocumentKind.Transfer, transfer.Header.Id), (movement.Kind, movement.DocumentKind, movement.DocumentId));
        Assert.Equal((3m, 5m), (picked.List.Lines.Single().Picked, picked.List.Lines.Single().Remaining));
        Assert.Equal((3m, 7m), (await route.AtSourceAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.Shelf)));

        var done = await admin.PickedAsync(list.Header.Id, new PickLineRequest(line, route.Source.Bin("A-01").Id, 5));
        Assert.Equal((false, PickCloseKind.Completed), (done.List.Header.IsOpen, done.List.Header.CloseKind));
        Assert.Null((await route.ReadAsync()).OpenPickList);
        Assert.Equal(8m, Assert.Single((await route.ReadAsync()).Lines).InOutgoing);
        using var nothingLeft = await admin.OpenTransferListAsync(transfer.Header.Id);
        Assert.Equal(("transferId", PickSources.TransferPickedMessage), await StockOperationTestData.FieldErrorAsync(nothingLeft));
    }

    [Fact]
    public async Task A_list_is_opened_for_one_open_order_or_transfer_and_only_one_at_a_time()
    {
        var (route, product, transfer) = await OpenedAsync(5, 2);
        var admin = route.Source.Admin;
        var (id, key) = (transfer.Header.Id, Key);
        var order = (await route.Source.OrderedAsync((product, 1))).Header.Id;

        foreach (var request in new[] { new OpenPickListRequest(Key), new OpenPickListRequest(Key, order, TransferId: id) })
        {
            using var response = await admin.PostAsJsonAsync("/api/picking", request, Ct);
            Assert.Equal(("orderId", PickListService.OneSourceMessage), await StockOperationTestData.FieldErrorAsync(response));
        }

        using var unknown = await admin.OpenTransferListAsync(Guid.NewGuid());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);

        var list = await admin.TransferListOpenedAsync(id, key);
        using var again = await admin.OpenTransferListAsync(id, key);
        using var second = await admin.OpenTransferListAsync(id);
        using var reused = await admin.OpenPickListAsync(order, key);
        Assert.Equal((HttpStatusCode.OK, list.Header.Id), (again.StatusCode, (await PickingTestData.ReadAsync<PickListDetail>(again)).Header.Id));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (second.StatusCode, reused.StatusCode));
        var problem = await StockOperationTestData.ProblemAsync(second);
        Assert.Equal($"Bu transferin açık toplama listesi var: {list.Header.Code}", problem.GetProperty("title").GetString());
        Assert.Equal(list.Header.Id, problem.GetProperty("list").GetProperty("id").GetGuid());

        using (await admin.CancelTransferAsync(id, "Vazgeçildi"))
        {
        }

        using var closed = await admin.OpenTransferListAsync(id);
        Assert.Equal(("transferId", PickSources.TransferClosedMessage), await StockOperationTestData.FieldErrorAsync(closed));
    }

    [Fact]
    public async Task Cancelling_closes_the_open_list_and_a_transfer_that_left_takes_no_more()
    {
        var (route, product, transfer) = await OpenedAsync(5, 4);
        var admin = route.Source.Admin;
        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);
        using (var cancelled = await admin.CancelTransferAsync(transfer.Header.Id, "Vazgeçildi"))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        // From the tables: a read of either through the API would close the list too, only later.
        var (closed, transferRow) = await route.Source.InventoryAsync(db => Task.FromResult((
            db.PickLists.Single(l => l.Id == list.Header.Id), db.Transfers.Single(t => t.Id == transfer.Header.Id))));
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal<(PickCloseKind?, DateTimeOffset?)>((PickCloseKind.SourceDone, transferRow.CancelledAt), (closed.CloseKind, closed.ClosedAt));
        using var late = await admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 1));
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);

        // A picking refused by the goods in Gidecekler leaves the list as it was.
        var other = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        var kept = await admin.TransferListOpenedAsync(other.Document.Id);
        await admin.PickedAsync(kept.Header.Id, new PickLineRequest(kept.Lines[0].Id, route.Source.Bin("A-01").Id, 1));
        using var refused = await admin.CancelTransferAsync(other.Document.Id, "Vazgeçildi");
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.True((await admin.PickListAsync(kept.Header.Id)).Header.IsOpen);
    }

    [Fact]
    public async Task The_document_step_holds_a_picking_to_what_is_still_asked_for()
    {
        var (route, product, transfer) = await OpenedAsync(10, 4);
        var admin = route.Source.Admin;
        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);

        // Goods that came into Gidecekler outside the list count: the list planned four, only one is still wanted.
        await route.PickedAsync(product, 3);
        using var over = await admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 2));

        var problem = await StockOperationTestData.ProblemAsync(over);
        Assert.Equal((HttpStatusCode.Conflict, PickSources.TransferOverMessage), (over.StatusCode, problem.GetProperty("title").GetString()));
        Assert.Equal(("lines[0].quantity", 1m), (problem.GetProperty("field").GetString(), problem.GetProperty("available").GetDecimal()));
        await admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 1));
        Assert.Equal(4m, await route.AtSourceAsync(product, BinKind.Outgoing));
    }

    /// <summary>Left over from T2-03: a transfer has no allocation of its own and no right to an order's.</summary>
    [Fact]
    public async Task Goods_allocated_to_an_order_are_refused_without_the_override_and_taken_from_the_order_with_it()
    {
        var (route, product, transfer) = await OpenedAsync(5, 3);
        var order = (await route.Source.OrderedAsync((product, 4))).Header;
        var list = await route.Source.Admin.TransferListOpenedAsync(transfer.Header.Id);
        PickRequest Form(bool overrides) => new(Key, [new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3)], overrides);
        using var picker = await route.Source.OperatorAsync(PickingTestData.Picker);

        using var refused = await route.Source.Admin.PickAsync(list.Header.Id, Form(overrides: false));
        using var noRight = await picker.PickAsync(list.Header.Id, Form(overrides: true));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Forbidden), (refused.StatusCode, noRight.StatusCode));
        var problem = await StockOperationTestData.ProblemAsync(refused);
        Assert.Equal((1m, order.Code), (problem.GetProperty("available").GetDecimal(), Assert.Single(problem.GetProperty("orders").EnumerateArray()).GetProperty("code").GetString()));

        using var taken = await route.Source.Admin.PickAsync(list.Header.Id, Form(overrides: true));
        await PickingTestData.ReadAsync<PickResult>(taken);
        Assert.Equal((2m, 2m), ((await route.Source.Admin.ReservationAsync(order.Id)).State().Allocated, (await route.Source.Admin.ReservationAsync(order.Id)).State().Waiting));
        await route.Source.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task A_picking_undone_opens_its_list_again()
    {
        var (route, product, transfer) = await OpenedAsync(5, 4);
        var admin = route.Source.Admin;
        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);
        var picked = await admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 4));
        Assert.False(picked.List.Header.IsOpen);

        await route.Source.ReverseByApiAsync(picked.Operation.MovementId);

        // Read from the table: the undoing itself repaired it, not this look at it.
        Assert.Null(await route.Source.InventoryAsync(db => Task.FromResult(db.PickLists.Single(l => l.Id == list.Header.Id).CloseKind)));
        var after = await admin.PickListAsync(list.Header.Id);
        Assert.Equal((true, 0m, 4m, true), (after.Header.IsOpen, after.Lines[0].Picked, after.Lines[0].Remaining, after.Lines[0].Parts.Single().IsReversed));
        Assert.Equal(5m, await route.AtSourceAsync(product, BinKind.Shelf));
    }

    /// <summary>
    /// The list counts what it picked, not what lies in Gidecekler: left open it would call the transfer picked with less than was
    /// asked for (E-1). The return closes it, and what is wanted again gets a list of its own.
    /// </summary>
    [Fact]
    public async Task Goods_taken_back_close_the_open_list_and_a_new_one_plans_all_that_is_left()
    {
        var (route, product, transfer) = await OpenedAsync(5, 5);
        var admin = route.Source.Admin;
        var (id, shelf) = (transfer.Header.Id, route.Source.Bin("A-01").Id);
        var list = await admin.TransferListOpenedAsync(id);
        await admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, shelf, 3));
        using (var tooMuch = await admin.ReturnTransferAsync(id, new ReturnTransferRequest(Key, [new TransferReturnLine(product, 4, shelf)])))
        {
            Assert.Equal(HttpStatusCode.Conflict, tooMuch.StatusCode);
        }

        Assert.Null((await RowAsync()).ClosedAt); // a return that was not written leaves it open
        var form = new ReturnTransferRequest(Key, [new TransferReturnLine(product, 2, shelf)]);
        using var returned = await admin.ReturnTransferAsync(id, form);

        var back = await PickingTestData.ReadAsync<TransferOperationResult>(returned);
        Assert.Null(back.Transfer.OpenPickList);
        var (closed, movement) = (await RowAsync(), await route.Source.MovementAsync(back.Operation.MovementId));
        Assert.NotNull(closed.ClosedAt);
        Assert.Equal<(PickCloseKind?, string?, Guid?)>((PickCloseKind.Manual, "Mal rafa geri alındı.", movement.CreatedBy), (closed.CloseKind, closed.CloseReason, closed.ClosedBy));

        var next = await admin.TransferListOpenedAsync(id);
        Assert.Equal(4m, Assert.Single(next.Lines).Planned);
        using var again = await admin.ReturnTransferAsync(id, form); // the same form answers from what it wrote
        Assert.True((await PickingTestData.ReadAsync<TransferOperationResult>(again)).Operation.AlreadyPosted);
        Assert.Equal(next.Header.Id, (await route.ReadAsync()).OpenPickList!.Id);
        await admin.PickedAsync(next.Header.Id, new PickLineRequest(next.Lines[0].Id, shelf, 4));
        Assert.Equal(5m, await route.AtSourceAsync(product, BinKind.Outgoing));
        Assert.Equal<(PickCloseKind?, DateTimeOffset?)>((PickCloseKind.Manual, closed.ClosedAt), ((await RowAsync()).CloseKind, (await RowAsync()).ClosedAt));

        Task<PickList> RowAsync() => route.Source.InventoryAsync(db => Task.FromResult(db.PickLists.Single(l => l.Id == list.Header.Id)));
    }

    [Fact]
    public async Task Goods_go_back_to_the_shelf_named_and_then_the_transfer_can_be_cancelled()
    {
        var (route, product, transfer) = await OpenedAsync(5, 4);
        var admin = route.Source.Admin;
        var (id, shelf) = (transfer.Header.Id, route.Source.Bin("A-02").Id);
        await route.PickedAsync(product, 4);
        var form = new ReturnTransferRequest(Key, [new TransferReturnLine(product, 3, shelf)], "Fazla");

        using var returned = await admin.ReturnTransferAsync(id, form);
        using var again = await admin.ReturnTransferAsync(id, form);
        using var changed = await admin.ReturnTransferAsync(id, form with { Lines = [new TransferReturnLine(product, 1, shelf)] });
        using var tooMuch = await admin.ReturnTransferAsync(id, new ReturnTransferRequest(Key, [new TransferReturnLine(product, 2, shelf)]));

        var result = await PickingTestData.ReadAsync<TransferOperationResult>(returned);
        Assert.Equal((1m, false), (Assert.Single(result.Transfer.Lines).InOutgoing!.Value, result.Operation.AlreadyPosted));
        var replay = await PickingTestData.ReadAsync<TransferOperationResult>(again);
        Assert.Equal((result.Operation.MovementId, true), (replay.Operation.MovementId, replay.Operation.AlreadyPosted));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (changed.StatusCode, tooMuch.StatusCode));
        Assert.Equal(1m, (await StockOperationTestData.ProblemAsync(tooMuch)).GetProperty("available").GetDecimal());
        var movement = await route.Source.MovementAsync(result.Operation.MovementId);
        Assert.Equal((MovementKind.Unreserve, DocumentKind.Transfer, id, "Fazla"), (movement.Kind, movement.DocumentKind, movement.DocumentId, movement.Note));
        Assert.Equal(3m, await route.Source.QuantityAsync(product, "A-02"));

        using (var rest = await admin.ReturnTransferAsync(id, new ReturnTransferRequest(Key, [new TransferReturnLine(product, 1, shelf)])))
        {
            Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        }

        using var cancelled = await admin.CancelTransferAsync(id, "Vazgeçildi");
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        // The same form is still answered with what it wrote; a new one finds the transfer closed.
        using var replayed = await admin.ReturnTransferAsync(id, form);
        using var closed = await admin.ReturnTransferAsync(id, new ReturnTransferRequest(Key, [new TransferReturnLine(product, 1, shelf)]));
        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Conflict), (replayed.StatusCode, closed.StatusCode));
        Assert.Equal(TransferService.NotPreparingMessage, (await StockOperationTestData.ProblemAsync(closed)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task A_return_names_a_shelf_of_the_sender_and_is_the_senders()
    {
        var (route, product, transfer) = await OpenedAsync(5, 4);
        var id = transfer.Header.Id;
        await route.PickedAsync(product, 4);
        ReturnTransferRequest To(Guid bin) => new(Key, [new TransferReturnLine(product, 1, bin)]);
        async Task<string> FieldAsync(ReturnTransferRequest form)
        {
            using var response = await route.Source.Admin.ReturnTransferAsync(id, form);
            return (await StockOperationTestData.FieldErrorAsync(response)).Field;
        }

        Assert.Equal("lines", await FieldAsync(new ReturnTransferRequest(Key, null)));
        Assert.Equal("idempotencyKey", await FieldAsync(To(route.Source.Bin("A-01").Id) with { IdempotencyKey = null }));
        Assert.Equal("lines[0].toBinId", await FieldAsync(To(route.Target.Bin("B-01").Id)));
        Assert.Equal("lines[0].toBinId", await FieldAsync(To(route.Source.Area(BinKind.Damaged).Id)));
        Assert.Equal("lines[0].toBinId", await FieldAsync(To(Guid.NewGuid())));

        string[] sender = [TransferPermissions.View, TransferPermissions.Create];
        using var viewer = await route.Source.OperatorAsync([TransferPermissions.View]);
        using var receiver = await route.Target.OperatorAsync(sender);
        using var watcher = await route.Source.OperatorAsync(sender, BranchAccessLevel.View);
        foreach (var client in new[] { viewer, receiver, watcher })
        {
            using var refused = await client.ReturnTransferAsync(id, To(route.Source.Bin("A-01").Id));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        using var worker = await route.Source.OperatorAsync(sender);
        using var returned = await worker.ReturnTransferAsync(id, To(route.Source.Bin("A-01").Id));
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
    }

    [Fact]
    public async Task Gidecekler_lists_the_transfers_whose_goods_wait_for_the_vehicle_at_the_sender_only()
    {
        var route = await RouteAsync();
        var source = route.Source;
        var product = await source.BearingAsync();
        await source.ReceiveAsync(product.Id, "A-01", 6, condition: source.Boxed);
        await source.ReceiveAsync(product.Id, "A-01", 6, condition: source.Open);
        var (waiting, empty) = (await route.OpenedAsync(new TransferProduct(product.Id, 9)), await route.OpenedAsync(new TransferProduct(product.Id, 1)));
        await route.For(waiting).PickedAsync(product.Id, 8);
        async Task<OutgoingTransferPage> PageAsync(HttpClient client, string query = "") =>
            (await client.GetFromJsonAsync<OutgoingTransferPage>("/api/transfers/outgoing" + query, Ct))!;

        var page = await PageAsync(source.Admin, $"?branchId={source.Branch.Id}");

        var item = Assert.Single(page.Items);
        Assert.Equal((1, waiting.Header.Id, waiting.Header.Code, source.Branch.Code, route.Target.Branch.Id, route.Target.Branch.Code, 8m),
            (page.Total, item.TransferId, item.Code, item.SourceBranchCode, item.TargetBranchId, item.TargetBranchCode, item.Outgoing));
        // By condition: that is what the vehicle's form will name (K8).
        Assert.Equal(8m, item.Lines.Sum(l => l.Quantity));
        Assert.Equal(new[] { "Açık", "Kutulu" }, item.Lines.Select(l => l.ConditionName).Order(StringComparer.Ordinal));
        Assert.All(item.Lines, l => Assert.Equal((product.Id, product.InternalCode, source.Piece.Name), (l.ProductId, l.InternalCode, l.BaseUnitName)));
        Assert.Empty((await PageAsync(source.Admin, $"?branchId={route.Target.Branch.Id}")).Items);
        Assert.Empty((await PageAsync(source.Admin, $"?q={empty.Header.Code}")).Items);
        Assert.Single((await PageAsync(source.Admin, $"?q={waiting.Header.Code.ToLowerInvariant()}")).Items);

        using var there = await route.Target.OperatorAsync([TransferPermissions.View]);
        Assert.Empty((await PageAsync(there)).Items);
        using var foreign = await there.GetAsync($"/api/transfers/outgoing?branchId={source.Branch.Id}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, foreign.StatusCode);

        // The orders' part of the screen does not change.
        using var orders = await source.Admin.GetAsync($"/api/orders/outgoing?branchId={source.Branch.Id}", Ct);
        Assert.Equal(0, (await PickingTestData.ReadAsync<OutgoingOrderPage>(orders)).Total);

        await route.For(waiting).SentAsync(product.Id, 8);
        Assert.Empty((await PageAsync(source.Admin, $"?branchId={source.Branch.Id}")).Items);
    }

    /// <summary>K15: the list is the sender's; the other end sees neither it nor its number.</summary>
    [Fact]
    public async Task The_receiving_end_does_not_see_the_pick_list()
    {
        var (route, _, transfer) = await OpenedAsync(5, 4);
        var list = await route.Source.Admin.TransferListOpenedAsync(transfer.Header.Id);
        string[] viewer = [TransferPermissions.View, PickListPermissions.View];
        using var there = await route.Target.OperatorAsync(viewer);
        using var here = await route.Source.OperatorAsync(viewer);
        using var noLists = await route.Source.OperatorAsync([TransferPermissions.View]);

        Assert.Null((await there.TransferAsync(transfer.Header.Id)).OpenPickList);
        Assert.Null((await noLists.TransferAsync(transfer.Header.Id)).OpenPickList);
        Assert.Equal(list.Header.Id, (await here.TransferAsync(transfer.Header.Id)).OpenPickList!.Id);
        using var refused = await there.GetAsync($"/api/picking/{list.Header.Id}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task A_mark_and_the_files_name_the_transfer_as_the_document()
    {
        var (route, _, transfer) = await OpenedAsync(5, 4);
        var admin = route.Source.Admin;
        var list = await admin.TransferListOpenedAsync(transfer.Header.Id);
        await admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], route.Source.Bin("A-01").Id);

        var row = Assert.Single((await admin.GetFromJsonAsync<MissingList>($"/api/counts/missing?branchId={route.Source.Branch.Id}", Ct))!.Items);
        Assert.Equal((list.Header.SourceDocument, transfer.Header.Code, list.Header.Code), (row.SourceDocument, row.SourceCode, row.ListCode));
        foreach (var file in new[] { "toplama-listeleri", "toplama-satirlari", "bulunamayanlar" })
        {
            var (rows, _) = await ReportExportTests.FileAsync(admin, file, $"branchId={route.Source.Branch.Id}");
            Assert.Equal([transfer.Header.Code], ReportExportTests.Column(rows, "Belge no"));
        }
    }
}
