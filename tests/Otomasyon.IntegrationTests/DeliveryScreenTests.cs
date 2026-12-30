using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Reports;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Movements;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the delivery, slip and price screens decide without a server (T2-04, K15 to K17, K20, K21, K25), and the pages and
/// dialogs drawn: a delivery asks for no price, a slip on paper shows none, a price is offered only to who may see it.
/// </summary>
public sealed class DeliveryScreenTests
{
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Movement = Guid.NewGuid();
    private static readonly Guid NoteId = Guid.NewGuid();

    private static OrderLine Line(string code, decimal quantity, decimal delivered = 0, decimal reserved = 0, decimal outgoing = 0, decimal allocated = 0, decimal free = 0) =>
        new(Guid.NewGuid(), code, "D " + code, Guid.NewGuid(), "Adet", 0, delivered, 0, reserved + outgoing, null, null)
        {
            Quantity = quantity, InOutgoing = outgoing, Allocated = allocated, Free = free,
        };

    private static OrderDetail Order(CustomerOrderType type, params OrderLine[] lines) => new(
        new OrderListItem(Guid.NewGuid(), "MS-000042", type, DocumentKind.CustomerOrder, Branch, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina",
            DateTimeOffset.UnixEpoch, null, false, true, lines.Length, null) { Version = [7] }, lines);

