using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.PutBacks;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Rafa Geri Al" (T2-09, step 4) and the pages that lead to it, drawn whole; their clients answer from here. What the server does
/// with a return is in <see cref="PutBackMoveTests"/>, what is listed in <see cref="PutBackListTests"/>.
/// </summary>
public sealed class PutBackScreenTests
{
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid Transfer = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid Boxed = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();

    private static readonly BinInfo Shelf = Bin("AB01");
    private static readonly BinInfo OtherShelf = Bin("AC02");
    private static readonly BinInfo Incoming = Bin("GELENLER") with { Kind = BinKind.Incoming };

    private const string Put = "Rafa koy";
    private const string Resend = "Yeniden gönder";
    private const string Take = "Önerilen: AB01 · kullan";
    private const string ToList = "Listeye git";

    private static readonly string[] Everything =
    [
        InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsDeliver,
        InventoryPermissions.PriceView, InventoryPermissions.PriceChange, InventoryPermissions.BinsView, InventoryPermissions.StockView,
        TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, PickListPermissions.Execute,
    ];

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static BinInfo Bin(string code) => new(Guid.NewGuid(), Depot, "DEPO", BinKind.Shelf, code, null, true, true);

    private static PutBackRow Row(decimal quantity, BinInfo? previous, Guid? product = null, bool tracks = true, BinInfo? suggested = null, string? reason = null) => new(
        product ?? Bearing, product == Belt ? "KYS-1" : "RLM-1", product == Belt ? "SPB 2000" : "6205 ZZ", "Adet", false, quantity, Guid.NewGuid(), new DateOnly(2026, 3, 7), Boxed, "Kutulu", tracks)
    {
        PreviousBinId = previous?.Id, PreviousBinCode = previous?.Code, SuggestedBinId = (suggested ?? previous)?.Id, SuggestedBinCode = (suggested ?? previous)?.Code, Reason = reason,
    };

    private static PutBackDocument OfOrder(bool cancelled, params PutBackRow[] rows) =>
        new(DocumentKind.CustomerOrder, Order, "MS-000042", Depot, "DEPO", cancelled, rows) { PartyName = "Çelik Makina" };

    private static PutBackDocument OfTransfer(params PutBackRow[] rows) =>
        new(DocumentKind.Transfer, Transfer, "TR-000007", Depot, "DEPO", true, rows) { OrderCode = "MS-000099" };

    // The page

