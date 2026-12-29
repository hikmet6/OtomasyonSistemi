using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using static Otomasyon.IntegrationTests.ReportExportTests;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-09, K1 and K6: "Rafa geri alınacak" lists what lies in the areas of documents that do not want it any more, by batch, condition
/// and the shelf it came from, to whoever may put it back.
/// </summary>
public sealed class PutBackListTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");

    private static async Task<IReadOnlyList<PutBackDocument>> ListAsync(HttpClient client, Guid? branchId) =>
        (await client.GetFromJsonAsync<PutBackList>($"/api/put-back" + (branchId is { } id ? $"?branchId={id}" : string.Empty), Ct))!.Documents;

    private static async Task<int> CountAsync(HttpClient client, Guid? branchId) =>
        (await client.GetFromJsonAsync<PutBackSummary>($"/api/put-back/summary" + (branchId is { } id ? $"?branchId={id}" : string.Empty), Ct))!.Documents;

    private static async Task<IReadOnlyList<PutBackDocument>> ListAsync(StockWorld world)
    {
        var documents = await ListAsync(world.Admin, world.Branch.Id);
        Assert.Equal(documents.Count, await CountAsync(world.Admin, world.Branch.Id));
        return documents;
    }

    /// <summary>What of a row matters: quantity, previous shelf, suggested shelf, why another one is suggested.</summary>
    private static (decimal Quantity, string? Previous, string? Suggested, string? Reason) Of(PutBackRow row) =>
        (row.Quantity, row.PreviousBinCode, row.SuggestedBinCode, row.Reason);

    private static Task<OrderOperationResult> PutAsync(StockWorld world, Guid order, PutBackRow row, decimal quantity, string bin) =>
        world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(row.ProductId, quantity, world.Bin(bin).Id)
        {
            FromBatchId = row.BatchId, FromConditionId = row.ConditionId,
        }]) { OnlyUnwanted = true });

    /// <summary>Two of one batch from A-01, then three of it from A-02; all wanted.</summary>
    private static async Task<(Guid Product, Guid Order)> FromTwoShelvesAsync(StockWorld world)
    {
        var product = (await world.BearingAsync()).Id;
        var batch = (await world.ReceiveAsync(product, "A-01", 5)).Lines[0].BatchId;
        await world.PostedAsync(new PostingRequest(MovementKind.Move, [new PostingLine(product, 3, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        Assert.All(await world.QuantsAsync(product), q => Assert.Equal(batch, q.BatchId));
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        foreach (var line in list.Lines.OrderBy(l => l.SuggestedBinCode, StringComparer.Ordinal))
        {
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, line.SuggestedBinId!.Value, line.Planned));
        }

        return (product, order);
    }

    /// <summary>F-1, F-6: a row for each shelf the goods came from; what went back to one is not offered from it again.</summary>
    [Fact]
    public async Task Goods_from_two_shelves_are_two_rows_and_a_shelf_that_got_its_goods_back_is_done()
    {
        var world = await WorldAsync();
        var (product, order) = await FromTwoShelvesAsync(world);
        Assert.Empty(await ListAsync(world));

        var cancelled = await world.CancelledAsync(order);

        var document = Assert.Single(await ListAsync(world));
        Assert.Equal(
            (cancelled.Header.DocumentKind, order, cancelled.Header.Code, world.Branch.Code, true, cancelled.Header.PartyName, (string?)null),
            (document.Kind, document.Id, document.Code, document.BranchCode, document.IsCancelled, document.PartyName, document.OrderCode));
        Assert.Equal([(3m, "A-02", "A-02", null), (2m, "A-01", "A-01", null)], document.Rows.Select(Of));
        Assert.All(document.Rows, r => Assert.Equal(
            (product, world.Boxed, true, false), (r.ProductId, r.ConditionId, r.TracksCondition, r.BaseUnitAllowsFraction)));

        // The later shelf first: its goods are not offered from it once more.
        await PutAsync(world, order, document.Rows[0], 2, "A-02");
        Assert.Equal([(1m, "A-02", "A-02", null), (2m, "A-01", "A-01", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));

        // Put on another shelf than the one it came from, the row on top is taken as done.
        await PutAsync(world, order, document.Rows[0], 1, "A-03");
        Assert.Equal([(2m, "A-01", "A-01", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));
        await PutAsync(world, order, document.Rows[1], 2, "A-01");
        Assert.Empty(await ListAsync(world));
    }

    /// <summary>F-3, F-4: of a lowered order only what is over, from the shelf it was taken from last; raised again there is nothing.</summary>
    [Fact]
    public async Task Of_a_lowered_order_only_what_is_over_goes_back()
    {
        var world = await WorldAsync();
        var (product, order) = await FromTwoShelvesAsync(world);
        await world.QuantitySetAsync(order, product, 1);

        var document = Assert.Single(await ListAsync(world));
        Assert.False(document.IsCancelled);
        Assert.Equal([(3m, "A-02", "A-02", null), (1m, "A-01", "A-01", null)], document.Rows.Select(Of));

        await world.QuantitySetAsync(order, product, 5);
        Assert.Empty(await ListAsync(world));
    }

    /// <summary>F-9: goods an undone put-back brought back wait again, for the shelf they came from.</summary>
    [Fact]
    public async Task An_undone_put_back_waits_again_for_the_shelf_the_goods_came_from()
    {
        var world = await WorldAsync();
        var (_, order) = await FromTwoShelvesAsync(world);
        await world.CancelledAsync(order);
        var row = Assert.Single(await ListAsync(world)).Rows[0];

        var back = await PutAsync(world, order, row, 3, "A-02");
        Assert.Equal([(2m, "A-01", "A-01", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));
        await world.ReverseByApiAsync(back.Operation!.MovementId);

        Assert.Equal([(3m, "A-02", "A-02", null), (2m, "A-01", "A-01", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));
    }

    /// <summary>Goods put on another shelf and picked again from there came from that one: what went back before a pick says nothing of it.</summary>
    [Fact]
    public async Task Goods_picked_again_from_the_shelf_they_were_put_on_name_that_shelf()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 5, world.Bin("A-02").Id)]));
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-02").Id, 5));

        await world.CancelledAsync(order);

        Assert.Equal([(5m, "A-02", "A-02", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));
        Assert.Equal("A-02", (await world.Admin.ReservationAsync(order)).Lines.Single().SuggestedReturnBinCode);
    }

    /// <summary>A form that names no shelf goes where the page suggests the first row of the product goes, also when the last shelf has its goods back.</summary>
    [Fact]
    public async Task A_form_without_a_shelf_and_the_rows_suggest_the_same_one()
    {
        var world = await WorldAsync();
        var (product, order) = await FromTwoShelvesAsync(world);
        await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, world.Bin("A-02").Id)]));

        var detail = await world.Admin.ReservationAsync(order);
        Assert.Equal([(2m, "A-01", "A-01", null)], detail.Held.Select(Of));
        Assert.Equal("A-01", detail.Lines.Single(l => l.ProductId == product).SuggestedReturnBinCode);

        var form = new ReturnOrderRequest(Key);
        await world.Admin.ActedAsync(order, "return", form);
        Assert.Equal(2m, await world.QuantityAsync(product, "A-01"));
        Assert.True((await world.Admin.ActedAsync(order, "return", form)).Operation!.AlreadyPosted);
    }

    /// <summary>A pick that was undone put its goods on their shelf already: what is left came from the other one.</summary>
    [Fact]
    public async Task An_undone_pick_names_no_shelf()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        await world.PostedAsync(new PostingRequest(MovementKind.Move, [new PostingLine(product, 3, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        PickLineRequest From(string bin) => new(list.Lines.Single(l => l.SuggestedBinCode == bin).Id, world.Bin(bin).Id, 2);
        await world.Admin.PickedAsync(list.Header.Id, From("A-02"));
        var last = await world.Admin.PickedAsync(list.Header.Id, From("A-01"));
        await world.ReverseByApiAsync(last.Operation.MovementId);
        await world.CancelledAsync(order);

        Assert.Equal([(2m, "A-02", "A-02", null)], Assert.Single(await ListAsync(world)).Rows.Select(Of));
    }

    /// <summary>Another batch or condition is a row of its own, each with the shelf it lay on.</summary>
    [Fact]
    public async Task Each_batch_and_condition_has_its_own_shelf()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 1, new DateOnly(2026, 1, 5), world.Boxed);
        await world.ReceiveAsync(product, "A-02", 2, new DateOnly(2026, 3, 7), world.Boxed);
        await world.ReceiveAsync(product, "A-03", 4, new DateOnly(2026, 3, 7), world.Open);
        var order = (await world.OrderedAsync((product, 7))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        foreach (var line in list.Lines)
        {
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, line.SuggestedBinId!.Value, line.Planned));
        }

        await world.CancelledAsync(order);

        Assert.Equal(
            [(1m, "A-01", new DateOnly(2026, 1, 5), world.Boxed), (2m, "A-02", new DateOnly(2026, 3, 7), world.Boxed), (4m, "A-03", new DateOnly(2026, 3, 7), world.Open)],
            Assert.Single(await ListAsync(world)).Rows.OrderBy(r => r.PreviousBinCode, StringComparer.Ordinal).Select(r => (r.Quantity, r.PreviousBinCode, r.ReceiptDate, r.ConditionId)));
    }

    /// <summary>F-7: a shelf that takes no goods is named with why, and Gelenler is suggested.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shelf_that_takes_no_goods_is_not_suggested(bool counted)
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(2, 3);
        await world.CancelledAsync(order);
        if (counted)
        {
            await world.Admin.StartedAsync(world.Bin("A-01").Id);
        }
        else
        {
            await world.SetInactiveByHandAsync("A-01");
        }

        Assert.Equal([(2m, "A-01", BinAreas.IncomingCode, counted ? "A-01 sayımda" : "A-01 pasif")], Assert.Single(await ListAsync(world)).Rows.Select(Of));
        Assert.False(Assert.Single(await ListAsync(world)).Rows[0].SuggestedBlocked); // Gelenler takes them
    }

    /// <summary>F-20 (T2-10): Gelenler takes no goods while it is counted, and a row that has no other place says so.</summary>
    [Fact]
    public async Task While_Gelenler_is_counted_a_row_that_leads_there_says_so()
    {
        var world = await WorldAsync();
        var fromShelf = await world.PickedOrderAsync(2, 3);
        await world.CancelledAsync(fromShelf.Order);
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 4);
        var order = (await world.OrderedAsync((product, 4))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Incoming(), 4));
        await world.CancelledAsync(order);
        await world.Admin.StartedAsync(world.Incoming());

        async Task<Dictionary<Guid, (decimal, string?, string?, string?)>> RowsAsync() =>
            (await ListAsync(world)).SelectMany(d => d.Rows).ToDictionary(r => r.ProductId, Of);
        Assert.Equal((4m, BinAreas.IncomingCode, BinAreas.IncomingCode, "Gelenler sayımda"), (await RowsAsync())[product]);
        Assert.Equal((2m, "A-01", "A-01", null), (await RowsAsync())[fromShelf.Product]);
        Assert.False((await ListAsync(world)).SelectMany(d => d.Rows).Single(r => r.ProductId == fromShelf.Product).SuggestedBlocked);

        await world.Admin.StartedAsync(world.Bin("A-01").Id);
        Assert.Equal((2m, "A-01", BinAreas.IncomingCode, "A-01 sayımda, Gelenler sayımda"), (await RowsAsync())[fromShelf.Product]);
        Assert.All((await ListAsync(world)).SelectMany(d => d.Rows), r => Assert.True(r.SuggestedBlocked));
        Assert.All((await world.Admin.ReservationAsync(order)).Held, r => Assert.True(r.SuggestedBlocked));

        using var refused = await world.Admin.OrderActionAsync(order, "return",
            new ReturnOrderRequest(Key, [new ReturnLine(product, 4, world.Incoming())]) { OnlyUnwanted = true });
        Assert.False(refused.IsSuccessStatusCode);
        Assert.Contains("Gelenler sayımda", System.Text.RegularExpressions.Regex.Unescape(await refused.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.Equal(4m, await world.InAreaAsync(order, BinKind.Outgoing));
    }

    /// <summary>Goods that came from the depot were picked nowhere here: the place the product lies at now, else Gelenler.</summary>
    [Fact]
    public async Task Goods_from_another_location_go_where_the_product_lies()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 3, quantity: 3);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await route.CancelledAsync(order);

        Assert.Equal([(3m, null, BinAreas.IncomingCode, null)], Assert.Single(await ListAsync(route.Target)).Rows.Select(Of));

        await route.Target.SetCountLockAsync(BinAreas.IncomingCode, Guid.NewGuid());
        Assert.Equal([(3m, null, BinAreas.IncomingCode, "Gelenler sayımda")], Assert.Single(await ListAsync(route.Target)).Rows.Select(Of));
        await route.Target.SetCountLockAsync(BinAreas.IncomingCode, null);

        await route.Target.ReceiveAsync(product, "B-01", 1);
        Assert.Equal([(3m, null, "B-01", null)], Assert.Single(await ListAsync(route.Target)).Rows.Select(Of));

        // The one place it lies at is in a count.
        await route.Target.SetCountLockAsync("B-01", Guid.NewGuid());
        Assert.Equal([(3m, null, BinAreas.IncomingCode, null)], Assert.Single(await ListAsync(route.Target)).Rows.Select(Of));
    }

    /// <summary>F-8: the depot sees the transfer and the number of its order, never the customer; the shop has nothing of it.</summary>
    [Fact]
    public async Task The_depot_sees_what_it_picked_for_a_cancelled_order_without_the_customer()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 4, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        Assert.Empty(await ListAsync(route.Source));
        await route.CancelledAsync(order);

        var document = Assert.Single(await ListAsync(route.Source));
        Assert.Equal(
            (DocumentKind.Transfer, route.Document.Id, order.Fetches[0].Code, true, (string?)null, order.Header.Code),
            (document.Kind, document.Id, document.Code, document.IsCancelled, document.PartyName, document.OrderCode));
        Assert.Equal([(3m, "A-01", "A-01", null)], document.Rows.Select(Of));
        var text = await route.Source.Admin.GetStringAsync($"/api/put-back?branchId={route.Source.Branch.Id}", Ct);
        Assert.DoesNotContain(order.Header.PartyName, text, StringComparison.Ordinal);
        Assert.Empty(await ListAsync(route.Target));

        // The transfer's own page offers the same goods.
        var detail = await route.ReadAsync();
        Assert.Equal([(3m, "A-01", "A-01", null)], detail.Held.Select(Of));
        string[] sending = [TransferPermissions.View, TransferPermissions.Create];
        foreach (var (world, permissions, level) in new[]
        {
            (route.Target, sending, BranchAccessLevel.Operate), (route.Source, sending[..1], BranchAccessLevel.Operate), (route.Source, sending, BranchAccessLevel.View),
        })
        {
            using var other = await world.OperatorAsync(permissions, level);
            Assert.Empty((await other.TransferAsync(route.Document.Id)).Held);
        }

        using (var response = await route.Source.Admin.ReturnTransferAsync(route.Document.Id, new ReturnTransferRequest(Key,
            [new TransferReturnLine(product, 3, route.Source.Bin("A-01").Id)])))
        {
            Assert.Empty((await PickingTestData.ReadAsync<TransferOperationResult>(response)).Transfer.Held);
        }

        Assert.Empty(await ListAsync(route.Source));
    }

    /// <summary>Goods on the vehicle, of an order that goes on or of a reservation are nobody's to put back.</summary>
    [Fact]
    public async Task Goods_that_are_wanted_or_on_their_way_are_not_listed()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 9, quantity: 3);
        await route.CancelledAsync(order);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var customer = await route.Source.Admin.CreatePartyAsync(isSupplier: false);
        await route.Source.Admin.ReservedAsync(StockOperationTestData.Reservation(route.Source, customer.Id, new OperationLine(product, 2)));
        await route.Source.PickedOrderAsync(2, 2);

        Assert.Empty(await ListAsync(route.Source));
        Assert.Empty(await ListAsync(route.Target));
        Assert.Empty((await route.ReadAsync()).Held);
    }

    /// <summary>F-16: whoever may put neither back sees none of it, and each only what they may do.</summary>
    [Fact]
    public async Task Each_user_sees_what_they_may_put_back()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 4, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.CancelledAsync(order);
        var (_, own, _) = await route.Source.PickedOrderAsync(1, 1);
        await route.Source.CancelledAsync(own);
        var branch = route.Source.Branch.Id;
        async Task<DocumentKind[]> SeenAsync(BranchAccessLevel level, params string[] permissions)
        {
            var (_, client) = await InventoryTestData.UserAsync(
                factory, route.Source.Admin, "rafa." + Guid.NewGuid().ToString("N")[..8], permissions, new UserBranchAccessEntry(branch, level));
            using (client)
            {
                var documents = await ListAsync(client, null);
                Assert.Equal((documents.Count, documents.Count), (await CountAsync(client, null), await CountAsync(client, branch)));
                using var elsewhere = await client.GetAsync($"/api/put-back?branchId={route.Target.Branch.Id}", Ct);
                using var counted = await client.GetAsync($"/api/put-back/summary?branchId={route.Target.Branch.Id}", Ct);
                Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (elsewhere.StatusCode, counted.StatusCode));
                return [.. documents.Select(d => d.Kind).Order()];
            }
        }

        Assert.Equal([DocumentKind.CustomerOrder, DocumentKind.Transfer], (await SeenAsync(
            BranchAccessLevel.Operate, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel, TransferPermissions.Create)).Order());
        Assert.Equal([DocumentKind.CustomerOrder], await SeenAsync(BranchAccessLevel.Operate, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel));
        Assert.Equal([DocumentKind.Transfer], await SeenAsync(BranchAccessLevel.Operate, InventoryPermissions.ReservationsView, TransferPermissions.Create));
        Assert.Empty(await SeenAsync(BranchAccessLevel.Operate, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver));
        Assert.Empty(await SeenAsync(
            BranchAccessLevel.View, InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel, TransferPermissions.Create));

        using var nobody = await route.Source.OperatorAsync([InventoryPermissions.ReservationsCancel, TransferPermissions.Create]);
        using var refused = await nobody.GetAsync("/api/put-back", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    /// <summary>The order's page offers all it holds, wanted or not, and a form without shelves goes to the last one.</summary>
    [Fact]
    public async Task The_page_of_an_order_offers_all_it_holds()
    {
        var world = await WorldAsync();
        var (product, order) = await FromTwoShelvesAsync(world);

        var detail = await world.Admin.ReservationAsync(order);
        Assert.Equal([(3m, "A-02", "A-02", null), (2m, "A-01", "A-01", null)], detail.Held.Select(Of));
        Assert.Equal("A-02", detail.Lines.Single(l => l.ProductId == product).SuggestedReturnBinCode);

        var form = new ReturnOrderRequest(Key);
        var back = await world.Admin.ActedAsync(order, "return", form);
        Assert.Empty(back.Order.Held);
        Assert.Equal(5m, await world.QuantityAsync(product, "A-02"));
        Assert.True((await world.Admin.ActedAsync(order, "return", form)).Operation!.AlreadyPosted);
    }

    [Fact]
    public async Task The_files_write_what_goes_back()
    {
        var world = await WorldAsync();
        var (product, order) = await FromTwoShelvesAsync(world);
        await world.QuantitySetAsync(order, product, 1);
        var (_, wanted, _) = await world.PickedOrderAsync(2, 2);
        var branch = $"branchId={world.Branch.Id}";

        var (rows, name) = await FileAsync(world.Admin, "rafa-geri-al", branch);
        var (outgoing, _) = await FileAsync(world.Admin, "gidecekler", branch);

        var header = (await world.Admin.ReservationAsync(order)).Header;
        Assert.StartsWith("Rafa geri alınacak ", name, StringComparison.Ordinal);
        Assert.Equal([header.Code, header.Code], Column(rows, "Belge no"));
        Assert.Equal(["Azaltıldı", "Azaltıldı"], Column(rows, "Neden"));
        Assert.Equal(["3", "1"], Column(rows, "Miktar"));
        Assert.Equal(["A-02", "A-01"], Column(rows, "Önceki raf"));
        Assert.Equal(["A-02", "A-01"], Column(rows, "Önerilen raf"));
        Assert.Equal([header.PartyName, header.PartyName], Column(rows, "Müşteri"));
        var codes = Column(outgoing, "Belge no").ToList();
        var back = Column(outgoing, "Rafa geri alınacak").ToList();
        Assert.Equal(("4", "0"), (back[codes.IndexOf(header.Code)], back[codes.IndexOf((await world.Admin.ReservationAsync(wanted)).Header.Code)]));

        using var plain = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel]);
        using var refused = await plain.GetAsync($"/api/excel/exports/rafa-geri-al?{branch}", Ct);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }
}