    private static DeliveryNoteDetail Note(bool cancelled = false, string? receivedBy = null, bool ofOrder = true, decimal? price = null) => new(
        new DeliveryNoteItem(NoteId, "TF-000012", Branch, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", ofOrder ? Guid.NewGuid() : null, ofOrder ? "MS-000042" : null, Movement,
            receivedBy, new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero), "Ayşe Yılmaz", cancelled, 1),
        "Merkez Depo", cancelled ? DateTimeOffset.UnixEpoch : null,
        [new DeliveryNoteLine(Guid.NewGuid(), "RLM-1", "6205 ZZ", "Sabit bilyalı rulman", "SKF", 24, "Adet", 2, "Koli") { UnitPrice = price, Currency = price is null ? null : "TRY" }]) { CompanyName = "Rulman Ticaret A.Ş." };

    [Fact]
    public void A_delivery_starts_with_what_is_ready_and_a_shelf_row_carries_its_shelf()
    {
        var (ready, notPicked, done) = (Line("A", 10, delivered: 2, reserved: 1, outgoing: 3), Line("B", 5, allocated: 3, free: 1), Line("C", 4, delivered: 4));
        var order = Order(CustomerOrderType.Order, ready, notPicked, done);

        var rows = DeliverRow.For(order);
        var row = Assert.Single(rows);
        Assert.Equal((ready.ProductId, 4m, false), (row.Line.ProductId, row.Quantity, row.FromShelf));

        // "Raftan ver": what the order still takes beyond what is ready, as far as it is there.
        Assert.Equal((4m, 5m, 0m), (DeliverRow.LeftOnShelves(ready), DeliverRow.LeftOnShelves(notPicked), DeliverRow.LeftOnShelves(done)));
        var shelf = new DeliverRow(notPicked, fromShelf: true);
        Assert.Equal(4m, shelf.Quantity);
        Assert.Equal("Raf seçin.", shelf.Problem);
        shelf.Bin = new BinInfo(Guid.NewGuid(), Branch, "DEPO", BinKind.Shelf, "AA01", null, true, true);
        Assert.Null(shelf.Problem);

        row.Quantity = 3;
        Assert.Equal(
            [new DeliverLine(ready.ProductId, 3), new DeliverLine(notPicked.ProductId, 4) { FromBinId = shelf.Bin.Id }],
            DeliverRow.Lines([row, shelf], all: false));
        Assert.Equal(4m, DeliverRow.Lines([row, shelf], all: true)[0].Quantity); // all that was shown as ready
    }

    [Fact]
    public void An_order_nothing_was_picked_for_starts_with_its_shelf_rows_and_a_reservation_never_has_any()
    {
        Assert.Equal([(true, 3m)], DeliverRow.For(Order(CustomerOrderType.Order, Line("A", 5, allocated: 3))).Select(r => (r.FromShelf, r.Quantity ?? 0)));
        Assert.Empty(DeliverRow.For(Order(CustomerOrderType.Reservation, Line("A", 5, allocated: 3))));
        Assert.False(DeliverRow.MayTakeFromShelf(Order(CustomerOrderType.Reservation), Line("A", 5)));
        Assert.True(DeliverRow.MayTakeFromShelf(Order(CustomerOrderType.Order), Line("A", 5)));
        Assert.False(DeliverRow.MayTakeFromShelf(Order(CustomerOrderType.Order), Line("A", 5, delivered: 5)));
    }

    /// <summary>T2-09, K4: of a lowered order only what it still wants is given; a cancelled one gives nothing, from its areas or a shelf.</summary>
    [Fact]
    public void What_is_to_be_put_back_is_not_offered_to_the_customer()
    {
        var lowered = Line("A", 2, outgoing: 5) with { PutBack = 3 };
        var unwanted = Line("B", 0, outgoing: 1) with { PutBack = 1 };

        var row = Assert.Single(DeliverRow.For(Order(CustomerOrderType.Order, lowered, unwanted)));
        Assert.Equal((lowered.ProductId, 2m), (row.Line.ProductId, row.Quantity));
        row.Quantity = 1;
        Assert.Equal(2m, DeliverRow.Lines([row], all: true)[0].Quantity);

        var cancelled = Order(CustomerOrderType.Order, Line("A", 5, outgoing: 2, free: 9) with { PutBack = 2 });
        Assert.Empty(DeliverRow.For(cancelled with { Header = cancelled.Header with { CancelledAt = DateTimeOffset.UnixEpoch } }));
    }

    /// <summary>What another location sends for the order is not given from the shelf too: the server refuses it (T2-08, K4).</summary>
    [Fact]
    public void What_comes_from_elsewhere_is_not_offered_from_the_shelf()
    {
        var part = Line("A", 5, allocated: 2, free: 9) with { Coming = 3 };
        var all = Line("B", 5, free: 9) with { Coming = 5 };
        var order = Order(CustomerOrderType.Order, part, all);

        Assert.Equal((2m, 0m), (DeliverRow.LeftOnShelves(part), DeliverRow.LeftOnShelves(all)));
        Assert.True(DeliverRow.MayTakeFromShelf(order, part));
        Assert.False(DeliverRow.MayTakeFromShelf(order, all));
        var row = Assert.Single(DeliverRow.For(order));
        Assert.Equal((part.ProductId, 2m, true), (row.Line.ProductId, row.Quantity, row.FromShelf));
        Assert.Empty(DeliverRow.For(Order(CustomerOrderType.Order, all)));
    }

    [Fact]
    public void Only_changed_document_prices_go_and_who_may_write_which_follows_the_permissions()
    {
        var (priced, empty, untouched) = (Line("A", 1) with { UnitPrice = 120, Currency = "TRY" }, Line("B", 1), Line("C", 1) with { UnitPrice = 5, Currency = "EUR", Rate = 40 });
        List<OrderPriceRow> rows = [new(priced), new(empty), new(untouched)];
        Assert.DoesNotContain(rows, r => r.Changed);

        (rows[0].UnitPrice, rows[1].UnitPrice, rows[1].Currency, rows[1].Rate) = (null, 7.5m, "USD", 42);
        var request = OrderPriceRow.Request(Order(CustomerOrderType.Order, priced, empty, untouched), rows);

        Assert.Equal([7], request.Version);
        Assert.Equal([new OrderPrice(priced.ProductId, null), new OrderPrice(empty.ProductId, 7.5m, "USD", 42)], request.Lines);

        Assert.True(rows[0].MayWrite(mayFill: false, mayChange: true));
        Assert.False(rows[0].MayWrite(mayFill: true, mayChange: false));
        Assert.True(rows[1].MayWrite(mayFill: true, mayChange: false));
        Assert.False(rows[1].MayWrite(mayFill: false, mayChange: true));
    }

    [Fact]
    public void The_price_of_a_written_sale_opens_in_the_unit_it_was_sold_in()
    {
        var box = new ProductFormUnit(Guid.NewGuid(), "Koli", 12);
        var piece = new ProductFormUnit(Guid.NewGuid(), "Adet", 1);
        SalePriceDetail Sale(decimal? price, int sequence, params SaleWrittenPrice[] written) =>
            new(Movement, Guid.NewGuid(), "RLM-1", "6205", 24, "Adet", price, price is null ? null : "TRY", null, sequence, true, written, [], [piece, box]);

        Assert.Equal((1000m, box.UnitId), SalePriceScreen.Start(Sale(83.3333m, 0, new SaleWrittenPrice(1000, "TRY", null, "Koli", 24))));
        Assert.Equal((1200m, box.UnitId), SalePriceScreen.Start(Sale(100, 1, new SaleWrittenPrice(1000, "TRY", null, "Koli", 24)))); // corrected since
        Assert.Equal((1000m, box.UnitId), SalePriceScreen.Start(Sale(83.3333m, 1, new SaleWrittenPrice(null, null, null, "Koli", 24)))); // the rounding of the base price is not shown
        Assert.Equal((12.5m, (Guid?)null), SalePriceScreen.Start(Sale(12.5m, 0, new SaleWrittenPrice(12.5m, "TRY", null, "Adet", 24))));
        Assert.Equal((null, (Guid?)null), SalePriceScreen.Start(Sale(null, 0, new SaleWrittenPrice(10, "TRY", null, "Adet", 12), new SaleWrittenPrice(110, "TRY", null, "Koli", 12))));
    }

    /// <summary>A price per base unit in another unit, as it was agreed: with its eight decimals and as it was kept before, with four.</summary>
    [Theory]
    [InlineData("8.33333333", "12", "100")]
    [InlineData("1.42714286", "7", "9.99")]
    [InlineData("8.3333", "12", "100")]
    [InlineData("0.0012345", "1000", "1.2345")]
    [InlineData("8.33333333", "5", "41.6667")]
    [InlineData("1.25", "0.001", "0.00125")]
    [InlineData("8.33333333", "1", "8.33333333")]
    [InlineData("0.00069444", "144000", "100")]
    public void A_price_per_base_unit_reads_as_the_one_agreed_per_unit(string each, string factor, string agreed)
    {
        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);

        Assert.Equal(Number(agreed), SalePriceScreen.PerUnit(Number(each), Number(factor)));
    }

    [Fact]
    public void A_price_shows_four_decimals_at_most_and_all_it_is_kept_with_only_where_it_is_corrected()
    {
        decimal[] prices = [125.00000000m, 0.0125m, 8.33333333m, 1234.5m];
        Assert.Equal(["125,00", "0,0125", "8,3333", "1.234,50"], prices.Select(OperationTexts.Price));
        Assert.Equal(["125,00", "0,0125", "8,33333333", "1.234,50"], prices.Select(OperationTexts.KeptPrice));
        Assert.Equal("8,3333 TRY", ReportTexts.Price(new ReportPrice(8.33333333m, "TRY", null)));
        var hinted = new OperationLineModel { LastPrice = new LastSalePrice(8.33333333m, "TRY", null, null, new DateOnly(2026, 12, 26), 12) };
        Assert.StartsWith("8,3333 TL / ", hinted.LastPriceText, StringComparison.Ordinal);
    }

    [Fact]
    public void A_sale_line_carries_its_price_only_for_who_may_see_prices_and_a_rate_only_with_a_foreign_currency()
    {
        var line = new OperationLineModel { Quantity = 2, UnitPrice = 10, Currency = "EUR", Rate = 48 };
        var plain = new OperationLine(Guid.NewGuid(), 2);

        Assert.Equal((10m, "EUR", 48m), Of(line.Priced(plain, mayPrice: true)));
        Assert.Equal(((decimal?)null, (string?)null, (decimal?)null), Of(line.Priced(plain, mayPrice: false)));
        Assert.Equal((10m, "EUR", 48m), Of(line.ToLine(StockOperationKind.Sale, mayPrice: true)));
        line.Currency = "TRY";
        Assert.Null(line.Priced(plain, mayPrice: true).Rate);
        line.UnitPrice = null;
        Assert.Equal(plain, line.Priced(plain, mayPrice: true)); // it may stay empty

        static (decimal?, string?, decimal?) Of(OperationLine written) => (written.UnitPrice, written.Currency, written.Rate);
    }

    [Fact]
    public async Task The_last_sale_price_is_asked_only_for_a_customer_and_an_older_answer_is_dropped()
    {
        var asked = new List<TaskCompletionSource<object>>();
        var operations = Fake.Of<IStockOperationsClient>((_, _) =>
        {
            asked.Add(new TaskCompletionSource<object>());
            return asked[^1].Task;
        });
        var line = new OperationLineModel { Product = new ProductStockForm(Guid.NewGuid(), "RLM-1", "6205", true, Guid.NewGuid(), "Adet", false, [], false, false) };
        static object Price(decimal price) => ApiResult<LastSalePriceResult>.Success(new LastSalePriceResult(new LastSalePrice(price, "TRY", null, null, default, 1)));

        await line.ReadLastPriceAsync(operations, null);
        Assert.Empty(asked);

        var first = line.ReadLastPriceAsync(operations, Guid.NewGuid());
        var second = line.ReadLastPriceAsync(operations, Guid.NewGuid());
        asked[1].SetResult(Price(20));
        asked[0].SetResult(Price(10));
        await Task.WhenAll(first, second);
        Assert.Equal(20m, line.LastPrice?.UnitPrice);

        await line.ReadLastPriceAsync(operations, null); // the customer was cleared
        Assert.Null(line.LastPrice);
    }

    [Fact]
    public void The_queries_name_only_the_filters_that_are_set()
    {
        var party = Guid.NewGuid();
        Assert.Equal("skip=0&take=50", new DeliveryNoteQuery().ToQueryString());
        Assert.Equal($"skip=50&take=50&branchId={Branch}&partyId={party}&source=counter&q=TF-12&from=2026-12-01&to=2026-12-31",
            new DeliveryNoteQuery(Branch, party, DeliveryNoteSource.Counter, " TF-12 ", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), 50).ToQueryString());
        Assert.Equal("skip=0&take=50&includeReserved=true&q=MS-1", new OutgoingQuery(IncludeReserved: true, Code: "MS-1").ToQueryString());
    }

    [Fact]
    public void A_price_entry_of_the_history_says_so_with_or_without_the_price()
    {
        var entry = new OrderHistoryEntry(OrderEventKind.HeaderChanged, DateTimeOffset.UnixEpoch, "Ayşe", Guid.NewGuid(), "RLM-1", "6205", null, null, null, "Fiyat: 120,00 TL → 130,00 TL");

        Assert.Equal("6205: Fiyat: 120,00 TL → 130,00 TL", OrderScreen.HistoryText(entry));
        Assert.Equal("6205: fiyat değişti", OrderScreen.HistoryText(entry with { Note = null })); // a user without the price permission
        Assert.Equal("Bilgiler değişti", OrderScreen.HistoryText(entry with { ProductId = null, InternalCode = null, Designation = null, Note = null }));
    }

    [Fact]
    public async Task The_slip_on_paper_shows_no_price_and_says_when_it_is_cancelled()
    {
        var paper = await PaperAsync(Note(price: 987.65m, receivedBy: "Mehmet Usta"));
        Assert.All(["TF-000012", "26.12.2026", "Rulman Ticaret A.Ş.", "Merkez Depo", "Sabit bilyalı rulman", "Çelik Makina", "MS-000042", "RLM-1", "6205 ZZ", "SKF", "2 Koli", "24 Adet", "Mehmet Usta", "Teslim alan", "Teslim eden", "Ayşe Yılmaz", "İmza"],
            text => Assert.Contains(text, paper, StringComparison.Ordinal));
        Assert.All(["987", "Fiyat", "İPTAL"], text => Assert.DoesNotContain(text, paper, StringComparison.Ordinal));

        Assert.True(paper.IndexOf("Rulman Ticaret", StringComparison.Ordinal) < paper.IndexOf("TF-000012", StringComparison.Ordinal), "The slip does not begin with the company.");
        var named = Note();
        var twice = await PaperAsync(named with { Lines = [named.Lines[0] with { Name = "6205 zz" }] });
        Assert.DoesNotContain("6205 zz", twice, StringComparison.Ordinal); // the name says no more than the designation

        // The head of the table repeats on every page of the paper: it names the slip, its customer and a cancellation (P-7).
        Assert.Contains("Teslim fişi TF-000012 · Çelik Makina", Head(paper), StringComparison.Ordinal);
        var cancelled = await PaperAsync(Note(cancelled: true));
        Assert.Contains("TF-000012 · Çelik Makina · İPTAL", Head(cancelled), StringComparison.Ordinal);
        Assert.Contains(">İPTAL<", cancelled, StringComparison.Ordinal);
        Assert.InRange(cancelled.IndexOf("İmza", StringComparison.Ordinal), 0, cancelled.IndexOf("</table>", StringComparison.Ordinal)); // so a page with the signatures alone has the head too
        Assert.DoesNotContain("Sipariş", await PaperAsync(Note(ofOrder: false)), StringComparison.Ordinal);

        // Nobody was named: the line stays, for a name written by hand, and the two signatures stay level (B-12).
        Assert.Contains("<span>Teslim alan</span><b class=\"slip-name\"></b><div class=\"slip-sign\">", await PaperAsync(Note(receivedBy: null)), StringComparison.Ordinal);

        static string Head(string html) => html[html.IndexOf("<thead>", StringComparison.Ordinal)..html.IndexOf("</thead>", StringComparison.Ordinal)];

        static async Task<string> PaperAsync(DeliveryNoteDetail note)
        {
            await using var screen = ComponentRenderer.Create(services =>
                services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, _) => Task.FromResult<object>(ApiResult<DeliveryNoteDetail>.Success(note)))));
            return await screen.HtmlAsync(await screen.ShowAsync<DeliveryNotePrintPage>(new() { [nameof(DeliveryNotePrintPage.Id)] = NoteId }));
        }
    }

    [Fact]
    public async Task The_slip_on_the_screen_offers_the_price_only_to_who_may_see_prices()
    {
        static DeliveryNoteDetail Offered(bool canWrite, bool corrected)
        {
            var note = Note(price: 987.65m);
            return note with { Lines = [note.Lines[0] with { CanWritePrice = canWrite, IsPriceCorrected = corrected }] };
        }

        var seller = await PageAsync(Offered(canWrite: true, corrected: true), InventoryPermissions.PriceView);
        Assert.All(["987,65 TL", "Fiyatı düzelt", "Fişi yazdır", $"/teslim-fisleri/{NoteId}/yazdir"], text => Assert.Contains(text, seller, StringComparison.Ordinal));
        var perPiece = await PageAsync(Note(price: 8.33333333m), InventoryPermissions.PriceView);
        Assert.Contains("8,3333 TL / Adet", perPiece, StringComparison.Ordinal);
        var onlooker = await PageAsync(Offered(canWrite: false, corrected: true), InventoryPermissions.PriceView);
        Assert.All(["987,65 TL", "Fiyat geçmişi"], text => Assert.Contains(text, onlooker, StringComparison.Ordinal));
        Assert.DoesNotContain("düzelt", onlooker, StringComparison.Ordinal);
        var nothing = await PageAsync(Offered(canWrite: false, corrected: false), InventoryPermissions.PriceView);
        Assert.All(["geçmişi", "düzelt"], text => Assert.DoesNotContain(text, nothing, StringComparison.Ordinal));

        var warehouse = await PageAsync(Note());
        Assert.All(["Fiyat", "düzelt"], text => Assert.DoesNotContain(text, warehouse, StringComparison.Ordinal));
        Assert.Contains("İptal edildi", await PageAsync(Note(cancelled: true)), StringComparison.Ordinal);

        static async Task<string> PageAsync(DeliveryNoteDetail note, params string[] permissions)
        {
            await using var screen = ComponentRenderer.CreateFor([DeliveryNotePermissions.View, .. permissions], services =>
                services.AddSingleton(Fake.Of<IDeliveryNotesClient>((_, _) => Task.FromResult<object>(ApiResult<DeliveryNoteDetail>.Success(note)))));
            return await screen.HtmlAsync(await screen.ShowAsync<DeliveryNotePage>(new() { [nameof(DeliveryNotePage.Id)] = NoteId }));
        }
    }

    [Fact]
    public async Task The_delivery_window_asks_who_took_the_goods_and_never_a_price()
    {
        var html = await DialogAsync<DeliverOrderDialog>(
            Order(CustomerOrderType.Order, Line("A", 5, outgoing: 3) with { UnitPrice = 120, Currency = "TRY" }), InventoryPermissions.PriceView);

        Assert.All(["Teslim alan", "Gidecekler'den", "Raftan ver"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.All(["Birim fiyat", "Para birimi"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(2, 0)]
    [InlineData(2, 3)]
    public async Task Cancelling_an_order_says_which_picked_goods_are_to_be_put_back_and_asks_for_no_shelf(int reserved, int outgoing)
    {
        var html = await DialogAsync<CancelOrderDialog>(Order(CustomerOrderType.Order, Line("A", 5, reserved: reserved), Line("B", 5, outgoing: outgoing)));

        Assert.Equal(reserved + outgoing > 0, html.Contains("Hazırlanmış mal Rafa Geri Al sayfasına düşer.", StringComparison.Ordinal));
        Assert.Equal((reserved > 0, outgoing > 0), (html.Contains("· 2 Adet", StringComparison.Ordinal), html.Contains("· 3 Adet", StringComparison.Ordinal)));
        Assert.DoesNotContain("Raf", html.Replace("Rafa Geri Al sayfasına", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_price_window_warns_that_a_written_sale_keeps_its_price()
    {
        var html = await DialogAsync<OrderPricesDialog>(Order(CustomerOrderType.Order, Line("A", 5)), InventoryPermissions.PriceView, InventoryPermissions.ReservationsCreate);

        Assert.Contains("Yazılmış satışın fiyatı teslim fişinden ya da Hareket Geçmişi'nden düzeltilir.", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_order_page_tells_the_areas_apart_and_lists_its_slips()
    {
        var order = Order(CustomerOrderType.Order, Line("A", 10, delivered: 1, reserved: 2, outgoing: 3, allocated: 0.5m)) with { DeliveryNotes = [Note(cancelled: true, receivedBy: "Mehmet Usta").Header] };
        await using var screen = ComponentRenderer.CreateFor(
            [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView, PickListPermissions.Execute, DeliveryNotePermissions.View],
            services =>
            {
                services.AddSingleton(Fake.Of<IOrdersClient>((_, _) => Task.FromResult<object>(ApiResult<OrderDetail>.Success(order))));
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<BinBranchSummary>>.Failed(["okunamadı"]))));
                services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ITransfersClient>((name, _) => throw new NotSupportedException(name)));
            });

        var html = await screen.HtmlAsync(await screen.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = order.Header.Id }));

        Assert.All(["Ayrılanlar", "Gidecekler", "Toplama listesi aç", "Teslim et", "Fiyat düzenle", "Teslim fişleri", "TF-000012", "Mehmet Usta", "İptal edildi"],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal(["10 Adet", "1", "2", "3", "0,5"], new[] { "İstenen", "Teslim edilen", "Ayrılanlar", "Gidecekler", "Tahsisli" }.Select(area => Cell(html, area)));

        // The text of the only line's cell under a heading.
        static string Cell(string html, string heading) => System.Text.RegularExpressions.Regex.Replace(
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, $"<td[^>]*data-label=\"{heading}\"[^>]*>(.*?)</td>", System.Text.RegularExpressions.RegexOptions.Singleline)).Groups[1].Value,
            "<[^>]*>", string.Empty).Trim();
    }

    [Fact]
    public async Task Gidecekler_offers_the_delivery_only_to_who_may_deliver()
    {
        var waiting = new OutgoingOrder(Guid.NewGuid(), "MS-000042", CustomerOrderType.Order, Branch, "DEPO", Guid.NewGuid(), "Çelik Makina", OrderPriority.Urgent, null, 3, 2,
            [new OutgoingLine(Guid.NewGuid(), "RLM-1", "6205 ZZ", "Adet", 3, 2)]);
        var operates = true;

        var seller = await PageAsync(InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver);
        Assert.All(["MS-000042", "Çelik Makina", "6205 ZZ", "3 Adet", "Acil", "Teslim et"], text => Assert.Contains(text, seller, StringComparison.Ordinal));
        Assert.DoesNotContain("Teslim et", await PageAsync(InventoryPermissions.ReservationsView), StringComparison.Ordinal);

        // With the permission, but only allowed to look at the order's location.
        operates = false;
        var onlooker = await PageAsync(InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver);
        Assert.Contains("MS-000042", onlooker, StringComparison.Ordinal);
        Assert.DoesNotContain("Teslim et", onlooker, StringComparison.Ordinal);

        async Task<string> PageAsync(params string[] permissions)
        {
            await using var screen = ComponentRenderer.CreateFor(permissions, services =>
            {
                services.AddSingleton(Fake.Of<IDistributionListsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IOrdersClient>((_, _) => Task.FromResult<object>(ApiResult<OutgoingOrderPage>.Success(new OutgoingOrderPage(1, [waiting])))));
                services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                    ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new BinBranchSummary(Branch, "DEPO", "Merkez Depo", operates, 2, 2)]))));
                services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Parties.IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Excel.IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Excel.IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["okunamadı"]))));
            });
            return await screen.HtmlAsync(await screen.ShowAsync<OutgoingPage>([]));
        }
    }

    /// <summary>The price that stands is nothing to save, in whichever unit it is said (P-12); a rate has no trailing zeros (P-10).</summary>
    [Fact]
    public async Task The_price_window_saves_only_a_price_that_is_another_one()
    {
        var box = new ProductFormUnit(Guid.NewGuid(), "Koli", 12);
        var sale = new SalePriceDetail(Movement, Guid.NewGuid(), "RLM-1", "6205", 24, "Adet", 9, "EUR", 48.500000m, 1, true, [new SaleWrittenPrice(10, "EUR", null, "Adet", 24)],
            [], [new ProductFormUnit(Guid.NewGuid(), "Adet", 1), box]);
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView], services =>
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(sale)))));
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<SalePriceDialog>("Pencere",
            new DialogParameters { [nameof(SalePriceDialog.MovementId)] = sale.MovementId, [nameof(SalePriceDialog.ProductId)] = sale.ProductId }));

        Assert.True(screen.Button("Fiyatı kaydet").Disabled);
        Assert.Contains("value=\"48,5\"", await screen.HtmlAsync(root), StringComparison.Ordinal);
        await screen.TypeAsync("Yeni fiyat", "8,5");
        Assert.False(screen.Button("Fiyatı kaydet").Disabled);

        Assert.False(SalePriceScreen.IsChanged(sale, 9.00m, null, "EUR", 48.5m));
        Assert.False(SalePriceScreen.IsChanged(sale, 108, box.UnitId, "EUR", 48.5m));
        Assert.True(SalePriceScreen.IsChanged(sale, 9, box.UnitId, "EUR", 48.5m));
        Assert.True(SalePriceScreen.IsChanged(sale, 9, null, "USD", 48.5m));
        Assert.True(SalePriceScreen.IsChanged(sale, 9, null, "EUR", null));
        Assert.False(SalePriceScreen.IsChanged(sale, null, null, "EUR", null)); // an empty box is no price
        var empty = sale with { UnitPrice = null, Currency = null, Rate = null, Sequence = 0 };
        Assert.True(SalePriceScreen.IsChanged(empty, 0, null, "TRY", null));
        Assert.False(SalePriceScreen.IsChanged(sale with { Currency = "TRY", Rate = null }, 9, null, "TRY", 48.5m)); // liras have no rate
        Assert.Equal("48.5", new OrderPriceRow(Line("A", 1) with { UnitPrice = 9, Currency = "EUR", Rate = 48.500000m }).Rate!.Value.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// The button waits for what the server would write, and for nothing else: 100 a box is another price than the 8,3333 a
    /// piece kept before prices had eight decimals, although the window reads that as 100.
    /// </summary>
    [Theory]
    [InlineData("8.3333", "100", "12")]
    [InlineData("8.33333333", "100", "12")]
    [InlineData("8.33333333", "99.9996", "12")]
    [InlineData("8.33333333", "41.6667", "5")]
    [InlineData("8.33333333", "41.6666", "5")]
    [InlineData("8.33333333", "8.3333", "1")]
    [InlineData("8.33333333", "8.33333333", "1")]
    [InlineData("0.00333333", "100", "30000")]
    [InlineData("0.00333333", "99.9999", "30000")]
    [InlineData("0.00333333", "99.99", "30000")]
    [InlineData("1.25", "0.00125", "0.001")]
    [InlineData("1.25", "0.0013", "0.001")]
    [InlineData("9", "108", "12")]
    public void The_price_window_saves_exactly_what_the_server_would_write(string stands, string price, string factor)
    {
        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var (each, typed) = (Number(stands), Number(price));
        var unit = new ProductFormUnit(Guid.NewGuid(), "Koli", Number(factor));
        var sale = new SalePriceDetail(Movement, Guid.NewGuid(), "RLM-1", "6205", 24, "Adet", each, "TRY", null, 1, true, [], [], [new ProductFormUnit(Guid.NewGuid(), "Adet", 1), unit]);

        Assert.Equal(SalePriceRules.ToBase(typed, unit.Factor, each) != each, SalePriceScreen.IsChanged(sale, typed, unit.UnitId, "TRY", null));
        Assert.True(SalePriceScreen.IsChanged(sale, decimal.MaxValue, unit.UnitId, "TRY", null)); // the server refuses it in words
    }

    [Fact]
    public async Task A_price_kept_with_four_decimals_is_repaired_by_saving_the_box_price_the_window_opens_with()
    {
        var box = new ProductFormUnit(Guid.NewGuid(), "Koli", 12);
        var sale = new SalePriceDetail(Movement, Guid.NewGuid(), "RLM-1", "6205", 12_000, "Adet", 8.3333m, "TRY", null, 1, true, [new SaleWrittenPrice(null, null, null, "Koli", 12_000)],
            [], [new ProductFormUnit(Guid.NewGuid(), "Adet", 1), box]);
        var sent = new List<SetSalePriceRequest>();
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView, InventoryPermissions.PriceChange], services =>
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, args) =>
            {
                sent.AddRange(args.OfType<SetSalePriceRequest>());
                return Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(sale));
            })));
        await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<SalePriceDialog>("Pencere",
            new DialogParameters { [nameof(SalePriceDialog.MovementId)] = sale.MovementId, [nameof(SalePriceDialog.ProductId)] = sale.ProductId }));

        Assert.False(screen.Button("Fiyatı kaydet").Disabled);
        await screen.ClickAsync("Fiyatı kaydet");

        Assert.Equal((100m, (Guid?)box.UnitId), (Assert.Single(sent).UnitPrice, sent[0].UnitId));
    }

    /// <summary>The same shape on "Yeni sipariş": the location is chosen in a part of the page, and saving waits for it (B-9).</summary>
    [Fact]
    public async Task A_location_chosen_on_a_new_order_makes_it_saveable()
    {
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.ReservationsCreate], services =>
        {
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
            {
                nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Branch, "DEPO", "Merkez Depo", true, 2, 2), new(Guid.NewGuid(), "M2", "Mağaza", true, 2, 2)]),
                nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([]),
                _ => throw new NotSupportedException(name),
            })));
            services.AddSingleton(Fake.Of<IStockClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<Otomasyon.Web.Ui.Parties.IPartiesClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["okunamadı"]))));
        });
        await screen.ShowAsync<NewOrderPage>([]);
        Assert.True(Save().Disabled);

        await screen.RunAsync(() => screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Branch));

        Assert.False(Save().Disabled);

        MudButton Save() => screen.Parts<MudButton>().Single(b => b.Class?.Contains("op-save", StringComparison.Ordinal) == true);
    }

    /// <summary>
    /// The price typed in the box reaches the window's button (browser check B-9). The value goes through the box: set in the
    /// row it would hide that the box writes into the row without telling the window.
    /// </summary>
    [Fact]
    public async Task A_price_typed_in_fiyat_duzenle_can_be_saved()
    {
        var sent = new List<ChangeOrderPricesRequest>();
        var order = Order(CustomerOrderType.Order, Line("A", 5) with { UnitPrice = 80, Currency = "TRY" }, Line("B", 5));
        await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceChange], services =>
            services.AddSingleton(Fake.Of<IOrdersClient>((_, args) =>
            {
                sent.Add((ChangeOrderPricesRequest)args[1]!);
                return Task.FromResult<object>(ApiResult<OrderOperationResult>.Success(new OrderOperationResult(order, null)));
            })));
        await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<OrderPricesDialog>("Fiyat düzenle", new DialogParameters { ["Order"] = order }));
        Assert.True(screen.Button("Fiyatları kaydet").Disabled);

        await screen.TypeAsync("Fiyat (1 Adet)", "83,5");
        Assert.False(screen.Button("Fiyatları kaydet").Disabled);
        await screen.TypeAsync("Fiyat (1 Adet)", "80");
        Assert.True(screen.Button("Fiyatları kaydet").Disabled); // as it was: nothing to save

        await screen.TypeAsync("Fiyat (1 Adet)", "83,5");
        await screen.ClickAsync("Fiyatları kaydet");
        Assert.Equal((order.Lines[0].ProductId, (decimal?)83.5m), (Assert.Single(sent).Lines![0].ProductId, sent[0].Lines![0].UnitPrice));
    }

    [Fact]
    public async Task The_window_of_a_written_price_shows_its_history_and_the_box_only_to_who_may_write()
    {
        SalePriceDetail Sale(bool canWrite) => new(Movement, Guid.NewGuid(), "RLM-1", "6205", 24, "Adet", 9, "TRY", null, 1, canWrite, [new SaleWrittenPrice(10, "TRY", null, "Adet", 24)],
            [new SalePriceChange(1, 9, "TRY", null, 10, "TRY", null, "iskonto", DateTimeOffset.UnixEpoch, "Ayşe")], [new ProductFormUnit(Guid.NewGuid(), "Adet", 1)]);

        var writer = await WindowAsync(Sale(canWrite: true));
        Assert.All(["Geçerli fiyat", "9,00 TL", "10,00 TL", "Ayşe", "iskonto", "Yeni fiyat (1 Adet)", "Fiyatı kaydet"], text => Assert.Contains(text, writer, StringComparison.Ordinal));
        Assert.Contains("8,33333333 TL", await WindowAsync(Sale(canWrite: true) with { UnitPrice = 8.33333333m }), StringComparison.Ordinal); // what is corrected is shown as it is kept
        var reader = await WindowAsync(Sale(canWrite: false));
        Assert.Contains("iskonto", reader, StringComparison.Ordinal);
        Assert.All(["Yeni fiyat", "Fiyatı kaydet"], text => Assert.DoesNotContain(text, reader, StringComparison.Ordinal));

        static async Task<string> WindowAsync(SalePriceDetail sale)
        {
            await using var screen = ComponentRenderer.CreateFor([InventoryPermissions.PriceView], services =>
                services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(ApiResult<SalePriceDetail>.Success(sale)))));
            var root = await screen.ShowAsync<MudDialogProvider>([]);
            await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<SalePriceDialog>("Pencere",
                new DialogParameters { [nameof(SalePriceDialog.MovementId)] = sale.MovementId, [nameof(SalePriceDialog.ProductId)] = sale.ProductId }));
            return await screen.HtmlAsync(root);
        }
    }

    private static async Task<string> DialogAsync<TDialog>(OrderDetail order, params string[] permissions) where TDialog : Microsoft.AspNetCore.Components.IComponent
    {
        await using var screen = ComponentRenderer.CreateFor(permissions, services =>
        {
            services.AddSingleton(Fake.Of<IOrdersClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => throw new NotSupportedException(name)));
        });
        var root = await screen.ShowAsync<MudDialogProvider>([]);
        await screen.RunAsync(() => screen.Service<IDialogService>().ShowAsync<TDialog>("Pencere", new DialogParameters { ["Order"] = order }));
        return await screen.HtmlAsync(root);
    }
}