    [Fact]
    public async Task The_page_names_each_document_and_where_its_goods_came_from()
    {
        await using var place = new Place(
            OfOrder(false, Row(3, Shelf), Row(2, OtherShelf, Belt, tracks: false, suggested: Incoming, reason: "AC02 sayımda")), OfTransfer(Row(4, null, suggested: Shelf)));
        await place.OpenAsync();
        var html = await place.HtmlAsync();

        Assert.All(["MS-000042", "Azaltıldı", "Çelik Makina", "TR-000007", "İptal edildi", "Sipariş MS-000099", "DEPO", "6205 ZZ", "RLM-1", "3 Adet", "07.03.2026", "Kutulu",
            "AC02 sayımda", "Önerilen: Gelenler · kullan", $"/siparisler/{Order}", $"/transferler/{Transfer}"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Matches("<h4[^>]*>\\s*AB01\\s*</h4>", html); // the shelf they came from, large
        Assert.Equal(2, html.Split("Önceki raf").Length - 1); // the transfer's goods were picked nowhere here
        Assert.Equal(2, place.Screen.Parts<MudSelect<Guid>>().Count(s => s.Label == "Muhafaza durumu")); // not for a product whose condition nobody tracks
        Assert.Equal([3m, 2m, 4m], place.Screen.Parts<QuantityField>().Select(q => q.Quantity));
        Assert.Equal(3, place.Screen.Buttons(Put).Count);

        place.Documents = [];
        await place.SignalAsync(Depot);
        html = await place.HtmlAsync();
        Assert.Contains("Rafa geri alınacak mal yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("MS-000042", html, StringComparison.Ordinal);
    }

    /// <summary>F-2: the suggestion is written by a tap only; one press sends one line of the goods in the row, and no more than what is unwanted.</summary>
    [Fact]
    public async Task One_press_puts_one_row_on_the_shelf_the_user_took()
    {
        var (row, other) = (Row(3, Shelf), Row(2, OtherShelf, Belt));
        await using var place = new Place(OfOrder(true, row, other));
        await place.OpenAsync();
        Assert.All(place.Screen.Parts<BinPicker>(), p => Assert.Null(p.Value));
        Assert.All(place.Screen.Buttons(Put), b => Assert.True(b.Disabled));

        await place.Screen.ClickAsync(Take);
        Assert.Equal(["B:DEPO:AB01"], place.Resolved);
        Assert.Equal([Shelf, null], place.Screen.Parts<BinPicker>().Select(p => p.Value));
        Assert.Empty(place.Screen.Buttons(Take));
        Assert.Equal([false, true], place.Screen.Buttons(Put).Select(b => b.Disabled));

        place.After = [OfOrder(true, other)];
        await place.Screen.ClickAsync(Put);

        var (document, body) = Assert.Single(place.Sent);
        var sent = Assert.IsType<ReturnOrderRequest>(body);
        Assert.Equal((Order, true, (string?)null), (document, sent.OnlyUnwanted, sent.Note));
        Assert.Equal([new ReturnLine(Bearing, 3, Shelf.Id) { FromBatchId = row.BatchId, FromConditionId = Boxed }], sent.Lines!);
        Assert.NotEmpty(sent.IdempotencyKey!);
        Assert.Equal(["6205 ZZ → AB01: 3 Adet rafa geri alındı."], place.Said);
        Assert.Single(place.Screen.Buttons(Put));
        Assert.DoesNotContain("6205 ZZ", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>F-5, F-8: a transfer's goods go through the transfer, with the condition the user gave them; what is left is a new row.</summary>
    [Fact]
    public async Task Goods_of_a_transfer_go_back_with_another_condition_and_in_parts()
    {
        var row = Row(4, Shelf);
        await using var place = new Place(OfTransfer(row));
        await place.OpenAsync();
        var condition = place.Screen.Parts<MudSelect<Guid>>().Single(s => s.Label == "Muhafaza durumu");
        Assert.Equal(Boxed, condition.GetState(x => x.Value));
        await place.Screen.RunAsync(() => condition.ValueChanged.InvokeAsync(Open));
        await place.ChooseAsync(OtherShelf);
        await place.Screen.TypeAsync("Miktar", "1");
        place.After = [OfTransfer(row with { Quantity = 3 })];
        await place.Screen.ClickAsync(Put);

        var (document, body) = Assert.Single(place.Sent);
        Assert.Equal(Transfer, document);
        Assert.Equal(
            [new TransferReturnLine(Bearing, 1, OtherShelf.Id) { FromBatchId = row.BatchId, FromConditionId = Boxed, ToConditionId = Open }],
            Assert.IsType<ReturnTransferRequest>(body).Lines!);
        Assert.Equal([3m], place.Typed());
        Assert.Null(place.Screen.Parts<BinPicker>().Single().Value); // what is left may lie elsewhere
    }

    /// <summary>F-12: what goes again is what was sent, with its key, whatever the list shows by then; the server says that it knew it.</summary>
    [Fact]
    public async Task A_lost_answer_is_asked_for_again_with_the_same_request()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Answer = Unanswered };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.ClickAsync(Put);
        Assert.Contains("Yanıt gelmedi; işlem kaydedilmiş olabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Parts<QuantityField>()[0].Disabled);
        Assert.False(place.Screen.Parts<QuantityField>()[1].Disabled);

        // A colleague's step shows another figure; what was sent stays as it was sent.
        place.Documents = [place.Documents[0] with { Rows = [place.Documents[0].Rows[0] with { Quantity = 1 }, place.Documents[0].Rows[1]] }];
        await place.SignalAsync(Depot);
        Assert.Contains("<b>3 Adet</b>", await place.HtmlAsync(), StringComparison.Ordinal);

        // It was written: the list has the row no more, but the user has no answer yet.
        place.Documents = [OfOrder(true, place.Documents[0].Rows[1])];
        await place.SignalAsync(Depot);
        Assert.Contains("6205 ZZ", await place.HtmlAsync(), StringComparison.Ordinal);
        (place.Answer, place.Posted) = (null, true);
        await place.Screen.ClickAsync(Resend);

        Assert.Equal(2, place.Sent.Count);
        Assert.Equal(JsonSerializer.Serialize(place.Sent[0].Body, place.Sent[0].Body.GetType()), JsonSerializer.Serialize(place.Sent[1].Body, place.Sent[1].Body.GetType()));
        Assert.Contains("daha önce kaydedilmişti", Assert.Single(place.Said), StringComparison.Ordinal);
        Assert.DoesNotContain("6205 ZZ", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons(Resend));
    }

    /// <summary>F-10, F-11: the reason is said and the list read again; what is still there keeps what was typed and is sent under a new key.</summary>
    [Fact]
    public async Task A_refusal_reads_the_list_again_and_is_said_when_the_row_is_gone()
    {
        var row = Row(3, Shelf);
        await using var place = new Place(OfOrder(false, row)) { Answer = ApiResult.Failed(["Sipariş değişti; listeyi yenileyin."]) };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.TypeAsync("Miktar", "2");
        place.Documents = [OfOrder(false, row with { Quantity = 1 })];
        await place.Screen.ClickAsync(Put);

        var html = await place.HtmlAsync();
        Assert.Contains("Sipariş değişti; listeyi yenileyin.", html, StringComparison.Ordinal);
        Assert.Contains("<b>1 Adet</b>", html, StringComparison.Ordinal);
        Assert.Equal((2m, Shelf), (place.Typed()[0], place.Screen.Parts<BinPicker>().Single().Value));

        place.Documents = [];
        await place.Screen.ClickAsync(Put);
        Assert.Contains("MS-000042 · Rafa geri al kaydedilmedi: Sipariş değişti; listeyi yenileyin.", Assert.Single(place.Said), StringComparison.Ordinal);
        Assert.Contains("Rafa geri alınacak mal yok.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.NotEqual(((ReturnOrderRequest)place.Sent[0].Body).IdempotencyKey, ((ReturnOrderRequest)place.Sent[1].Body).IdempotencyKey);
    }

    /// <summary>A refusal about a box is written under it.</summary>
    [Fact]
    public async Task A_refused_shelf_is_said_under_its_box()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)))
        {
            Answer = new ApiResult { Errors = ["Raf sayımda."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].toBinId"] = ["Raf sayımda."] } },
        };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.ClickAsync(Put);

        Assert.Equal("Raf sayımda.", place.Screen.Parts<BinPicker>().Single().Error);
        Assert.Empty(place.Screen.Parts<OperationErrorBand>().SelectMany(b => OperationTexts.BandErrors(b.Failure!, b.ShownElsewhere, b.LineFields, numberLines: false)));
    }

    /// <summary>Another device put a part back: a figure nobody touched follows, a typed one stays; another location's signal reads nothing.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public async Task The_list_follows_the_other_device(bool typed, int left)
    {
        var row = Row(3, Shelf);
        await using var place = new Place(OfOrder(true, row), OfTransfer(Row(1, OtherShelf, Belt)));
        await place.OpenAsync(Depot);
        await place.Screen.ClickAsync(Take);
        if (typed)
        {
            await place.Screen.TypeAsync("Miktar", "2");
        }

        place.Documents = [OfOrder(true, row with { Quantity = 1 })];
        await place.SignalAsync(Depot);
        Assert.Equal([(decimal)left], place.Typed());
        Assert.Equal(Shelf, place.Screen.Parts<BinPicker>().Single().Value);
        Assert.DoesNotContain("TR-000007", await place.HtmlAsync(), StringComparison.Ordinal);

        var reads = place.Reads.Count;
        place.Live.Send(new LiveSignal(LiveTopic.Reservations, [Bearing], [], [Shop], Order));
        await Task.Delay(1000, TestContext.Current.CancellationToken);
        Assert.Equal(reads, place.Reads.Count);
    }

    [Theory]
    [InlineData(LiveTopic.Reservations)]
    [InlineData(LiveTopic.Transfers)]
    [InlineData(LiveTopic.Stock)]
    [InlineData(LiveTopic.Picking)]
    public async Task The_list_is_read_again_for_what_changes_it(LiveTopic topic)
    {
        await using var place = new Place();
        await place.OpenAsync();
        await place.SignalAsync(Depot, topic);
    }

    [Fact]
    public async Task A_number_that_cannot_be_read_and_nothing_are_not_sent()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt)));
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.TypeAsync("Miktar", "0");
        Assert.True(place.Screen.Button(Put).Disabled);
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.KeyAsync("Miktar", "2x");
        Assert.True(place.Screen.Button(Put).Disabled);

        // A number nobody could read stops the page, as it does everywhere.
        await place.Screen.TypeAsync("Miktar", "2");
        await place.Screen.KeyAsync("Miktar", "x", nth: 1);
        Assert.False(place.Screen.Button(Put).Disabled);
        await place.Screen.ClickAsync(Put);

        Assert.Empty(place.Sent);
    }

    [Fact]
    public async Task A_double_tap_sends_once()
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Gate = gate.Task };
        await place.OpenAsync();
        await place.ChooseAsync(Shelf);
        await place.ChooseAsync(OtherShelf, nth: 1);
        var buttons = place.Screen.Buttons(Put);
        var taps = place.Screen.RunAsync(() => Task.WhenAll(buttons[0].OnClick.InvokeAsync(null), buttons[0].OnClick.InvokeAsync(null), buttons[1].OnClick.InvokeAsync(null)));
        gate.SetResult();
        await taps;

        Assert.Single(place.Sent);
    }

    /// <summary>What was sent and not answered, or refused after the page was left, is said on the next page.</summary>
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task A_page_left_says_what_may_have_been_written(bool answered, bool lost)
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place(OfOrder(true, Row(3, Shelf)))
        {
            Answer = lost ? Unanswered : ApiResult.Failed(["Raf sayımda."]), Gate = answered ? Task.CompletedTask : gate.Task,
        };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        var sending = place.Screen.ClickAsync(Put);
        if (answered)
        {
            await sending;
        }

        await place.Screen.LeaveAsync<PutBackPage>();
        gate.SetResult();
        await sending;

        Assert.Equal(lost ? "MS-000042 · Rafa geri al için yanıt gelmedi; kaydedilmiş olabilir. Rafa Geri Al sayfasına bakın."
            : "MS-000042 · Rafa geri al kaydedilmedi: Raf sayımda.", Assert.Single(place.Said));
    }

    /// <summary>A document's link opens the page at its location; only the locations the user works at are offered.</summary>
    [Fact]
    public async Task The_location_is_the_documents_and_can_be_changed()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync(Depot);
        Assert.Equal([Depot], place.Reads);
        Assert.DoesNotContain("Mağaza (MGZ)", await place.HtmlAsync(), StringComparison.Ordinal);

        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(null));
        Assert.Equal([Depot, null], place.Reads);

        await using var elsewhere = new Place();
        await elsewhere.OpenAsync(Shop); // seen, not worked at
        Assert.Equal([null], elsewhere.Reads);
    }

    [Fact]
    public async Task A_list_that_cannot_be_read_says_so_and_not_that_nothing_is_there()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf))) { Refusal = ApiResult.Failed(["Sunucuya ulaşılamadı."]) };
        await place.OpenAsync();
        var html = await place.HtmlAsync();
        Assert.Contains("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Rafa geri alınacak mal yok.", html, StringComparison.Ordinal);

        place.Refusal = null;
        await place.SignalAsync(Depot);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", await place.HtmlAsync(), StringComparison.Ordinal);

        // A live read that fails leaves the list as it is.
        place.Refusal = ApiResult.Failed(["Sunucuya ulaşılamadı."]);
        await place.SignalAsync(Depot);
        Assert.Contains("MS-000042", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    // The pages that lead there

    /// <summary>K2: a cancelled order with goods is open for the server; its page says cancelled and offers the shelf alone.</summary>
    [Fact]
    public async Task A_cancelled_order_offers_only_the_way_back()
    {
        await using var place = new Place();
        place.Detail = Detail(cancelled: true, Line(5, held: 3, putBack: 3)) with
        {
            Fetches = [new OrderFetch(Transfer, "TR-000007", Shop, "MGZ", TransferStatus.OnTheWay, default, [new OrderFetchLine(Bearing, 2, 2)])],
        };
        await place.OpenOrderAsync();
        var html = await place.HtmlAsync();

        Assert.All(["Bu sipariş iptal edildi.", "Rafa geri alınacak: 6205 ZZ · 3 Adet.", $"/rafa-geri-al?lokasyon={Depot}"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain(">Açık<", Squeezed(html), StringComparison.Ordinal);
        Assert.Contains(">İptaledildi<", Squeezed(html), StringComparison.Ordinal);
        Assert.DoesNotContain("Acil", html, StringComparison.Ordinal);
        Assert.Single(place.Screen.Buttons("Rafa geri al"));
        Assert.All(["Teslim et", "Teslim al ve teslim et", "Ürün ekle", "Miktarları değiştir", "Fiyat düzenle", "Bilgileri düzenle", "Siparişi iptal et", "Depodan getir", "Toplama listesi aç"],
            text => Assert.Empty(place.Screen.Buttons(text)));
    }

    /// <summary>K4: a lowered order goes on; it says what of its goods is too much.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lowered_order_says_what_goes_back_and_goes_on(bool mayPutBack)
    {
        await using var place = new Place([.. Everything.Where(p => mayPutBack || (p != InventoryPermissions.ReservationsCancel && p != TransferPermissions.Create))]);
        place.Detail = Detail(cancelled: false, Line(2, held: 5, putBack: 3));
        await place.OpenOrderAsync();
        var html = await place.HtmlAsync();

        Assert.Contains("Rafa geri alınacak: 6205 ZZ · 3 Adet.", html, StringComparison.Ordinal);
        Assert.Equal(mayPutBack ? 1 : 0, place.Screen.Buttons(ToList).Count);
        Assert.Contains(">Açık<", Squeezed(html), StringComparison.Ordinal);
        Assert.All(["Teslim et", "Ürün ekle", "Miktarları değiştir", "Fiyat düzenle", "Bilgileri düzenle"], text => Assert.Single(place.Screen.Buttons(text)));

        place.Detail = Detail(cancelled: false, Line(5, held: 5, putBack: 0));
        await place.OpenOrderAsync();
        Assert.DoesNotContain("Rafa geri alınacak", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_list_of_orders_says_that_an_order_was_cancelled(bool cancelled)
    {
        await using var place = new Place();
        place.Detail = Detail(cancelled, Line(5, held: 3, putBack: cancelled ? 3 : 0));
        await place.ShowAsync<OrdersPage>();
        var html = await place.HtmlAsync();

        Assert.Equal((cancelled, !cancelled), (html.Contains("Sipariş · iptal edildi", StringComparison.Ordinal), html.Contains("Acil", StringComparison.Ordinal)));
    }

    /// <summary>F-1, F-3: a cancelled order is not delivered from Gidecekler, a lowered one only while something of it is wanted.</summary>
    [Theory]
    [InlineData(true, 3, 3, false)]
    [InlineData(false, 5, 3, true)]
    [InlineData(false, 3, 3, false)]
    [InlineData(false, 3, 0, true)]
    public async Task Gidecekler_marks_what_goes_back(bool cancelled, int outgoing, int putBack, bool delivers)
    {
        await using var place = new Place
        {
            Waiting = new OutgoingOrder(Order, "MS-000042", CustomerOrderType.Order, Depot, "DEPO", Guid.NewGuid(), "Çelik Makina", OrderPriority.Urgent, null, outgoing, 0,
                [new OutgoingLine(Bearing, "RLM-1", "6205 ZZ", "Adet", outgoing, 0) { PutBack = putBack }]) { IsCancelled = cancelled },
        };
        await place.ShowAsync<OutgoingPage>();
        var html = await place.HtmlAsync();

        Assert.Equal((putBack > 0, putBack > 0), (html.Contains(">Rafagerialınacak<", StringComparison.Ordinal) || Squeezed(html).Contains(">Rafagerialınacak<", StringComparison.Ordinal),
            html.Contains($"/rafa-geri-al?lokasyon={Depot}", StringComparison.Ordinal)));
        Assert.Equal((delivers ? 1 : 0, !cancelled), (place.Screen.Buttons("Teslim et").Count, html.Contains("Acil", StringComparison.Ordinal)));
        Assert.Equal(putBack > 0 && putBack < outgoing, html.Contains($"({putBack} rafa geri alınacak)", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task The_page_of_a_transfer_leads_to_the_list_when_its_order_was_cancelled(bool cancelled, bool sends)
    {
        await using var place = new Place();
        place.Shipment = Shipped(cancelled) with { CanSend = sends };
        await place.OpenTransferAsync();

        Assert.Equal(cancelled && sends, (await place.HtmlAsync()).Contains($"/rafa-geri-al?lokasyon={Depot}", StringComparison.Ordinal));
    }

    // "Rafa geri al" of an order and of a transfer

    /// <summary>K6: the order's own window takes goods it still wants too, by batch and condition; an empty shelf is the suggested one.</summary>
    [Fact]
    public async Task The_orders_window_puts_back_by_batch_and_condition()
    {
        var (first, second) = (Row(3, Shelf), Row(2, OtherShelf, suggested: Incoming, reason: "AC02 pasif"));
        await using var place = new Place { Answer = ApiResult.Failed(["Olmadı."]) };
        place.Detail = Detail(cancelled: false, Line(5, held: 5, putBack: 0)) with { Held = [first, second] };
        await place.OpenOrderAsync();
        await place.WindowAsync("Rafa geri al");
        var window = await place.WindowHtmlAsync();
        Assert.All(["Boş bırakılırsa önerilen raf: AB01", "Boş bırakılırsa önerilen raf: Gelenler", "AC02 pasif", "07.03.2026"], text => Assert.Contains(text, window, StringComparison.Ordinal));

        await place.ChooseAsync(OtherShelf);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid>>()[0].ValueChanged.InvokeAsync(Open));
        await place.Screen.TypeAsync("Geri alınacak", "1");
        await place.Screen.ClickAsync("Rafa geri al", first: false);

        var sent = Assert.IsType<ReturnOrderRequest>(Assert.Single(place.Sent).Body);
        Assert.False(sent.OnlyUnwanted);
        Assert.Equal(
            [
                new ReturnLine(Bearing, 1, OtherShelf.Id) { FromBatchId = first.BatchId, FromConditionId = Boxed, ToConditionId = Open },
                new ReturnLine(Bearing, 2, Incoming.Id) { FromBatchId = second.BatchId, FromConditionId = Boxed },
            ], sent.Lines!);
        Assert.Contains("Olmadı.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>An empty box means the suggested shelf; a text that is no shelf, or is still looked up, does not (review M-3).</summary>
    [Fact]
    public async Task The_orders_window_does_not_take_an_unknown_shelf_for_an_empty_box()
    {
        await using var place = new Place { Answer = ApiResult.Failed(["Olmadı."]) };
        place.Detail = Detail(cancelled: true, Line(5, held: 3, putBack: 3)) with { Held = [Row(3, Shelf)] };
        await place.OpenOrderAsync();
        await place.WindowAsync("Rafa geri al");
        await place.Screen.TypeAsync("Raf", "ZZ99");
        await place.Screen.ClickAsync("Rafa geri al", first: false);
        Assert.Contains("Raf bulunamadı.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Sent);

        await place.Screen.TypeAsync("Raf", string.Empty);
        await place.Screen.ClickAsync("Rafa geri al", first: false);
        Assert.Equal(Shelf.Id, Assert.Single(Assert.IsType<ReturnOrderRequest>(Assert.Single(place.Sent).Body).Lines!).ToBinId);
    }

    /// <summary>The transfer's window waits for a shelf, and offers the one the goods came from.</summary>
    [Fact]
    public async Task The_transfers_window_puts_back_by_batch_and_condition()
    {
        var row = Row(3, Shelf);
        await using var place = new Place { Answer = ApiResult.Failed(["Olmadı."]) };
        place.Shipment = Shipped(cancelled: true) with { Held = [row] };
        await place.OpenTransferAsync();
        await place.WindowAsync("Rafa geri al");
        Assert.True(place.Screen.Button("Rafa geri al", first: false).Disabled);
        Assert.Contains("Raf seçin.", await place.WindowHtmlAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync(Take);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid>>()[0].ValueChanged.InvokeAsync(Open));

        // Another device puts one back while the window is open; the refusal shows what is there now.
        place.Shipment = place.Shipment with { Held = [row with { Quantity = 2 }] };
        await place.Screen.ClickAsync("Rafa geri al", first: false);

        Assert.Equal(
            [new TransferReturnLine(Bearing, 3, Shelf.Id) { FromBatchId = row.BatchId, FromConditionId = Boxed, ToConditionId = Open }],
            Assert.IsType<ReturnTransferRequest>(Assert.Single(place.Sent).Body).Lines!);
        Assert.Contains("<b>2 Adet</b>", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.Equal([2m], place.Typed());
    }

    private static string Squeezed(string html) => string.Concat(html.Where(c => !char.IsWhiteSpace(c)));

    private static OrderLine Line(decimal wanted, decimal held, decimal putBack) =>
        new(Bearing, "RLM-1", "6205 ZZ", Guid.NewGuid(), "Adet", 0, 0, 0, held, null, null) { Quantity = wanted, InOutgoing = held, PutBack = putBack, UnitPrice = 12, Currency = "TRY" };

    private static OrderDetail Detail(bool cancelled, params OrderLine[] lines) => new(
        new OrderListItem(Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Depot, "DEPO", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, true, 1, null)
        {
            Version = [7], Priority = OrderPriority.Urgent, CancelledAt = cancelled ? DateTimeOffset.UnixEpoch : null,
        }, lines);

    private static TransferDetail Shipped(bool cancelled) => new(
        new TransferItem(Transfer, "TR-000007", Depot, "DEPO", Shop, "MGZ", TransferStatus.Preparing, null, default, "Ayşe", null, null, 1)
        {
            Order = new TransferOrder(Order, "MS-000042", OrderPriority.Normal, cancelled) { AnyPicked = true },
        },
        [new TransferLineInfo(Bearing, "RLM-1", "6205 ZZ", Guid.NewGuid(), "Adet", 3, 3, 0, 0, 0)], null, null, null)
    {
        CanSend = true, Held = [Row(3, Shelf)], Goods = [new TransferGoods(Bearing, "RLM-1", "6205 ZZ", "Adet", false, Boxed, "Kutulu", 3, 0, 0, 0)],
    };

    /// <summary>A browser and the server behind it.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent root;
        private HtmlRootComponent windows;

        public Place(params PutBackDocument[] documents)
            : this(Everything) => Documents = documents;

        public Place(string[] permissions)
        {
            Screen = ComponentRenderer.CreateFor(permissions, services =>
            {
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IPutBackClient>((name, args) =>
                {
                    Assert.Equal(nameof(IPutBackClient.ListAsync), name);
                    Reads.Add((Guid?)args[0]);
                    return Task.FromResult<object>(Refusal is { } unread ? ApiResult<PutBackList>.Failed(unread) : ApiResult<PutBackList>.Success(new PutBackList(Documents)));
                }));
                services.AddSingleton(Fake.Of<IOrdersClient>(async (name, args) => name switch
                {
                    nameof(IOrdersClient.GetAsync) => ApiResult<OrderDetail>.Success(Detail),
                    nameof(IOrdersClient.ListAsync) => ApiResult<OrderList>.Success(new OrderList(1, [Detail.Header])),
                    nameof(IOrdersClient.GetSummaryAsync) => ApiResult<OrderSummary>.Success(new OrderSummary(1, 0)),
                    nameof(IOrdersClient.ListOutgoingAsync) => ApiResult<OutgoingOrderPage>.Success(new OutgoingOrderPage(1, [Waiting!])),
                    nameof(IOrdersClient.ReturnAsync) => await WriteAsync(args, () => new OrderOperationResult(Detail, Written) { Replayed = Posted }),
                    _ => throw new NotSupportedException(name),
                }));
                services.AddSingleton(Fake.Of<ITransfersClient>(async (name, args) => name switch
                {
                    nameof(ITransfersClient.GetAsync) => ApiResult<TransferDetail>.Success(Shipment),
                    nameof(ITransfersClient.ListOutgoingAsync) => ApiResult<OutgoingTransferPage>.Success(new OutgoingTransferPage(0, [])),
                    nameof(ITransfersClient.ReturnAsync) => await WriteAsync(args, () => new TransferOperationResult(Shipment, Written)),
                    _ => throw new NotSupportedException(name),
                }));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, args) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success(
                        [new(Depot, "DEPO", "Depo", true, 1, 1), new(Shop, "MGZ", "Mağaza", false, 1, 1)]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success(
                        [new(Boxed, "Kutulu", 1, true, false, true), new(Open, "Açık", 2, false, false, true)]),
                    nameof(IInventoryClient.ResolveBinAsync) => Resolve((string)args[0]!),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IDistributionListsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            });
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>The list as the server has it.</summary>
        public IReadOnlyList<PutBackDocument> Documents { get; set; } = [];

        /// <summary>The list once something was written; as it was when null.</summary>
        public IReadOnlyList<PutBackDocument>? After { get; set; }

        /// <summary>What a read of the list is answered with instead of it.</summary>
        public ApiResult? Refusal { get; set; }

        public OrderDetail Detail { get; set; } = PutBackScreenTests.Detail(cancelled: true, Line(5, 3, 3));

        public TransferDetail Shipment { get; set; } = Shipped(cancelled: true);

        public OutgoingOrder? Waiting { get; init; }

        /// <summary>What a write is answered with instead of being written.</summary>
        public ApiResult? Answer { get; set; }

        /// <summary>The server knew the key.</summary>
        public bool Posted { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        /// <summary>The location of every read of the list.</summary>
        public List<Guid?> Reads { get; } = [];

        public List<(Guid Document, object Body)> Sent { get; } = [];

        public List<string> Resolved { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private StockOperationResult Written => new(Guid.NewGuid(), Posted, []);

        public async Task ShowAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            root = await Screen.ShowAsync<T>(parameters ?? []);
        }

        public Task OpenAsync(Guid? location = null)
        {
            if (location is { } at)
            {
                navigation.NavigateTo($"/rafa-geri-al?lokasyon={at}");
            }

            return ShowAsync<PutBackPage>();
        }

        public Task OpenOrderAsync() => ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = Order });

        public Task OpenTransferAsync() => ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Transfer });

        /// <summary>Presses a button that opens a window; the button is done only when the window closes, so it is not waited for.</summary>
        public async Task WindowAsync(string button)
        {
            _ = Screen.ClickAsync(button);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 1);
        }

        /// <summary>A shelf read by the box of a row.</summary>
        public Task ChooseAsync(BinInfo bin, int nth = 0) => Screen.RunAsync(() => Screen.Parts<BinPicker>()[nth].ValueChanged.InvokeAsync(bin));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task<string> WindowHtmlAsync() => Screen.HtmlAsync(windows);

        /// <summary>What stands in the quantity boxes.</summary>
        public IReadOnlyList<decimal?> Typed() => [.. Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Value))];

        /// <summary>Something changed at a location; waits until the page has read the list again.</summary>
        public async Task SignalAsync(Guid branch, LiveTopic topic = LiveTopic.Reservations)
        {
            var reads = Reads.Count;
            Live.Send(new LiveSignal(topic, [Bearing], [], [branch], Guid.NewGuid()));
            await UntilAsync(() => Reads.Count > reads);
        }

        private async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; i < 100; i++)
            {
                var now = false;
                await Screen.RunAsync(() =>
                {
                    now = seen();
                    return Task.CompletedTask;
                });
                if (now)
                {
                    return;
                }

                await Task.Delay(50);
            }

            Assert.Fail("The screen did not follow.");
        }

        private ApiResult<BinInfo> Resolve(string label)
        {
            Resolved.Add(label);
            return new[] { Shelf, OtherShelf, Incoming }.FirstOrDefault(b => label.EndsWith(':' + b.Code, StringComparison.Ordinal)) is { } found
                ? ApiResult<BinInfo>.Success(found) : ApiResult<BinInfo>.Failed(["Raf bulunamadı."]);
        }

        private async Task<object> WriteAsync<T>(object?[] args, Func<T> written)
        {
            Sent.Add(((Guid)args[0]!, args[1]!));
            await Gate;
            if (Answer is { } refused)
            {
                return ApiResult<T>.Failed(refused);
            }

            Documents = After ?? Documents;
            return ApiResult<T>.Success(written());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