/// <summary>Where a count lets goods in (setting BlocksEntry off) the place that is counted takes them, and is suggested as ever (T2-10, review S-M-4).</summary>
public sealed class PutBackListOpenEntryTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    [Fact]
    public async Task A_place_whose_count_lets_goods_in_is_suggested()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var picked = await world.PickedOrderAsync(2, 3);
        await world.CancelledAsync(picked.Order);
        await world.Admin.StartedAsync(world.Bin("A-01").Id);
        await world.Admin.StartedAsync(world.Incoming());

        var row = Assert.Single((await world.Admin.ReservationAsync(picked.Order)).Held);
        var listed = Assert.Single(Assert.Single((await world.Admin.GetFromJsonAsync<PutBackList>($"/api/put-back?branchId={world.Branch.Id}", TestContext.Current.CancellationToken))!.Documents).Rows);

        Assert.Equal(("A-01", null, false), (row.SuggestedBinCode, row.Reason, row.SuggestedBlocked));
        Assert.Equal(("A-01", null, false), (listed.SuggestedBinCode, listed.Reason, listed.SuggestedBlocked));
    }

    [Fact]
    public async Task Gelenler_whose_count_lets_goods_in_is_suggested()
    {
        var (order, route, _) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 3, quantity: 3);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await route.CancelledAsync(order);
        await route.Target.Admin.StartedAsync(route.Target.Incoming());

        var row = Assert.Single((await route.Target.Admin.ReservationAsync(order.Header.Id)).Held);

        Assert.Equal((BinAreas.IncomingCode, null, false), (row.SuggestedBinCode, row.Reason, row.SuggestedBlocked));
    }

    [Fact]
    public async Task The_goods_of_a_transfer_go_back_to_a_shelf_whose_count_lets_them_in()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.GreaseAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 3)));
        await route.PickedAsync(product, 3);
        await route.Source.Admin.StartedAsync(route.Source.Bin("A-01").Id);

        var row = Assert.Single((await route.ReadAsync()).Held);

        Assert.Equal(("A-01", null, false), (row.SuggestedBinCode, row.Reason, row.SuggestedBlocked));
    }
}
