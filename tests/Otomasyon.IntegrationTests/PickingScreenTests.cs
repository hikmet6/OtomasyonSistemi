using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the pick list screens decide without a server (T2-04, K21): which signals concern them, where a line is taken from now
/// ("Öneri değişti"), what a scan fills in, what "Toplananları gir" sends; and the A4 sheet and the line list, drawn.
/// </summary>
public sealed class PickingScreenTests
{
    private static readonly Guid ListId = Guid.NewGuid();
    private static readonly Guid OrderId = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Product = Guid.NewGuid();
    private static readonly Guid Boxed = Guid.NewGuid();

    private static PickListLineInfo Line(string? bin, decimal remaining, decimal onSuggested, params PickPlace[] current) => new(
        Guid.NewGuid(), 1, Product, "RLM-1", "6205 ZZ", "SKF", Guid.NewGuid(), "Adet", Boxed, "Kutulu", bin is null ? null : Guid.NewGuid(), new DateOnly(2026, 11, 2), null,
        bin is null ? null : Guid.NewGuid(), bin, bin, 10, 10 - remaining, remaining, onSuggested, current, []);

    /// <summary>The same list, opened for a transfer.</summary>
    private static PickListDetail OfTransfer(PickListDetail list) => list with
    {
        Header = list.Header with
        {
            SourceDocument = new DocumentRef(DocumentKind.Transfer, OrderId), SourceCode = "TR-000042", PartyName = "→ MAĞAZA", DeliveryDate = null, Priority = OrderPriority.Normal, TargetBranchId = Guid.NewGuid(),
        },
    };

    private static PickPlace Place(string bin, decimal take) => new(Guid.NewGuid(), bin, Guid.NewGuid(), new DateOnly(2026, 11, 5), null, Boxed, "Kutulu", take, take + 1);

    private static PickListDetail Detail(params PickListLineInfo[] lines) => new(
        new PickListItem(ListId, "TL-000007", Branch, "DEPO", new DocumentRef(DocumentKind.CustomerOrder, OrderId), "MS-000042", "Çelik Makina", new DateOnly(2026, 12, 30),
            OrderPriority.Urgent, DateTimeOffset.UnixEpoch, "Depo", true, null, null, null, lines.Length, 10, 0, lines.Sum(l => l.Remaining), null), lines, true);

    private static LiveSignal Signal(LiveTopic topic, Guid product, Guid branch, Guid? document = null, bool wide = false) => new(topic, [product], [], [branch], document, wide);

    [Fact]
    public void The_detail_reads_again_for_its_list_its_order_and_stock_of_its_products_at_its_location()
    {
        var detail = Detail(Line("AA01", 4, 9));
        bool Concerns(LiveSignal signal, PickListDetail? shown) => PickingScreen.Concerns(signal, ListId, shown);
        LiveSignal Picking(Guid? document) => new(LiveTopic.Picking, [], [], [Branch], document);

        Assert.True(Concerns(Picking(ListId), detail));
        Assert.True(Concerns(Picking(OrderId), detail)); // cancelled, or a picking undone: the signal names the order
        Assert.True(Concerns(Picking(null), detail));
        Assert.True(Concerns(LiveSignal.Everything(LiveTopic.Picking), null));
        Assert.False(Concerns(Picking(Guid.NewGuid()), detail));
        Assert.False(Concerns(Picking(OrderId), null));

        Assert.True(Concerns(Signal(LiveTopic.Stock, Product, Branch, Guid.NewGuid()), detail));
        Assert.True(Concerns(Signal(LiveTopic.Reservations, Guid.NewGuid(), Branch, OrderId), detail));
        Assert.False(Concerns(Signal(LiveTopic.Stock, Guid.NewGuid(), Branch), detail));
        Assert.False(Concerns(Signal(LiveTopic.Stock, Product, Guid.NewGuid()), detail));
        Assert.False(Concerns(Signal(LiveTopic.Stock, Product, Branch, wide: true), null));

        // A count that closes a shelf's task names its own document, not the list (T2-05, K13).
        Assert.True(Concerns(new LiveSignal(LiveTopic.Counts, [], [], [Branch], Guid.NewGuid()), detail));
        Assert.True(Concerns(new LiveSignal(LiveTopic.Counts, [], [], [], Guid.NewGuid()), detail)); // a count's own signal names no location

        // A mark or a counted shelf of another location sends this list nowhere else (P-11).
        Assert.False(Concerns(new LiveSignal(LiveTopic.Counts, [], [], [Guid.NewGuid()]), detail));
        Assert.False(Concerns(new LiveSignal(LiveTopic.Picking, [], [], [Guid.NewGuid()]), detail));
        Assert.True(Concerns(new LiveSignal(LiveTopic.Counts, [], [], [Guid.NewGuid(), Branch]), detail));
    }

