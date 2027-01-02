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
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.PutBacks;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Preferences;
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
    private const string ToList = "Rafa Geri Al sayfasına git";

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

        Assert.All(["MS-000042", "Azaltıldı", "Çelik Makina", "TR-000007", "Sipariş iptal edildi", "Sipariş MS-000099", "DEPO", "6205 ZZ", "RLM-1", "3 Adet", "07.03.2026", "Kutulu",
            "AC02 sayımda", "Önerilen: Gelenler · kullan", $"/siparisler/{Order}", $"/transferler/{Transfer}"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Matches("<div[^>]*mud-typography-h4[^>]*>\\s*AB01\\s*</div>", html); // the shelf they came from, large, and no heading
        Assert.Matches("<h4[^>]*>\\s*Rafa Geri Al\\s*</h4>", html);
        Assert.Equal(2, html.Split("<h5").Length - 1); // each document, a level below the page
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

    /// <summary>Every card has the same boxes and buttons: read aloud, each says whose it is; the unit stands beside its box.</summary>
    [Fact]
    public async Task What_is_read_aloud_names_the_product_and_the_document()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)), OfTransfer(Row(4, Shelf, Belt)));
        await place.OpenAsync();
        var html = await place.HtmlAsync();

        Assert.All(["6205 ZZ, MS-000042", "SPB 2000, TR-000007"], name =>
        {
            Assert.Matches($"<div[^>]*role=\"group\"[^>]*aria-label=\"{name}\"", html);
            Assert.Contains($"aria-label=\"{Put}: {name}\"", html, StringComparison.Ordinal);
            Assert.Contains($"aria-label=\"{Take}: {name}\"", html, StringComparison.Ordinal);
        });
        Assert.Contains("aria-label=\"Hangi rafa: rafı ara\"", html, StringComparison.Ordinal);
        Assert.Equal(2, Squeezed(html).Split("op-quantity-base\">Adet<").Length - 1);
    }

    /// <summary>One of the two rights shows the goods it is for; without either, or without the shelves, the page says so and asks nothing.</summary>
    [Theory]
    [InlineData(InventoryPermissions.ReservationsCancel, true)]
    [InlineData(TransferPermissions.Create, true)]
    [InlineData(InventoryPermissions.ReservationsDeliver, false)]
    [InlineData(null, false)]
    public async Task The_page_opens_for_who_may_put_something_back(string? right, bool opens)
    {
        string[] sees = [InventoryPermissions.ReservationsView, InventoryPermissions.StockView, InventoryPermissions.BinsView];
        await using var place = new Place(right is null ? [.. sees[..2], .. Rights] : [.. sees, right]) { Documents = [OfOrder(true, Row(3, Shelf))] };
        await place.OpenAsync();
        var html = await place.HtmlAsync();

        Assert.Equal((opens, !opens), (html.Contains("MS-000042", StringComparison.Ordinal), html.Contains("Bu sayfayı görme yetkiniz yok.", StringComparison.Ordinal)));
        Assert.Equal(opens ? 1 : 0, place.Reads.Count);
    }

    private static readonly string[] Rights = [InventoryPermissions.ReservationsCancel, TransferPermissions.Create];

    /// <summary>The goods' own shelf is counted: the place offered instead is Gelenler, by its name, and it is what is sent.</summary>
    [Fact]
    public async Task Goods_whose_shelf_is_shut_go_to_Gelenler_with_a_decimal_comma()
    {
        var row = Row(2.5m, Shelf, suggested: Incoming, reason: "AB01 sayımda") with { BaseUnitName = "Metre", BaseUnitAllowsFraction = true };
        await using var place = new Place(OfOrder(true, row));
        await place.OpenAsync();
        await place.Screen.ClickAsync("Önerilen: Gelenler · kullan");
        Assert.Equal(["B:DEPO:GELENLER"], place.Resolved);
        await place.Screen.TypeAsync("Miktar", "2,6");
        Assert.Contains("En çok 2,5 Metre geri alınabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.Screen.TypeAsync("Miktar", "1,5");
        await place.Screen.ClickAsync(Put);

        Assert.Equal([new ReturnLine(Bearing, 1.5m, Incoming.Id) { FromBatchId = row.BatchId, FromConditionId = Boxed }], Assert.IsType<ReturnOrderRequest>(Assert.Single(place.Sent).Body).Lines!);
        Assert.Equal(["6205 ZZ → Gelenler: 1,5 Metre rafa geri alındı."], place.Said);
    }

    /// <summary>More than lies there is said under the box and never sent; as much as lies there is.</summary>
    [Fact]
    public async Task More_than_lies_there_is_said_under_the_box_and_not_sent()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.TypeAsync("Miktar", "4");
        Assert.Contains("En çok 3 Adet geri alınabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Button(Put).Disabled);
        await place.Screen.RunAsync(() => place.Screen.Button(Put).OnClick.InvokeAsync(null));
        Assert.Empty(place.Sent);

        await place.Screen.TypeAsync("Miktar", "3");
        Assert.DoesNotContain("En çok", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(place.Screen.Button(Put).Disabled);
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
        await using var place = new Place(OfOrder(false, row)) { Answer = ApiResult.Failed(["Sipariş değişti; liste yenilendi, miktara yeniden bakın."]) };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.TypeAsync("Miktar", "2");
        place.Documents = [OfOrder(false, row with { Quantity = 1 })];
        await place.Screen.ClickAsync(Put);

        var html = await place.HtmlAsync();
        Assert.All(["Sipariş değişti; liste yenilendi, miktara yeniden bakın.", "<b>1 Adet</b>", "En çok 1 Adet geri alınabilir."], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal((2m, Shelf), (place.Typed()[0], place.Screen.Parts<BinPicker>().Single().Value));
        Assert.True(place.Screen.Button(Put).Disabled);

        await place.Screen.TypeAsync("Miktar", "1");
        place.Documents = [];
        await place.Screen.ClickAsync(Put);
        Assert.Contains("MS-000042 · Rafa geri al kaydedilmedi: Sipariş değişti; liste yenilendi, miktara yeniden bakın.", Assert.Single(place.Said), StringComparison.Ordinal);
        Assert.Contains("Rafa geri alınacak mal yok.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.NotEqual(((ReturnOrderRequest)place.Sent[0].Body).IdempotencyKey, ((ReturnOrderRequest)place.Sent[1].Body).IdempotencyKey);
    }

    /// <summary>The refusal says that the list was read again: when it could not be, that is said too.</summary>
    [Fact]
    public async Task A_refusal_after_which_the_list_cannot_be_read_says_both()
    {
        await using var place = new Place(OfOrder(false, Row(3, Shelf))) { Answer = ApiResult.Failed(["Sipariş değişti; liste yenilendi, miktara yeniden bakın."]) };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        place.Refusal = ApiResult.Failed(["Sunucuya ulaşılamadı."]);
        await place.Screen.ClickAsync(Put);

        var html = await place.HtmlAsync();
        Assert.All(["Sipariş değişti; liste yenilendi, miktara yeniden bakın.", "Sunucuya ulaşılamadı.", "MS-000042"], text => Assert.Contains(text, html, StringComparison.Ordinal));
    }

    /// <summary>A refusal about a box is written under it, and goes when that box says something else; the others keep theirs.</summary>
    [Fact]
    public async Task A_refusal_is_said_under_its_box_until_the_box_changes()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)))
        {
            Answer = Refused("toBinId", "quantity", "toConditionId"),
        };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.ClickAsync(Put);
        Assert.Equal((true, true, true), await SaidAsync());

        await place.ChooseAsync(OtherShelf);
        Assert.Equal((false, true, true), await SaidAsync());
        await place.Screen.TypeAsync("Miktar", "2");
        Assert.Equal((false, false, true), await SaidAsync());
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid>>().Single().ValueChanged.InvokeAsync(Open));
        Assert.Equal((false, false, false), await SaidAsync());

        // Refused again, all three are said again.
        await place.Screen.ClickAsync(Put);
        Assert.Equal((true, true, true), await SaidAsync());

        async Task<(bool, bool, bool)> SaidAsync()
        {
            var html = await place.HtmlAsync();
            return (html.Contains("toBinId olmaz.", StringComparison.Ordinal), html.Contains("quantity olmaz.", StringComparison.Ordinal), html.Contains("toConditionId olmaz.", StringComparison.Ordinal));
        }
    }

    private static ApiResult Refused(params string[] fields) => new()
    {
        Errors = [.. fields.Select(f => f + " olmaz.")], Fields = fields.ToDictionary(f => $"lines[0].{f}", f => (IReadOnlyList<string>)[f + " olmaz."]),
    };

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

    /// <summary>A card without a condition box says the refusal of the condition itself.</summary>
    [Theory]
    [InlineData(false, 1)]
    [InlineData(true, 0)]
    public async Task A_refused_condition_is_said_by_the_card_when_it_has_no_box(bool tracks, int said)
    {
        const string wrong = "Muhafaza durumunu seçin.";
        await using var place = new Place(OfOrder(true, Row(3, Shelf, tracks: tracks)))
        {
            Answer = new ApiResult { Errors = [wrong], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].toConditionId"] = [wrong] } },
        };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.ClickAsync(Put);

        Assert.Equal(said, (await place.HtmlAsync()).Split($"Satır 1: {wrong}").Length - 1);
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

    /// <summary>A place that is counted is not offered with a tap; the user is told what else to do (T2-10, review S-M-4).</summary>
    [Fact]
    public async Task A_suggested_place_that_is_counted_is_not_offered()
    {
        var blocked = Row(3, null, suggested: Incoming, reason: "Gelenler sayımda") with { SuggestedBlocked = true };
        await using var place = new Place(OfOrder(true, blocked)) { Detail = Detail(cancelled: true, Line(3, held: 3, putBack: 3)) with { Held = [blocked] } };
        await place.OpenAsync();
        var html = await place.HtmlAsync();
        Assert.Contains("Gelenler sayımda; mal oraya konamaz. Başka bir raf seçin ya da sayımın bitmesini bekleyin.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("kullan", html, StringComparison.Ordinal);

        place.Documents = [OfOrder(true, blocked with { SuggestedBlocked = false, Reason = "AC02 pasif" })];
        await place.SignalAsync(Depot, LiveTopic.Counts);
        html = await place.HtmlAsync();
        Assert.Contains("AC02 pasif; mal oraya konamaz.<", html, StringComparison.Ordinal);
        Assert.Contains("Önerilen: Gelenler · kullan", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_orders_window_does_not_promise_a_place_that_is_counted()
    {
        await using var place = new Place();
        place.Detail = Detail(cancelled: true, Line(3, held: 3, putBack: 3)) with { Held = [Row(3, null, suggested: Incoming, reason: "Gelenler sayımda") with { SuggestedBlocked = true }] };
        await place.OpenOrderAsync();
        await place.WindowAsync("Rafa geri al");
        var window = await place.WindowHtmlAsync();

        Assert.Contains("Raf seçin.", window, StringComparison.Ordinal);
        Assert.DoesNotContain("Boş bırakılırsa", window, StringComparison.Ordinal);
    }

    /// <summary>Unread conditions: the page and both windows say so, once, and the goods keep the condition they have.</summary>
    [Theory]
    [InlineData("page")]
    [InlineData("order")]
    [InlineData("transfer")]
    public async Task Conditions_that_could_not_be_read_are_said_and_the_goods_keep_theirs(string where)
    {
        const string unread = "Muhafaza durumları okunamadı: Bağlantı yok.";
        PutBackRow[] rows = [Row(3, Shelf), Row(2, OtherShelf)];
        await using var place = new Place(OfTransfer(rows)) { ConditionsFail = true, Answer = ApiResult.Failed(["Olmadı."]) };
        place.Detail = Detail(cancelled: true, Line(5, held: 5, putBack: 5)) with { Held = rows };
        place.Shipment = Shipped(cancelled: true) with { Held = rows };
        await (where switch { "page" => place.OpenAsync(), "order" => place.OpenOrderAsync(), _ => place.OpenTransferAsync() });
        if (where != "page")
        {
            await place.WindowAsync("Rafa geri al");
        }

        var html = where == "page" ? await place.HtmlAsync() : await place.WindowHtmlAsync();
        Assert.Equal(2, html.Split(unread).Length);

        await place.ChooseAsync(Shelf, 0);
        if (where != "page")
        {
            await place.ChooseAsync(OtherShelf, 1);
        }

        await place.Screen.ClickAsync(where == "page" ? Put : "Rafa geri al", first: where == "page");
        Assert.All(Assert.Single(place.Sent).Body switch
        {
            ReturnOrderRequest order => order.Lines!.Select(l => (l.FromConditionId, l.ToConditionId)),
            var other => Assert.IsType<ReturnTransferRequest>(other).Lines!.Select(l => (l.FromConditionId, l.ToConditionId)),
        }, line => Assert.Equal((Boxed, null), line));
    }

    [Fact]
    public async Task Goods_whose_cards_track_no_condition_do_not_speak_of_conditions()
    {
        await using var place = new Place(OfTransfer(Row(3, Shelf, tracks: false))) { ConditionsFail = true };
        await place.OpenAsync();

        Assert.DoesNotContain("Muhafaza durumları", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(LiveTopic.Reservations)]
    [InlineData(LiveTopic.Transfers)]
    [InlineData(LiveTopic.Stock)]
    [InlineData(LiveTopic.Picking)]
    [InlineData(LiveTopic.Counts)]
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

        Assert.Empty(place.Sent);
    }

    /// <summary>One press is one card: what another card could not read, a number or a shelf, is that card's own matter (review M-1).</summary>
    [Fact]
    public async Task What_another_card_cannot_read_stops_neither_a_send_nor_a_resend()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Answer = Unanswered };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.KeyAsync("Miktar", "x", nth: 1);
        await place.Screen.TypeAsync("Hangi rafa", "ZZ99", nth: 1);
        Assert.Equal([false, true], place.Screen.Buttons(Put).Select(b => b.Disabled));
        await place.Screen.ClickAsync(Put);
        await place.Screen.ClickAsync(Resend);

        Assert.Equal(2, place.Sent.Count);
        Assert.True(place.Screen.Service<UnreadNumbers>().Any(null)); // it still counts for the whole page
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

    /// <summary>Goods of one batch from two shelves, or in two conditions, are two rows: what is typed in one stays in it.</summary>
    [Fact]
    public async Task What_is_typed_stays_in_its_own_row()
    {
        var row = Row(3, Shelf);
        PutBackRow[] rows = [row, row with { PreviousBinId = OtherShelf.Id, PreviousBinCode = "AC02" }, row with { ConditionId = Open, ConditionName = "Açık" }];
        await using var place = new Place(OfOrder(true, rows));
        await place.OpenAsync();
        await place.Screen.TypeAsync("Miktar", "1", nth: 1);
        await place.Screen.TypeAsync("Miktar", "2", nth: 2);

        place.Documents = [OfOrder(true, row with { Quantity = 5 }, rows[1], rows[2])];
        await place.SignalAsync(Depot);
        Assert.Equal([5m, 1m, 2m], place.Typed());
    }

    /// <summary>The conditions in use, the first first; goods in one that is not in use any more keep it.</summary>
    [Fact]
    public async Task The_conditions_offered_are_those_in_use_and_the_goods_own()
    {
        var old = Guid.NewGuid();
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, Shelf) with { ConditionId = old, ConditionName = "Eski" }))
        {
            Conditions = [new(Open, "Açık", 2, false, false, true), new(old, "Eski", 3, false, false, false), new(Boxed, "Kutulu", 1, true, false, true)],
        };
        await place.OpenAsync();
        Assert.Equal([Boxed, Open, old, Boxed, Open], place.Screen.Parts<MudSelectItem<Guid>>().Select(i => i.GetState(x => x.Value)));
    }

    [Fact]
    public async Task A_unit_that_is_whole_says_so_of_a_fraction()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync();
        await place.Screen.TypeAsync("Miktar", "1,5");
        Assert.Contains("Bu birimde kesirli miktar girilemez.", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>While one card is sent nothing on the page can be changed or pressed.</summary>
    [Fact]
    public async Task Every_card_waits_while_one_is_sent()
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Gate = gate.Task };
        await place.OpenAsync();
        await place.ChooseAsync(OtherShelf, nth: 1);
        await place.Screen.ClickAsync(Take);
        var sending = place.Screen.ClickAsync(Put);
        Assert.All(place.Screen.Parts<QuantityField>(), q => Assert.True(q.Disabled));
        Assert.All(place.Screen.Buttons(Put), b => Assert.True(b.Disabled));
        gate.SetResult();
        await sending;
        Assert.All(place.Screen.Parts<QuantityField>(), q => Assert.False(q.Disabled));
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

        Assert.Null(place.Remembered.Single());
        Assert.Equal(string.Empty, place.Screen.Parts<ExcelExportButton>().Single().Query!() ?? string.Empty);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depot));
        Assert.Contains($"branchId={Depot}", place.Screen.Parts<ExcelExportButton>().Single().Query!(), StringComparison.Ordinal);

        await using var elsewhere = new Place();
        await elsewhere.OpenAsync(Shop); // seen, not worked at
        Assert.Equal([null], elsewhere.Reads);
    }

    /// <summary>The browser never says whether it kept the choice: the goods of the chosen location are read and can be put back all the same.</summary>
    [Fact]
    public async Task A_chosen_location_is_read_before_the_browser_kept_the_choice()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync();
        place.Store.Writing = new TaskCompletionSource().Task;
        _ = place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depot));

        Assert.Equal([null, Depot], place.Reads);
        Assert.Single(place.Screen.Buttons(Put));
        Assert.Empty(place.Screen.Parts<MudProgressLinear>());
    }

    /// <summary>A card whose answer was lost stays when the user looks at another location: only "Yeniden gönder" can settle it.</summary>
    [Fact]
    public async Task A_lost_card_stays_at_another_location()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Answer = Unanswered };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.ClickAsync(Put);
        place.Documents = [];
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depot));

        Assert.Single(place.Screen.Buttons(Resend));
        Assert.Empty(place.Screen.Buttons(Put));
    }

    /// <summary>What could not be read stood in a box of the location the user has left: it stops nothing any more.</summary>
    [Fact]
    public async Task A_number_that_could_not_be_read_is_forgotten_with_its_location()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync();
        await place.Screen.KeyAsync("Miktar", "3x");
        Assert.True(place.Screen.Service<UnreadNumbers>().Any(null));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(null));

        Assert.False(place.Screen.Service<UnreadNumbers>().Any(null));
        Assert.Equal([3m], place.Typed());
    }

    /// <summary>A lost answer holds its own card only: each card is a movement of its own with its own key, and the server checks each.</summary>
    [Fact]
    public async Task The_other_cards_go_on_while_one_answer_is_lost()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf), Row(2, OtherShelf, Belt))) { Answer = Unanswered };
        await place.OpenAsync();
        await place.Screen.ClickAsync(Take);
        await place.Screen.ClickAsync(Put);
        Assert.Equal([true, false], place.Screen.Parts<QuantityField>().Select(q => q.Disabled));

        place.Answer = null;
        await place.ChooseAsync(OtherShelf, nth: 1);
        await place.Screen.ClickAsync(Put);
        Assert.Equal([Bearing, Belt], place.Sent.Select(s => ((ReturnOrderRequest)s.Body).Lines!.Single().ProductId));
        Assert.Single(place.Screen.Buttons(Resend));
    }

    /// <summary>The slower answer is of the location the user has left.</summary>
    [Fact]
    public async Task A_read_a_newer_one_overtook_is_dropped()
    {
        await using var place = new Place(OfOrder(true, Row(3, Shelf)));
        await place.OpenAsync();
        var slow = new TaskCompletionSource();
        place.ReadGate = slow.Task;
        await place.SignalAsync(Depot);
        (place.ReadGate, place.Documents) = (Task.CompletedTask, [OfTransfer(Row(1, Shelf))]);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Depot));
        slow.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        var html = await place.HtmlAsync();
        Assert.Contains("TR-000007", html, StringComparison.Ordinal);
        Assert.DoesNotContain("MS-000042", html, StringComparison.Ordinal);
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

        Assert.All(["Bu sipariş iptal edildi.", "Rafa geri alınacak mal: 6205 ZZ · 3 Adet.", $"/rafa-geri-al?lokasyon={Depot}", "toplanmış mal; sipariş iptal edildiği için rafa geri alınacak."], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("teslim bekleyen mal", html, StringComparison.Ordinal);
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
        // Who may send a transfer opens the page, but this order's goods are not on it for them (review I-4).
        await using var place = new Place([.. Everything.Where(p => mayPutBack || p != InventoryPermissions.ReservationsCancel)]);
        place.Detail = Detail(cancelled: false, Line(2, held: 5, putBack: 3));
        await place.OpenOrderAsync();
        var html = await place.HtmlAsync();

        Assert.Contains("Rafa geri alınacak mal: 6205 ZZ · 3 Adet.", html, StringComparison.Ordinal);
        Assert.Contains("toplanmış, teslim bekleyen mal", html, StringComparison.Ordinal);
        Assert.Contains("Acil", html, StringComparison.Ordinal);
        Assert.Equal(mayPutBack ? 1 : 0, place.Screen.Buttons(ToList).Count);
        Assert.Contains(">Açık<", Squeezed(html), StringComparison.Ordinal);
        Assert.All(["Teslim et", "Ürün ekle", "Miktarları değiştir", "Fiyat düzenle", "Bilgileri düzenle"], text => Assert.Single(place.Screen.Buttons(text)));

        place.Detail = Detail(cancelled: false, Line(5, held: 5, putBack: 0));
        await place.OpenOrderAsync();
        Assert.DoesNotContain("Rafa geri alınacak", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>All that is wanted was delivered and the rest goes back: open, but nobody waits for it.</summary>
    [Fact]
    public async Task An_order_open_for_its_goods_alone_is_not_urgent()
    {
        await using var place = new Place();
        var detail = Detail(cancelled: false, Line(2, held: 3, putBack: 3));
        place.Detail = detail with { Header = detail.Header with { OnlyPutBack = true } };
        await place.OpenOrderAsync();
        Assert.DoesNotContain("Acil", await place.HtmlAsync(), StringComparison.Ordinal);
        await place.ShowAsync<OrdersPage>();
        var html = await place.HtmlAsync();
        Assert.Contains("MS-000042", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Acil", html, StringComparison.Ordinal);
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
        Assert.Equal(putBack > 0, html.Contains($"aria-label=\"{ToList}: MS-000042\"", StringComparison.Ordinal));
        Assert.Equal((delivers ? 1 : 0, delivers), (place.Screen.Buttons("Teslim et").Count, html.Contains("Acil", StringComparison.Ordinal)));
        Assert.Equal(putBack > 0 && putBack < outgoing, html.Contains($"({putBack} rafa geri alınacak)", StringComparison.Ordinal));
    }

    /// <summary>The link is for who may put back that document: an order's goods, or a transfer's (review I-4, M-6).</summary>
    [Theory]
    [InlineData(InventoryPermissions.ReservationsCancel, true, false)]
    [InlineData(TransferPermissions.Create, false, true)]
    public async Task Gidecekler_leads_to_the_list_for_the_documents_the_user_may_put_back(string right, bool order, bool transfer)
    {
        await using var place = new Place([.. Everything.Where(p => p == right || !Rights.Contains(p))])
        {
            Waiting = new OutgoingOrder(Order, "MS-000042", CustomerOrderType.Order, Depot, "DEPO", Guid.NewGuid(), "Çelik Makina", OrderPriority.Normal, null, 3, 0,
                [new OutgoingLine(Bearing, "RLM-1", "6205 ZZ", "Adet", 3, 0) { PutBack = 3 }]) { IsCancelled = true },
            Vehicles = [Vehicle("TR-000007", cancelled: true), Vehicle("TR-000008", cancelled: false)],
        };
        await place.ShowAsync<OutgoingPage>();
        var html = await place.HtmlAsync();

        Assert.Equal((order, transfer, false), (Leads("MS-000042"), Leads("TR-000007"), Leads("TR-000008")));
        bool Leads(string code) => html.Contains($"aria-label=\"{ToList}: {code}\"", StringComparison.Ordinal);
    }

    /// <summary>At a location the user only sees, nobody but its own people put anything back.</summary>
    [Fact]
    public async Task Gidecekler_leads_nowhere_from_a_location_the_user_does_not_work_at()
    {
        await using var place = new Place
        {
            Waiting = new OutgoingOrder(Order, "MS-000042", CustomerOrderType.Order, Shop, "MGZ", Guid.NewGuid(), "Çelik Makina", OrderPriority.Normal, null, 3, 0,
                [new OutgoingLine(Bearing, "RLM-1", "6205 ZZ", "Adet", 3, 0) { PutBack = 3 }]) { IsCancelled = true },
            Vehicles = [Vehicle("TR-000007", cancelled: true) with { SourceBranchId = Shop }],
        };
        await place.ShowAsync<OutgoingPage>();
        var html = await place.HtmlAsync();

        Assert.All(["MS-000042", "TR-000007"], code => Assert.Contains(code, html, StringComparison.Ordinal));
        Assert.DoesNotContain(ToList, html, StringComparison.Ordinal);
    }

    private static OutgoingTransfer Vehicle(string code, bool cancelled) => new(Guid.NewGuid(), code, Depot, "DEPO", Shop, "MGZ", 3,
        [new OutgoingTransferLine(Bearing, "RLM-1", "6205 ZZ", "Adet", Boxed, "Kutulu", 3)]) { Order = new TransferOrder(Order, "MS-000099", OrderPriority.Normal, cancelled) { AnyPicked = true } };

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

    /// <summary>Review I-2: of a lowered order only the part nobody wants is filled in, over its rows in turn; the worker may raise it.</summary>
    [Fact]
    public async Task The_orders_window_fills_in_what_nobody_wants()
    {
        var (first, second, belt) = (Row(1, Shelf), Row(4, OtherShelf), Row(6, Shelf, Belt));
        await using var place = new Place { Answer = ApiResult.Failed(["Olmadı."]) };
        place.Detail = Detail(cancelled: false, Line(2, held: 5, putBack: 3), Line(6, held: 6, putBack: 0) with { ProductId = Belt, Designation = "SPB 2000" }) with { Held = [first, second, belt] };
        await place.OpenOrderAsync();
        await place.WindowAsync("Rafa geri al");
        var window = await place.WindowHtmlAsync();
        Assert.All(["6205 ZZ</b>: 3 fazla, 2 sipariş için", "SPB 2000</b>: 0 fazla, 6 sipariş için", "Sipariş için olan mal rafta bu siparişe tahsisli kalır; fazlası kalmaz."],
            text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.Equal([1m, 2m, null], place.Typed());

        await place.Screen.TypeAsync("Geri alınacak", "5", nth: 1);
        Assert.Contains("En çok 4 Adet geri alınabilir.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Button("Rafa geri al", first: false).Disabled);
        await place.Screen.TypeAsync("Geri alınacak", "4", nth: 1);
        await place.Screen.ClickAsync("Rafa geri al", first: false);
        Assert.Equal([1m, 4m], Assert.IsType<ReturnOrderRequest>(Assert.Single(place.Sent).Body).Lines!.Select(l => l.Quantity));
    }

    /// <summary>All of a cancelled order's goods go back, and none of an order that wants all it has is too much: both are filled in whole.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_orders_window_fills_in_all_when_nothing_is_split(bool cancelled)
    {
        await using var place = new Place();
        place.Detail = Detail(cancelled, Line(5, held: 5, putBack: cancelled ? 5 : 0)) with { Held = [Row(3, Shelf), Row(2, OtherShelf)] };
        await place.OpenOrderAsync();
        await place.WindowAsync("Rafa geri al");
        var window = await place.WindowHtmlAsync();

        Assert.Equal([3m, 2m], place.Typed());
        Assert.DoesNotContain("sipariş için", window, StringComparison.Ordinal);
        Assert.Equal(!cancelled, window.Contains("Mal rafta bu siparişe tahsisli kalır.", StringComparison.Ordinal));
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
        await place.Screen.TypeAsync("Geri alınacak", "4");
        Assert.Contains("En çok 3 Adet geri alınabilir.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Button("Rafa geri al", first: false).Disabled);
        await place.Screen.TypeAsync("Geri alınacak", "3");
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
                services.AddSingleton<IPreferenceStore>(Store);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IJobsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPutBackClient>(async (name, args) =>
                {
                    Assert.Equal(nameof(IPutBackClient.ListAsync), name);
                    Reads.Add((Guid?)args[0]);
                    var answer = Refusal is { } unread ? ApiResult<PutBackList>.Failed(unread) : ApiResult<PutBackList>.Success(new PutBackList(Documents));
                    await ReadGate;
                    return answer;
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
                    nameof(ITransfersClient.ListOutgoingAsync) => ApiResult<OutgoingTransferPage>.Success(new OutgoingTransferPage(Vehicles.Count, Vehicles)),
                    nameof(ITransfersClient.ReturnAsync) => await WriteAsync(args, () => new TransferOperationResult(Shipment, Written)),
                    _ => throw new NotSupportedException(name),
                }));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, args) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success(
                        [new(Depot, "DEPO", "Depo", true, 1, 1), new(Shop, "MGZ", "Mağaza", false, 1, 1)]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ConditionsFail
                        ? ApiResult<IReadOnlyList<StorageConditionInfo>>.Failed(["Bağlantı yok."]) : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success(Conditions),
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

        /// <summary>What the reads of the list asked from now on wait for.</summary>
        public Task ReadGate { get; set; } = Task.CompletedTask;

        public IReadOnlyList<StorageConditionInfo> Conditions { get; init; } = [new(Boxed, "Kutulu", 1, true, false, true), new(Open, "Açık", 2, false, false, true)];

        public bool ConditionsFail { get; init; }

        /// <summary>The locations the user chose.</summary>
        public List<Guid?> Remembered { get; } = [];

        /// <summary>What the browser keeps of them.</summary>
        public SlowStore Store { get; } = new();

        public OutgoingOrder? Waiting { get; init; }

        public IReadOnlyList<OutgoingTransfer> Vehicles { get; init; } = [];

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
            Screen.Service<LocationPreference>().Changed += Remembered.Add;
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