    [Fact]
    public void A_line_is_taken_from_its_suggested_shelf_while_that_covers_it_and_from_the_places_that_do_now_after()
    {
        static List<(string?, decimal, bool)> Stops(PickListLineInfo line) => [.. PickingScreen.StopsOf(line).Select(s => (s.BinCode, s.Quantity, s.Changed))];

        Assert.Equal([("AA01", 4, false)], Stops(Line("AA01", 4, 9)));
        Assert.Equal([("AA01", 1, true), ("AB02", 2, true)], Stops(Line("AA01", 3, 1, Place("AA01", 1), Place("AB02", 2))));
        Assert.Equal([("AB02", 2, true), (null, 2, true)], Stops(Line("AA01", 4, 0, Place("AB02", 2)))); // goods for half of it
        Assert.Equal([((string?)null, 4, true)], Stops(Line("AA01", 4, 0)));
        Assert.Equal([((string?)null, 4, false)], Stops(Line(null, 4, 0)));
        Assert.Empty(Stops(Line("AA01", 0, 9)));
    }

    /// <summary>
    /// T2-05, K8: the line that marked its shelf is never sent back there; another line is, when that is the only place, and
    /// then the suggestion did not change.
    /// </summary>
    [Fact]
    public void A_shelf_waiting_for_its_count_is_not_suggested_to_the_line_that_marked_it()
    {
        static List<(string?, decimal, bool)> Stops(PickListLineInfo line) => [.. PickingScreen.StopsOf(line).Select(s => (s.BinCode, s.Quantity, s.Changed))];
        static PickPlace Same(PickListLineInfo line, decimal take) => Place(line.SuggestedBinCode!, take) with { BinId = line.SuggestedBinId!.Value };
        var line = Line("AA01", 4, 9) with { SuggestedCountPending = true };

        Assert.Equal([((string?)null, 4, true)], Stops(line with { SuggestedSetAside = true })); // "Raf seçin"
        Assert.Equal([("AB02", 4, true)], Stops(line with { SuggestedSetAside = true, Current = [Place("AB02", 4)] }));
        Assert.Equal([("AB02", 3, true), ("AA01", 1, true)], Stops(line with { Current = [Place("AB02", 3), Same(line, 1)] }));
        Assert.Equal([("AA01", 4, false)], Stops(line with { Current = [Same(line, 4)] })); // the only place: "Sayım bekliyor"
        Assert.Equal([("AA01", 3, true), (null, 1, true)], Stops(line with { Current = [Same(line, 3)] }));
        Assert.Equal((null, 4m), (PickingScreen.StopAt(line with { SuggestedSetAside = true }, line.SuggestedBinId).BinId, 4m));
    }

    [Fact]
    public void The_walk_goes_shelf_by_shelf_in_natural_order_and_the_lines_without_a_shelf_come_last()
    {
        var walk = PickingScreen.Walk([Line(null, 1, 0), Line("AA10", 1, 5), Line("AA01", 5, 0, Place("AA9", 2), Place("AB01", 3))]);

        Assert.Equal(["AA9", "AA10", "AB01", null], walk.Select(s => s.BinCode));
    }

    /// <summary>B-2: "Sıradaki" is the first open row of the list, whatever the products of the shelf are called.</summary>
    [Fact]
    public void On_one_shelf_the_walk_follows_the_rows_of_the_list()
    {
        var walk = PickingScreen.Walk(
        [
            Line("AA04", 0, 9) with { LineNo = 1, InternalCode = "RLM-5" }, Line("AA04", 3, 9) with { LineNo = 2, InternalCode = "RLM-9" },
            Line("AA04", 1, 9) with { LineNo = 3, InternalCode = "RLM-1" }, Line("AA04", 1, 9) with { LineNo = 4, InternalCode = "RLM-7" },
        ]);

        Assert.Equal([2, 3, 4], walk.Select(s => s.Line.LineNo));
    }

    [Fact]
    public void A_scanned_shelf_and_product_find_the_line_that_is_taken_there_and_how_much()
    {
        var (first, second) = (Line("AA01", 4, 9), Line("AA02", 6, 9));
        IReadOnlyList<PickListLineInfo> lines = [first, second];

        Assert.Equal((second.Id, 6m), Found(PickingScreen.StopFor(lines, Product, second.SuggestedBinId)));
        Assert.Equal((first.Id, 4m), Found(PickingScreen.StopFor(lines, Product, Guid.NewGuid()))); // another shelf: the first line with goods left
        Assert.Equal((second.Id, 6m), Found(PickingScreen.StopFor([first with { Remaining = 0 }, second], Product, null)));
        Assert.Null(PickingScreen.StopFor(lines, Guid.NewGuid(), null));

        // Everything is picked: the line is still found, so the screen can say so.
        Assert.Equal((first.Id, 0m), Found(PickingScreen.StopFor([first with { Remaining = 0 }], Product, null)));

        static (Guid, decimal) Found(PickStop? stop) => (stop!.Line.Id, stop.Quantity);
    }

    [Fact]
    public void The_goods_that_come_chosen_on_a_shelf_are_the_listed_batch_else_the_oldest_in_the_listed_condition()
    {
        var stop = Assert.Single(PickingScreen.StopsOf(Line("AA01", 4, 9)));
        BinContentRow Row(Guid condition, int day, Guid? batch = null) =>
            new(Product, "RLM-1", "6205", Guid.NewGuid(), batch ?? Guid.NewGuid(), new DateOnly(2026, 11, day), condition, 5, DocumentRef.None);
        var (open, young, old, listed) = (Row(Guid.NewGuid(), 1), Row(Boxed, 9), Row(Boxed, 3), Row(Boxed, 5, stop.BatchId));

        Assert.Equal(listed, PickingScreen.RowFor([open, young, old, listed], stop));
        Assert.Equal(old, PickingScreen.RowFor([open, young, old], stop));
        Assert.Null(PickingScreen.RowFor([open], stop)); // another condition is the worker's own choice
    }

    [Fact]
    public void The_paper_list_is_sent_as_one_form_with_only_its_filled_rows()
    {
        var greaseBatch = Guid.NewGuid();
        var bearing = Line("AA01", 4, 9);
        var grease = Line("AA02", 2, 2) with { LotNo = "L-7", BatchId = greaseBatch };
        var rows = PickingScreen.PaperRows(Detail(bearing, grease, Line(null, 3, 0)));

        Assert.All(rows, r => Assert.Null(r.Quantity)); // what was taken is typed, never assumed
        Assert.Equal(["AA01", "AA02", null], rows.Select(r => r.Bin?.Code));
        Assert.Equal((Branch, "DEPO", BinKind.Shelf), (rows[0].Bin!.BranchId, rows[0].Bin!.BranchCode, rows[0].Bin!.Kind));

        rows[0].Quantity = 3;
        rows[1].Quantity = 2;
        var elsewhere = rows[0].FromAnotherShelf();
        var other = rows[0].Bin! with { Id = Guid.NewGuid(), Code = "AC05" };
        elsewhere.TakeFrom(other);
        elsewhere.Quantity = 1;
        List<PaperRow> all = [rows[0], elsewhere, rows[1], rows[2]];

        var sent = PickingScreen.Filled(all);
        Assert.Equal(
            [
                new PickLineRequest(bearing.Id, bearing.SuggestedBinId!.Value, 3, null, Boxed),
                new PickLineRequest(bearing.Id, other.Id, 1), // the paper knows nothing of the other shelf
                new PickLineRequest(grease.Id, grease.SuggestedBinId!.Value, 2, greaseBatch, Boxed), // the lot on the paper is the lot in the ledger
            ],
            PickingScreen.LinesOf(sent));
        Assert.Null(PickingScreen.Problem(sent));

        rows[2].Quantity = 1;
        Assert.Equal((2, "Raf seçin."), PickingScreen.Problem(PickingScreen.Filled([rows[0], rows[1], rows[2]])));

        (rows[1].Quantity, rows[2].Quantity) = (null, null);
        foreach (var row in rows)
        {
            row.AsListed();
        }

        // What was typed stays; a row without a shelf has nothing listed to have been taken.
        Assert.Equal([3m, 2m, null], rows.Select(r => r.Quantity));
    }

    [Fact]
    public void Another_shelf_with_the_goods_in_several_conditions_waits_for_the_choice()
    {
        var row = PickingScreen.PaperRows(Detail(Line("AA01", 4, 9)))[0];
        var other = row.Bin! with { Id = Guid.NewGuid(), Code = "AC05" };
        var open = Guid.NewGuid();
        ProductStockRow Stock(BinInfo bin, Guid condition, DocumentRef? document = null) =>
            new(Branch, bin.Id, bin.Code, bin.Kind, Guid.NewGuid(), default, condition, 3, document ?? DocumentRef.None);

        row.Quantity = 2;
        row.TakeFrom(other);
        row.Holds([Stock(other, Boxed), Stock(other, Boxed), Stock(other, open, new DocumentRef(DocumentKind.CustomerOrder, OrderId)), Stock(other with { Id = Guid.NewGuid() }, open)]);
        Assert.Equal((false, null), (row.AsksCondition, PickingScreen.Problem([row]))); // free goods of this shelf only

        row.Holds([Stock(other, Boxed), Stock(other, open)]);
        Assert.Equal((0, "Muhafazayı seçin."), PickingScreen.Problem([row]));
        row.ConditionId = open;
        Assert.Null(PickingScreen.Problem([row]));
        Assert.Equal(open, PickingScreen.LinesOf([row])[0].ConditionId);

        row.TakeFrom(PickingScreen.BinOf(row.Stop, Detail().Header)); // back to the shelf of the paper
        Assert.Equal(Boxed, PickingScreen.LinesOf([row])[0].ConditionId);
    }

    [Fact]
    public async Task The_a4_sheet_names_the_order_and_what_is_left_in_shelf_order_with_boxes_to_write_in()
    {
        var detail = Detail(Line("GELENLER", 1, 1), Line(null, 1, 0), Line("AA10", 4, 9), Line("AA2", 2, 2) with { InternalCode = "GRS-1", Designation = "Lityum Gres", LotNo = "L-7" }, Line("AA3", 0, 9) with { InternalCode = "BITTI-1" });
        await using var screen = ComponentRenderer.Create(services =>
            services.AddSingleton(Fake.Of<IPickingClient>((_, _) => Task.FromResult<object>(ApiResult<PickListDetail>.Success(detail)))));

        var html = await screen.HtmlAsync(await screen.ShowAsync<PickListPrintPage>(new() { [nameof(PickListPrintPage.Id)] = ListId }));

        Assert.All(["TL-000007", "MS-000042", "Çelik Makina", "30.12.2026", "Acil", "RLM-1", "6205 ZZ", "SKF", "Kutulu", "L-7", "Toplanan", "<th>Yok</th>", "colspan=\"9\""], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.True(html.IndexOf(">AA2<", StringComparison.Ordinal) < html.IndexOf(">AA10<", StringComparison.Ordinal), "The sheet does not follow the shelves.");
        Assert.DoesNotContain("BITTI-1", html, StringComparison.Ordinal);
        // "Yok" is ticked where it can be entered: at the two shelves and Gelenler (T2-10, K6), not without a place (P-7).
        Assert.Equal((3, 1), (html.Split("<td class=\"a4-tick\"></td>").Length - 1, html.Split("<td class=\"a4-tick\">—</td>").Length - 1));
        // The head of the table repeats on every page of the paper (P-7).
        Assert.Contains("Toplama listesi TL-000007 · MS-000042",
            html[html.IndexOf("<thead>", StringComparison.Ordinal)..html.IndexOf("</thead>", StringComparison.Ordinal)], StringComparison.Ordinal);
    }

    /// <summary>B-3: a transfer has no customer and no delivery date, so its sheet says neither.</summary>
    [Fact]
    public async Task The_a4_sheet_of_a_transfer_says_where_the_goods_go_and_no_delivery_date()
    {
        var detail = OfTransfer(Detail(Line("AA10", 4, 9)));
        await using var screen = ComponentRenderer.Create(services =>
            services.AddSingleton(Fake.Of<IPickingClient>((_, _) => Task.FromResult<object>(ApiResult<PickListDetail>.Success(detail)))));

        var html = await screen.HtmlAsync(await screen.ShowAsync<PickListPrintPage>(new() { [nameof(PickListPrintPage.Id)] = ListId }));

        Assert.Contains("<div>Transfer: <b>TR-000042 → MAĞAZA</b></div>", html, StringComparison.Ordinal);
        Assert.All(["Müşteri", "Sipariş", "Teslim tarihi"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    /// <summary>P-7, P-8: what a list says when it is closed names the document it was opened for; goods of a transfer are not allocated.</summary>
    [Fact]
    public void A_list_speaks_of_the_document_it_was_opened_for()
    {
        var order = Detail(Line("AA10", 4, 9), Line("AA11", 0, 9));
        var transfer = OfTransfer(order);
        static string Closed(PickListDetail list, PickCloseKind kind) => PickingTexts.ClosedNotice(list.Header with { CloseKind = kind });

        Assert.Equal("Toplanan mal Gidecekler'de kalır. 1 satırda kalan mal rafta, siparişe tahsisli kalır; yeni bir listeyle toplanabilir.", PickingTexts.CloseHint(order));
        Assert.Equal("Toplanan mal Gidecekler'de kalır. 1 satırda kalan mal rafta kalır; yeni bir listeyle toplanabilir.", PickingTexts.CloseHint(transfer));
        Assert.Equal("Liste tamamlandı; mal Gidecekler'de teslim bekliyor.", Closed(order, PickCloseKind.Completed));
        Assert.Equal("Liste tamamlandı; mal Gidecekler'de aracı bekliyor.", Closed(transfer, PickCloseKind.Completed));
        Assert.Equal("Liste kapandı: siparişin alacağı mal kalmadı.", Closed(order, PickCloseKind.SourceDone));
        Assert.Equal("Liste kapandı: transferin alacağı mal kalmadı.", Closed(transfer, PickCloseKind.SourceDone));
        Assert.Equal(("Liste kapatıldı.", "Liste kapatıldı."), (Closed(order, PickCloseKind.Manual), Closed(transfer, PickCloseKind.Manual)));
    }

    /// <summary>P-9: the box takes the number of a transfer as well.</summary>
    [Fact]
    public async Task The_page_of_the_lists_says_that_it_finds_the_lists_of_transfers_too()
    {
        await using var screen = ComponentRenderer.CreateFor([PickListPermissions.View], services =>
        {
            services.AddSingleton(Fake.Of<IPickingClient>((_, _) => Task.FromResult<object>(ApiResult<PickListPage>.Success(new PickListPage(0, [])))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        });

        var html = await screen.HtmlAsync(await screen.ShowAsync<PickListsPage>([]));

        Assert.All(["Liste, sipariş ya da transfer no", "TL-, MS- ya da TR-", "Liste, siparişin ya da transferin ekranından açılır."], text => Assert.Contains(text, html, StringComparison.Ordinal));
    }

    /// <summary>T2-06, step 7: the document of a list opens from the lists, in both modes, for who may open that document.</summary>
    [Theory]
    [InlineData(TransferPermissions.View, false, true)]
    [InlineData(InventoryPermissions.ReservationsView, true, false)]
    [InlineData(PickListPermissions.View, false, false)]
    public async Task The_lists_lead_to_their_order_or_transfer(string permission, bool opensOrder, bool opensTransfer)
    {
        var order = Detail(Line("AA10", 4, 9)).Header;
        var transfer = OfTransfer(Detail(Line("AA10", 4, 9))).Header;
        PickListLineRow Row(PickListItem list) => new(
            list.Id, list.Code, list.BranchId, list.BranchCode, true, null, list.CreatedAt, list.SourceCode, list.PartyName, Guid.NewGuid(), "RLM-1", "6205", "Kutulu", "AA10", 4, 0, 4)
            { SourceDocument = list.SourceDocument };
        await using var screen = ComponentRenderer.CreateFor([PickListPermissions.View, permission], services =>
        {
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => Task.FromResult<object>(name == nameof(IPickingClient.ListAsync)
                ? ApiResult<PickListPage>.Success(new PickListPage(2, [order, transfer]))
                : ApiResult<PickListLinePage>.Success(new PickListLinePage(2, [Row(order), Row(transfer)])))));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BinBranchSummary>>.Success([]))));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
        });
        var page = await screen.ShowAsync<PickListsPage>([]);

        // A-7: a transfer goes to a location, not to a customer, so the column says "Kime".
        var overview = await screen.HtmlAsync(page);
        Assert.Contains("data-label=\"Kime\"", overview, StringComparison.Ordinal);
        Assert.DoesNotContain("Müşteri", overview, StringComparison.Ordinal);

        // At 1024 px beside the menu the table fits with close cells and without a column for who opened the list: that stands under its number.
        Assert.Equal("close-cells", Assert.Single(screen.Parts<MudTable<PickListItem>>()).Class);
        Assert.Equal(["Liste", "Belge", "Kime", "Lokasyon", "Teslim tarihi", "Durum", "Satır", "Planlanan", "Toplanan", "Kalan"],
            screen.Parts<MudTd>().Select(cell => cell.DataLabel).Distinct());
        Assert.Contains($"Açılış {OperationTexts.Time(order.CreatedAt)} {order.CreatedByName}", overview, StringComparison.Ordinal);

        await AssertLinksAsync();
        await screen.RunAsync(() => screen.Parts<ListModeSwitch>().Single().DetailedChanged.InvokeAsync(true));
        Assert.Equal("close-cells", Assert.Single(screen.Parts<MudTable<PickListLineRow>>()).Class);
        await AssertLinksAsync();

        async Task AssertLinksAsync()
        {
            var html = await screen.HtmlAsync(page);
            Assert.All(["MS-000042", "TR-000042"], text => Assert.Contains(text, html, StringComparison.Ordinal));
            Assert.Equal((opensOrder, opensTransfer),
                (html.Contains($"/siparisler/{OrderId}", StringComparison.Ordinal), html.Contains($"/transferler/{OrderId}", StringComparison.Ordinal)));
        }
    }

    [Fact]
    public async Task The_line_list_says_when_the_suggestion_changed_and_what_was_taken_from_where()
    {
        var changed = Line("AA01", 3, 1, Place("AB02", 3));
        var picked = Line("AA05", 6, 9) with
        {
            Parts = [new PickedPart(Guid.NewGuid(), Guid.NewGuid(), "AC09", default, null, "Kutulu", 4, DateTimeOffset.UnixEpoch, "Ayşe", false)],
        };
        await using var screen = ComponentRenderer.Create();

        async Task<string> DrawnAsync(PickListLineInfo line, bool canPick) => await screen.HtmlAsync(await screen.ShowAsync<PickListLines>(new()
        {
            [nameof(PickListLines.Lines)] = (IReadOnlyList<PickListLineInfo>)[line],
            [nameof(PickListLines.CanPick)] = canPick,
        }));

        var first = await DrawnAsync(changed, true);
        Assert.Contains("Öneri değişti", first, StringComparison.Ordinal);
        Assert.Contains("AB02", first, StringComparison.Ordinal);
        Assert.Contains("Topla", first, StringComparison.Ordinal);

        var second = await DrawnAsync(picked, false);
        Assert.DoesNotContain("Öneri değişti", second, StringComparison.Ordinal);
        Assert.Contains("AC09", second, StringComparison.Ordinal);
        Assert.Contains("Ayşe", second, StringComparison.Ordinal);
        Assert.DoesNotContain("Topla</", second, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_list_page_offers_picking_to_who_may_pick_and_shows_the_rest_to_who_may_not()
    {
        var detail = Detail(Line("AA10", 4, 9), Line("AA2", 3, 0, Place("AB02", 3)));

        var picker = await PageAsync(detail);
        Assert.All(["TL-000007", "MS-000042", "Sıradaki: AA10", "Alınan raf", "Toplananları gir", "Listeyi kapat", "/toplama/" + ListId + "/yazdir", "Öneri değişti"],
            text => Assert.Contains(text, picker, StringComparison.Ordinal));
        Assert.Contains("Teslim tarihi", picker, StringComparison.Ordinal);

        // B-3: a transfer never has a delivery date. B-4: what stands at the top of the page is 44 px high, for gloves.
        var transfer = await PageAsync(OfTransfer(detail));
        Assert.Contains("TR-000042", transfer, StringComparison.Ordinal);
        Assert.DoesNotContain("Teslim tarihi", transfer, StringComparison.Ordinal);
        Assert.DoesNotContain("/transferler/", transfer, StringComparison.Ordinal); // no right to open it
        Assert.Contains($"/transferler/{OrderId}", await PageAsync(OfTransfer(detail), TransferPermissions.View), StringComparison.Ordinal);
        Assert.Contains($"/siparisler/{OrderId}", await PageAsync(detail, InventoryPermissions.ReservationsView), StringComparison.Ordinal);
        Assert.All(["Toplama Listeleri", "Yazdır", "Toplananları gir", "Listeyi kapat"], text => Assert.Matches($"<(a|button)[^>]*touch-target[^>]*>(<[^>]*>|\\s)*(<svg.*?</svg>)?(<[^>]*>|\\s)*{text}", picker));

        var reader = await PageAsync(detail with { CanPick = false });
        Assert.All(["Alınan raf", "Toplananları gir", "Listeyi kapat", ">Bulunamadı<"], text => Assert.DoesNotContain(text, reader, StringComparison.Ordinal));
        Assert.Contains("Öneri değişti", reader, StringComparison.Ordinal);

        var closed = await PageAsync(detail with { Header = detail.Header with { IsOpen = false, CloseKind = PickCloseKind.Completed, ClosedAt = DateTimeOffset.UnixEpoch } });
        Assert.Contains("Tamamlandı", closed, StringComparison.Ordinal);
        Assert.DoesNotContain("Alınan raf", closed, StringComparison.Ordinal);
        Assert.DoesNotContain(">Bulunamadı<", closed, StringComparison.Ordinal);

        static async Task<string> PageAsync(PickListDetail shown, params string[] permissions)
        {
            await using var screen = ComponentRenderer.CreateFor([PickListPermissions.View, .. permissions], services =>
            {
                services.AddSingleton(Fake.Of<IPickingClient>((_, _) => Task.FromResult<object>(ApiResult<PickListDetail>.Success(shown))));
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
            });
            return await screen.HtmlAsync(await screen.ShowAsync<PickListDetailPage>(new() { [nameof(PickListDetailPage.Id)] = ListId }));
        }
    }

    /// <summary>T2-05, K4, K10: only a place goods are picked from can be said to be empty, and the line says who said so and what became of it.</summary>
    [Fact]
    public async Task The_line_list_offers_not_found_at_its_shelves_and_shows_the_marks()
    {
        ShelfMissInfo Miss(bool isShort, bool open, CountTaskCloseKind? kind = null, string? count = null) =>
            new(Guid.NewGuid(), Guid.NewGuid(), "AA01", isShort, 3, DateTimeOffset.UnixEpoch, "Ayşe", open, kind, count);
        await using var screen = ComponentRenderer.Create();
        List<PickStop> missing = [];
        List<Guid> withdrawn = [];
        async Task<string> DrawnAsync(PickListLineInfo line, bool canPick, bool canWithdraw = true) => await screen.HtmlAsync(await screen.ShowAsync<PickListLines>(new()
        {
            [nameof(PickListLines.Lines)] = (IReadOnlyList<PickListLineInfo>)[line],
            [nameof(PickListLines.CanPick)] = canPick,
            [nameof(PickListLines.CanWithdraw)] = canWithdraw,
            [nameof(PickListLines.OnMissing)] = new EventCallback<PickStop>(null, (PickStop stop) => missing.Add(stop)),
            [nameof(PickListLines.OnWithdraw)] = new EventCallback<ShelfMissInfo>(null, (ShelfMissInfo miss) => withdrawn.Add(miss.Id)),
        }));

        Assert.DoesNotContain("Bulunamadı", await DrawnAsync(Line(null, 2, 0), true), StringComparison.Ordinal);
        Assert.DoesNotContain("Bulunamadı", await DrawnAsync(Line("AA01", 2, 9), false), StringComparison.Ordinal);

        var two = Line("AA01", 3, 1, Place("AA01", 1), Place("AB02", 2));
        await DrawnAsync(two, true);
        Assert.Equal(2, screen.Buttons("Bulunamadı").Count);
        await screen.ClickAsync("Bulunamadı", first: false);
        Assert.Equal(two.Current[1].BinId, Assert.Single(missing).BinId);

        var marked = Line("AA01", 3, 9) with { Misses = [Miss(false, true)], SuggestedCountPending = true, SuggestedSetAside = true };
        var open = await DrawnAsync(marked, false); // the list may be closed; the mark can still be taken back
        Assert.Contains("Bulunamadı · AA01 · ", open, StringComparison.Ordinal);
        Assert.Contains("Ayşe", open, StringComparison.Ordinal);
        Assert.Contains("Raf seçin", open, StringComparison.Ordinal);
        Assert.Contains("Raf sayım bekliyor", open, StringComparison.Ordinal);
        Assert.DoesNotContain("Burada şimdi", open, StringComparison.Ordinal); // the system's number is not for the one who counts (B-1)
        Assert.Contains("Burada şimdi 1 var.", await DrawnAsync(two, true), StringComparison.Ordinal);
        await DrawnAsync(marked, false);
        await screen.ClickAsync("Geri al", first: false);
        Assert.Equal([marked.Misses[0].Id], withdrawn);
        Assert.DoesNotContain("Geri al", await DrawnAsync(marked, false, canWithdraw: false), StringComparison.Ordinal);

        var counted = await DrawnAsync(Line("AA01", 0, 9) with
        {
            Misses = [Miss(true, false, CountTaskCloseKind.Counted, "SAY-000012"), Miss(false, false, CountTaskCloseKind.BinClosed)],
        }, true);
        Assert.Contains("Eksik · AA01 · ", counted, StringComparison.Ordinal);
        Assert.Contains("sayıldı (SAY-000012)", counted, StringComparison.Ordinal);
        Assert.Contains("raf pasife alındı", counted, StringComparison.Ordinal);
        Assert.DoesNotContain("Geri al", counted, StringComparison.Ordinal);

        // Gelenler is counted since T2-10 (K6), so its goods can be said to be missing too.
        var incoming = Line(BinAreas.IncomingCode, 2, 9);
        Assert.Contains("aria-label=\"Gelenler'de bulunamadı\"", await DrawnAsync(incoming, true), StringComparison.Ordinal);
        await screen.ClickAsync("Bulunamadı", first: false);
        Assert.Equal(incoming.SuggestedBinId, missing[^1].BinId);
        Assert.Contains("Gelenler sayım bekliyor", await DrawnAsync(incoming with { SuggestedCountPending = true, SuggestedSetAside = true, Misses = [Miss(false, true) with { BinCode = BinAreas.IncomingCode }] }, true), StringComparison.Ordinal);
        var missed = await DrawnAsync(incoming with { Misses = [Miss(false, true) with { BinCode = BinAreas.IncomingCode }] }, true);
        Assert.Contains("Bulunamadı · Gelenler · ", missed, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Gelenler işaretini geri al\"", missed, StringComparison.Ordinal);
    }

    [Fact]
    public void Gelenler_is_named_in_what_not_found_asks_and_says()
    {
        var line = Line(BinAreas.IncomingCode, 2, 9);
        Assert.StartsWith("Gelenler'de 6205 ZZ bulunamadı mı? Kalan 2 Adet. Gelenler sayım listesine girer", PickingTexts.NotFoundQuestion(BinAreas.IncomingCode, line), StringComparison.Ordinal);
        Assert.StartsWith("AA01 rafında 6205 ZZ bulunamadı mı? Kalan 2 Adet. Raf sayım listesine girer", PickingTexts.NotFoundQuestion("AA01", line), StringComparison.Ordinal);
        Assert.StartsWith("Gelenler'de 6205 ZZ için", PickingTexts.RepeatQuestion(BinAreas.IncomingCode, line), StringComparison.Ordinal);
        Assert.Equal(("Gelenler sayım listesinde.", "AA01 rafı sayım listesinde."), (PickingTexts.MarkDone(BinAreas.IncomingCode), PickingTexts.MarkDone("AA01")));
        Assert.StartsWith("Gelenler: işaret geri alınmış.", PickingTexts.MarkGone(BinAreas.IncomingCode, null), StringComparison.Ordinal);
        Assert.StartsWith("Gelenler bu satır için", PickingTexts.MarkedHere(BinAreas.IncomingCode), StringComparison.Ordinal);
    }

    /// <summary>T2-05, K8: the only place is a shelf that another line's mark sends to a count: that is said, and nothing changed.</summary>
    [Fact]
    public async Task A_shelf_that_waits_for_its_count_and_is_the_only_place_says_so()
    {
        var line = Line("AA01", 4, 9);
        line = line with { SuggestedCountPending = true, Current = [Place("AA01", 4) with { BinId = line.SuggestedBinId!.Value }] };
        await using var screen = ComponentRenderer.Create();

        var html = await screen.HtmlAsync(await screen.ShowAsync<PickListLines>(new() { [nameof(PickListLines.Lines)] = (IReadOnlyList<PickListLineInfo>)[line] }));

        Assert.Contains("Raf sayım bekliyor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Öneri değişti", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Closing_a_list_with_a_mark_comes_with_its_reason(bool marked)
    {
        var line = Line("AA01", 4, 9);
        await using var screen = ComponentRenderer.Create(services => services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name))));
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<ClosePickListDialog>("Listeyi kapat", new DialogParameters
        {
            ["List"] = Detail(marked ? line with { Misses = [new(Guid.NewGuid(), line.SuggestedBinId!.Value, "AA01", false, 4, default, null, true)] } : line),
        }));

        Assert.Equal(marked, (await screen.HtmlAsync(root)).Contains("Bulunamadı", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_paper_form_shows_the_shelves_of_the_paper_and_empty_boxes()
    {
        await using var screen = ComponentRenderer.CreateFor([PickListPermissions.View, PickListPermissions.Execute], services =>
        {
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
        });

        var html = await screen.HtmlAsync(await screen.ShowAsync<PickFromPaper>(new() { [nameof(PickFromPaper.List)] = Detail(Line("AA10", 4, 9), Line("GELENLER", 2, 2)) }));

        Assert.All(["value=\"AA10\"", "value=\"Gelenler\"", "Toplanan (Adet)", "+ Başka raftan", "Toplananları kaydet", "Önce toplananları kaydedin; sonra bulunamayanları satırdaki Bulunamadı ile işaretleyin."],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("value=\"4\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public void An_order_offers_its_open_list_or_a_new_one_only_for_what_is_allocated()
    {
        var line = new OrderLine(Product, "RLM-1", "6205", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 8, Allocated = 3 };
        var order = new OrderDetail(
            new OrderListItem(OrderId, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Branch, "DEPO", Guid.NewGuid(), "C", "Cari",
                DateTimeOffset.UnixEpoch, null, false, true, 1, null), [line]);

        Assert.True(PickingScreen.MayOpenFor(order));
        Assert.False(PickingScreen.MayOpenFor(order with { OpenPickList = new OpenPickList(ListId, "TL-000007") }));
        Assert.False(PickingScreen.MayOpenFor(order with { Lines = [line with { Allocated = 0 }] }));
        Assert.False(PickingScreen.MayOpenFor(order with { Header = order.Header with { IsOpen = false } }));
        Assert.False(PickingScreen.MayOpenFor(order with { Header = order.Header with { Type = CustomerOrderType.Reservation } }));
    }

    [Fact]
    public void The_list_query_names_only_the_filters_that_are_set()
    {
        Assert.Equal("state=open&skip=0&take=50", new PickListQuery().ToQueryString());
        Assert.Equal($"state=closed&skip=50&take=50&branchId={Branch}&q=ms-42", new PickListQuery(PickListState.Closed, Branch, " ms-42 ", 50).ToQueryString());
    }
}
