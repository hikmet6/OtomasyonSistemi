using System.Text.Json;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The distribution list on screen and on paper (T2-09, step 7), drawn whole; its clients answer from here. What the server does is in
/// <see cref="DistributionListTests"/> and <see cref="DistributionListCloseTests"/>.
/// </summary>
public sealed class DistributionListScreenTests
{
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid List = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid[] Orders = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
    private static readonly Guid[] Customers = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];

    private const string Deliver = "Seçilenleri teslim et";
    private const string Close = "Listeyi kapat";
    private const string Resend = "Yeniden gönder";

    private static readonly string[] Everything =
    [
        InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver, InventoryPermissions.PriceView, DeliveryNotePermissions.View,
        PartiesPermissions.PartiesView, PartiesPermissions.PartiesDetails,
    ];

    private static readonly string[] Depots = [InventoryPermissions.ReservationsView];

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static OutgoingOrder Waiting(int nth, Guid? branch = null, decimal outgoing = 5, decimal reserved = 0, decimal putBack = 0) => new(
        Orders[nth], $"MS-00000{nth + 1}", CustomerOrderType.Order, branch ?? Shop, branch == Depot ? "DEPO" : "MGZ", Customers[nth], $"Müşteri {nth + 1}", OrderPriority.Normal, null, outgoing, reserved,
        [new OutgoingLine(Bearing, "RLM-1", "6205 ZZ", "Adet", outgoing, reserved) { PutBack = putBack }]);

    private static DistributionOrder Listed(int nth, DistributionState state = DistributionState.NotDelivered, decimal quantity = 5, decimal delivered = 0, decimal? deliverable = null, string? note = null) => new(
        Orders[nth], $"MS-00000{nth + 1}", Customers[nth], $"C-{nth + 1}", $"Müşteri {nth + 1}", note, state,
        [new DistributionGoods(Bearing, "RLM-1", "6205 ZZ", "Adet", quantity, delivered) { Deliverable = deliverable ?? (state == DistributionState.Cancelled ? 0 : quantity - delivered) }]);

    private static DistributionListDetail Detail(bool open, params DistributionOrder[] orders) => new(
        new DistributionListItem(List, "DL-000007", Shop, "MGZ", new DateTimeOffset(2026, 12, 29, 9, 0, 0, TimeSpan.Zero), "Ayşe", open ? null : new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero),
            open ? null : "Mehmet", orders.Length, orders.Count(o => o.State == DistributionState.Delivered)),
        "Mağaza", orders) { CompanyName = "Örnek Rulman", CanOperate = true };

    // Gidecekler

    /// <summary>F-13: the orders of one location are chosen; the list is made in the order they stand and its page opens.</summary>
    [Fact]
    public async Task Orders_are_chosen_in_Gidecekler_and_the_page_of_their_list_opens()
    {
        await using var place = new Place { Outgoing = [Waiting(0), Waiting(1, Depot), Waiting(2)] };
        await place.ShowAsync<OutgoingPage>();
        Assert.True(place.Making(0).Disabled);
        Assert.Equal([false, false, false], place.Boxes().Select(b => b.Disabled));

        await place.ChooseAsync(2);
        Assert.Equal([false, true, false], place.Boxes().Select(b => b.Disabled)); // the other location's goods go with another vehicle
        await place.ChooseAsync(0);
        await place.Screen.ClickAsync("Dağıtım listesi yap (2)");

        var sent = Assert.IsType<CreateDistributionListRequest>(Assert.Single(place.Sent).Body);
        Assert.Equal(Shop, sent.BranchId);
        Assert.Equal([Orders[0], Orders[2]], sent.OrderIds!);
        Assert.NotEmpty(sent.IdempotencyKey!);
        Assert.EndsWith($"/dagitim/{List}", place.Address, StringComparison.Ordinal);
    }

    /// <summary>F-17: an order on an open list names it; nothing picked, a reservation and a cancelled order are not offered either.</summary>
    [Fact]
    public async Task What_cannot_go_on_a_list_has_no_box()
    {
        await using var place = new Place
        {
            Outgoing =
            [
                Waiting(0) with { ListId = List, ListCode = "DL-000007" }, Waiting(1, outgoing: 0, reserved: 4),
                Waiting(2, putBack: 5) with { IsCancelled = true }, Waiting(2) with { Type = CustomerOrderType.Reservation },
            ],
        };
        await place.ShowAsync<OutgoingPage>();
        var html = await place.HtmlAsync();

        Assert.Empty(place.Boxes());
        Assert.Contains($"/dagitim/{List}\"", html, StringComparison.Ordinal);
        Assert.Contains("DL-000007", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Dağıtım listesi yap", html, StringComparison.Ordinal);

        await using var depot = new Place(Depots) { Outgoing = [Waiting(0)] };
        await depot.ShowAsync<OutgoingPage>();
        Assert.Empty(depot.Boxes());
    }

    /// <summary>F-21: what goes again is what was sent, with its key, whatever Gidecekler shows by then.</summary>
    [Fact]
    public async Task A_lost_answer_is_asked_for_again_with_the_same_request()
    {
        await using var place = new Place { Outgoing = [Waiting(0), Waiting(1)] };
        place.Answers.Enqueue(Unanswered);
        await place.ShowAsync<OutgoingPage>();
        await place.ChooseAsync(0);
        await place.Screen.ClickAsync("Dağıtım listesi yap (1)");
        Assert.Contains("Yanıt gelmedi; işlem kaydedilmiş olabilir.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.All(place.Boxes(), b => Assert.True(b.Disabled));

        // It was written, and Gidecekler says so.
        place.Outgoing = [Waiting(0) with { ListId = List, ListCode = "DL-000007" }, Waiting(1)];
        await place.SignalAsync();
        await place.Screen.ClickAsync(Resend);

        Assert.Equal(2, place.Sent.Count);
        Assert.Equal(place.Json(0), place.Json(1));
        Assert.EndsWith($"/dagitim/{List}", place.Address, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true, "Dağıtım listesi için yanıt gelmedi; yapılmış olabilir. Dağıtım Listeleri sayfasına bakın.")]
    [InlineData(false, "Dağıtım listesi yapılmadı: Olmaz.")]
    public async Task Gidecekler_left_before_the_answer_says_what_may_have_been_written(bool lost, string said)
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place { Outgoing = [Waiting(0)], Gate = gate.Task };
        place.Answers.Enqueue(lost ? Unanswered : ApiResult.Failed(["Olmaz."]));
        await place.ShowAsync<OutgoingPage>();
        await place.ChooseAsync(0);
        var sending = place.Screen.ClickAsync("Dağıtım listesi yap (1)");
        await place.Screen.LeaveAsync<OutgoingPage>();
        gate.SetResult();
        await sending;

        Assert.Equal(said, Assert.Single(place.Said));
    }

    [Fact]
    public async Task A_refusal_is_said_and_Gidecekler_read_again()
    {
        await using var place = new Place { Outgoing = [Waiting(0), Waiting(1)] };
        place.Answers.Enqueue(ApiResult.Failed(["MS-000001 zaten açık DL-000007 listesinde; önce o listeyi kapatın."]));
        await place.ShowAsync<OutgoingPage>();
        await place.ChooseAsync(0);
        place.Outgoing = [Waiting(0) with { ListId = List, ListCode = "DL-000007" }, Waiting(1)];
        await place.Screen.ClickAsync("Dağıtım listesi yap (1)");

        Assert.Contains("MS-000001 zaten açık DL-000007 listesinde; önce o listeyi kapatın.", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Single(place.Boxes());
        Assert.True(place.Making(0).Disabled); // the order that is on the list is chosen no more
        Assert.Empty(place.Screen.Buttons(Resend));
    }

    /// <summary>Its box goes with its goods, so it may not stay ticked behind the user's back: every list asked for after it would be refused.</summary>
    [Fact]
    public async Task An_order_whose_goods_went_is_ticked_no_more()
    {
        await using var place = new Place { Outgoing = [Waiting(0), Waiting(1)] };
        await place.ShowAsync<OutgoingPage>();
        await place.ChooseAsync(0);
        await place.ChooseAsync(1);
        place.Outgoing = [Waiting(0, outgoing: 0, reserved: 4), Waiting(1)];
        await place.SignalAsync();
        await place.UntilAsync(() => place.Boxes().Count == 1);
        await place.Screen.ClickAsync("Dağıtım listesi yap (1)");

        Assert.Equal([Orders[1]], ((CreateDistributionListRequest)Assert.Single(place.Sent).Body).OrderIds!);
    }

    // Dağıtım Listeleri

    [Fact]
    public async Task The_lists_are_shown_with_what_was_delivered_and_filtered()
    {
        await using var place = new Place { Detail = Detail(true, Listed(0, DistributionState.Delivered, delivered: 5), Listed(1)) };
        await place.ShowAsync<DistributionListsPage>();
        var html = await place.HtmlAsync();
        Assert.All(["DL-000007", "Açık", "MGZ", "Ayşe"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Matches("data-label=\"Sipariş\"[^>]*>\\s*2\\s*<", html);
        Assert.Matches("data-label=\"Teslim edilen\"[^>]*>\\s*1\\s*<", html);

        await place.Screen.TypeAsync("Liste ya da sipariş no", "dl-7 ");
        await place.Screen.RunAsync(() => place.Screen.Parts<FacetChips<DistributionListState>>().Single().SelectedChanged.InvokeAsync(DistributionListState.Closed));
        await place.Screen.RunAsync(() => place.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(Shop));

        Assert.Equal($"skip=0&take=50&branchId={Shop}&open=false&code=dl-7", place.Queries[^1].ToQueryString());
        Assert.Equal($"skip=0&take=50&open=true&partyId={Customers[0]}", new DistributionListQuery(State: DistributionListState.Open, PartyId: Customers[0]).ToQueryString());
    }

    // The page of a list

    [Fact]
    public async Task The_page_says_what_became_of_each_order()
    {
        var slip = Guid.NewGuid();
        await using var place = new Place
        {
            Detail = Detail(true, Listed(0, DistributionState.Partly, delivered: 2, note: "Arka kapı") with { Slips = [new DistributionSlip(slip, "TF-000031", default)] }, Listed(1, DistributionState.Cancelled), Listed(2)),
        };
        await place.OpenAsync();
        var html = await place.HtmlAsync();

        Assert.All(["DL-000007", "Mağaza", "Ayşe", "0 / 3", "Kısmen teslim edildi", "İptal edildi", "Teslim edilmedi", "5 Adet · 2 teslim edildi", "Not: Arka kapı", "TF-000031",
            $"/teslim-fisleri/{slip}", $"/siparisler/{Orders[1]}", $"/dagitim/{List}/yazdir"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal((1, 1), (place.Screen.Buttons(Deliver).Count, place.Screen.Buttons(Close).Count));

        // Another device delivers the rest: the list has closed by itself.
        place.Detail = Detail(false, Listed(0, DistributionState.Delivered, delivered: 5), Listed(1, DistributionState.Cancelled), Listed(2, DistributionState.Delivered, delivered: 5));
        await place.SignalAsync();
        html = await place.HtmlAsync();
        Assert.All(["Kapandı", "Mehmet", "2 / 3"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal((0, 0), (place.Screen.Buttons(Deliver).Count, place.Screen.Buttons(Close).Count));
    }

    /// <summary>F-20: the depot sees the list and prints it.</summary>
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Who_may_not_deliver_there_sees_and_prints(bool mayDeliver, bool operates)
    {
        await using var place = new Place(mayDeliver ? Everything : Depots) { Detail = Detail(true, Listed(0)) with { CanOperate = operates } };
        await place.OpenAsync();

        Assert.Equal((0, 0), (place.Screen.Buttons(Deliver).Count, place.Screen.Buttons(Close).Count));
        Assert.Contains($"/dagitim/{List}/yazdir", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_list_is_closed_after_a_question(bool sure)
    {
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1, DistributionState.Delivered, delivered: 5), Listed(2, DistributionState.Cancelled)) };
        await place.OpenAsync();
        var closing = place.Screen.ClickAsync(Close);
        await place.WindowsAsync(1);
        Assert.Contains("1 siparişin teslim edilmeyen malı Gidecekler'de kalır ve başka bir listeye konabilir. Kapatılan liste yeniden açılmaz.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        await place.Screen.ClickAsync(sure ? Close : "Vazgeç", first: false);
        await closing;

        Assert.Equal(sure ? 1 : 0, place.Closed);
        Assert.Equal(sure ? 0 : 1, place.Screen.Buttons(Close).Count);
    }

    // Seçilenleri teslim et

    /// <summary>F-14, F-15: each order is its own delivery with its own slip; one refused stops no other, and one left out is not sent.</summary>
    [Fact]
    public async Task The_chosen_orders_are_delivered_one_after_the_other()
    {
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1), Listed(2, deliverable: 3)) };
        await place.OpenWindowAsync();
        await place.ChooseAsync(1, chosen: false);
        await place.Screen.TypeAsync("Teslim alan", " Ali ", nth: 1);
        await place.Screen.TypeAsync("Teslim alan", "Veli");
        place.Answers.Enqueue(ApiResult.Failed(["Sipariş değişti."]));
        place.Detail = Detail(true, Listed(0, deliverable: 2), Listed(1), Listed(2, DistributionState.Partly, delivered: 3, deliverable: 0));
        await place.Screen.ClickAsync("Teslim et (2)");

        Assert.Equal([Orders[0], Orders[2]], place.Sent.Select(s => s.Order));
        var sent = place.Sent.Select(s => (DeliverOrderRequest)s.Body).ToList();
        Assert.Equal([new DeliverLine(Bearing, 5)], sent[0].Lines!);
        Assert.Equal([new DeliverLine(Bearing, 3)], sent[1].Lines!);
        Assert.Equal(("Veli", (string?)null), (sent[0].ReceivedBy, sent[1].ReceivedBy));
        Assert.NotEqual(sent[0].IdempotencyKey, sent[1].IdempotencyKey);
        var window = await place.WindowHtmlAsync();
        Assert.All(["Sipariş değişti.", "TF-000002", "2 Adet"], text => Assert.Contains(text, window, StringComparison.Ordinal));

        // Pressed again: only what is still to give, and what of it can be given now.
        await place.ChooseAsync(1);
        await place.Screen.ClickAsync("Teslim et (2)");
        Assert.Equal([Orders[0], Orders[2], Orders[0], Orders[1]], place.Sent.Select(s => s.Order));
        Assert.Equal([new DeliverLine(Bearing, 2)], ((DeliverOrderRequest)place.Sent[2].Body).Lines!);
        Assert.Empty(place.Screen.Buttons("Teslim et (0)"));

        var reads = place.Reads;
        await place.Screen.ClickAsync("Kapat", first: false);
        await place.UntilAsync(() => place.Reads > reads);
    }

    /// <summary>F-15: a cancelled order and one whose goods went another way say so and are not offered.</summary>
    [Fact]
    public async Task An_order_with_nothing_to_give_says_why()
    {
        await using var place = new Place { Detail = Detail(true, Listed(0, DistributionState.Cancelled), Listed(1, deliverable: 0), Listed(2, DistributionState.Delivered, delivered: 5)) };
        await place.OpenWindowAsync();
        var window = await place.WindowHtmlAsync();

        Assert.All(["Sipariş iptal edildi; malı rafa geri alınacak.", "Bu siparişin listedeki malından teslim edilecek kalmadı; siparişe bakın."], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.DoesNotContain("MS-000003", window, StringComparison.Ordinal);
        Assert.Empty(place.Boxes());
        Assert.True(place.Screen.Button("Teslim et (0)").Disabled);
    }

    [Fact]
    public async Task A_delivery_whose_answer_was_lost_goes_again_as_it_was_sent()
    {
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1)) };
        await place.OpenWindowAsync();
        place.Answers.Enqueue(Unanswered);
        await place.Screen.ClickAsync("Teslim et (2)");
        Assert.Equal(2, place.Sent.Count); // the other one went all the same
        Assert.Contains("Yanıt gelmedi; işlem kaydedilmiş olabilir.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Boxes().Single().Disabled);
        Assert.True(place.Screen.Button("Teslim et (0)").Disabled);
        Assert.Empty(place.Screen.Buttons("Miktarı değiştir"));

        place.Posted = true;
        await place.Screen.ClickAsync(Resend);

        Assert.Equal(place.Json(0), place.Json(2));
        Assert.Contains("daha önce kaydedilmişti", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons(Resend));
    }

    /// <summary>The page is left while the first one is under way: the rest is not delivered behind the user's back.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_window_left_sends_no_more_and_says_what_may_have_been_written(bool answered)
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1)) };
        await place.OpenWindowAsync();
        place.Answers.Enqueue(Unanswered);
        if (!answered)
        {
            place.Gate = gate.Task;
        }

        var sending = place.Screen.ClickAsync("Teslim et (2)");
        if (answered)
        {
            await sending;
        }

        await place.Screen.LeaveAsync<MudDialogProvider>();
        gate.SetResult();
        await sending;

        Assert.Equal(answered ? 2 : 1, place.Sent.Count);
        Assert.Equal("MS-000001 · Teslim için yanıt gelmedi; kaydedilmiş olabilir. Vermeden önce siparişin teslim fişlerine bakın.", Assert.Single(place.Said));
    }

    [Fact]
    public async Task A_double_tap_delivers_once()
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1)) };
        await place.OpenWindowAsync();
        place.Gate = gate.Task;
        var button = place.Screen.Button("Teslim et (2)");
        var taps = place.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        Assert.Equal([Orders[0]], place.Sent.Select(s => s.Order)); // the second order waits for the first, whatever is tapped
        gate.SetResult();
        await taps;

        Assert.Equal([Orders[0], Orders[1]], place.Sent.Select(s => s.Order));
    }

    /// <summary>"Miktarı değiştir" is the order's own window; what it writes is the card's delivery.</summary>
    [Fact]
    public async Task Another_quantity_is_given_in_the_orders_own_window()
    {
        await using var place = new Place { Detail = Detail(true, Listed(0), Listed(1)) };
        await place.OpenWindowAsync();
        _ = place.Screen.ClickAsync("Miktarı değiştir");
        await place.WindowsAsync(2);
        await place.Screen.TypeAsync("Teslim (Adet)", "1");
        await place.Screen.ClickAsync("Teslim et", first: false);
        await place.WindowsAsync(1);

        var (order, body) = Assert.Single(place.Sent);
        Assert.Equal(Orders[0], order);
        Assert.Equal([new DeliverLine(Bearing, 1)], ((DeliverOrderRequest)body).Lines!);
        Assert.Contains("TF-000001", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.Single(place.Screen.Buttons("Teslim et (1)"));
    }

    // The paper

    /// <summary>F-13, F-20: address and phone come from the card, for who may see them; the paper has no price.</summary>
    [Fact]
    public async Task The_paper_has_the_address_for_who_may_see_it()
    {
        await using var place = new Place
        {
            Detail = Detail(true, Listed(0, delivered: 2, state: DistributionState.Partly, note: "Arka kapı"), Listed(1), Listed(2, DistributionState.Cancelled)),
            Cards = { [Customers[0]] = ("Sanayi Mah. 5. Sok. No 3", "0532 000 00 00"), [Customers[1]] = (null, null) },
        };
        await place.PrintAsync();
        var html = await place.HtmlAsync();

        Assert.All(["Örnek Rulman", "Mağaza", "Dağıtım listesi DL-000007", "MS-000001", "Müşteri 1", "Sanayi Mah. 5. Sok. No 3", "Tel: 0532 000 00 00", "Not: Arka kapı", "5 Adet", "6205 ZZ",
            "Adres yok", "Adres okunamadı; sayfayı yenileyin", "MS-000003</b> · İptal edildi", "Teslim alan / imza"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("TL", html, StringComparison.Ordinal);
        Assert.False(place.Screen.Button("Yazdır").Disabled);
    }

    [Theory]
    [InlineData(PartiesPermissions.PartiesDetails)]
    [InlineData(PartiesPermissions.PartiesView)]
    public async Task Without_the_right_nobody_asks_for_an_address(string missing)
    {
        await using var place = new Place([.. Everything.Where(p => p != missing)]) { Detail = Detail(true, Listed(0)), Cards = { [Customers[0]] = ("Sanayi Mah.", "0532") } };
        await place.PrintAsync();
        var html = await place.HtmlAsync();

        Assert.Contains("Adres için cari detay izni gerekir", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Sanayi Mah.", html, StringComparison.Ordinal);
        Assert.Equal(0, place.CardReads);
    }

    /// <summary>A browser and the server behind it.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent root;
        private HtmlRootComponent windows;

        public Place()
            : this(Everything)
        {
        }

        public Place(string[] permissions)
        {
            Screen = ComponentRenderer.CreateFor(permissions, services =>
            {
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSingleton(Fake.Of<IDistributionListsClient>(async (name, args) =>
                {
                    switch (name)
                    {
                        case nameof(IDistributionListsClient.ListAsync):
                            Queries.Add((DistributionListQuery)args[0]!);
                            Reads++;
                            return ApiResult<DistributionListPage>.Success(new DistributionListPage(1, [Detail.Header]));
                        case nameof(IDistributionListsClient.GetAsync):
                            Reads++;
                            return ApiResult<DistributionListDetail>.Success(Detail);
                        case nameof(IDistributionListsClient.CloseAsync):
                            Closed++;
                            return ApiResult<DistributionListDetail>.Success(Detail with { Header = Detail.Header with { ClosedAt = DateTimeOffset.UnixEpoch } });
                        case nameof(IDistributionListsClient.CreateAsync):
                            return await WriteAsync(List, args[0]!, () => Detail);
                        default:
                            throw new NotSupportedException(name);
                    }
                }));
                services.AddSingleton(Fake.Of<IOrdersClient>(async (name, args) =>
                {
                    switch (name)
                    {
                        case nameof(IOrdersClient.ListOutgoingAsync):
                            Reads++;
                            return ApiResult<OutgoingOrderPage>.Success(new OutgoingOrderPage(Outgoing.Count, Outgoing));
                        case nameof(IOrdersClient.GetAsync):
                            return ApiResult<OrderDetail>.Success(OrderOf((Guid)args[0]!));
                        case nameof(IOrdersClient.DeliverAsync):
                            var order = (Guid)args[0]!;
                            return await WriteAsync(order, args[1]!, () => new OrderOperationResult(
                                OrderOf(order), new StockOperationResult(Guid.NewGuid(), Posted, []) { DeliveryNoteId = Guid.NewGuid(), DeliveryNoteCode = $"TF-00000{Sent.Count}" }) { Replayed = Posted });
                        default:
                            throw new NotSupportedException(name);
                    }
                }));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", true, 1, 1)]),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, args) =>
                {
                    Assert.Equal(nameof(IPartiesClient.GetAsync), name);
                    CardReads++;
                    var id = (Guid)args[0]!;
                    return Task.FromResult<object>(Cards.TryGetValue(id, out var card)
                        ? ApiResult<PartySummary>.Success(new PartySummary(id, "C", "Cari", default, null, null, card.Phone, null, card.Address, true, false, true, default, null))
                        : ApiResult<PartySummary>.Failed(Unanswered));
                }));
                services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."]))));
                services.AddSingleton(Fake.Of<ITransfersClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            });
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public IReadOnlyList<OutgoingOrder> Outgoing { get; set; } = [];

        public DistributionListDetail Detail { get; set; } = DistributionListScreenTests.Detail(true, Listed(0));

        public Dictionary<Guid, (string? Address, string? Phone)> Cards { get; } = [];

        /// <summary>What the next writes are answered with instead of being written.</summary>
        public Queue<ApiResult> Answers { get; } = [];

        /// <summary>The server knew the key.</summary>
        public bool Posted { get; set; }

        public Task Gate { get; set; } = Task.CompletedTask;

        public List<(Guid Order, object Body)> Sent { get; } = [];

        public List<DistributionListQuery> Queries { get; } = [];

        public int Reads { get; private set; }

        public int CardReads { get; private set; }

        public int Closed { get; private set; }

        public string Address => navigation.Uri;

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public string Json(int nth) => JsonSerializer.Serialize(Sent[nth].Body, Sent[nth].Body.GetType());

        public async Task ShowAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            root = await Screen.ShowAsync<T>(parameters ?? []);
        }

        public Task OpenAsync() => ShowAsync<DistributionDetailPage>(new() { [nameof(DistributionDetailPage.Id)] = List });

        public Task PrintAsync() => ShowAsync<DistributionListPrintPage>(new() { [nameof(DistributionListPrintPage.Id)] = List });

        /// <summary>"Seçilenleri teslim et"; the button is done only when its window closes, so it is not waited for.</summary>
        public async Task OpenWindowAsync()
        {
            await OpenAsync();
            _ = Screen.ClickAsync(Deliver);
            await WindowsAsync(1);
        }

        public Task WindowsAsync(int count) => UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == count);

        public IReadOnlyList<MudCheckBox<bool>> Boxes() => Screen.Parts<MudCheckBox<bool>>();

        public MudButton Making(int count) => Screen.Button($"Dağıtım listesi yap ({count})");

        public Task ChooseAsync(int nth, bool chosen = true) => Screen.RunAsync(() => Boxes()[nth].ValueChanged.InvokeAsync(chosen));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task<string> WindowHtmlAsync() => Screen.HtmlAsync(windows);

        /// <summary>Something changed at the location; waits until the page has read again.</summary>
        public async Task SignalAsync()
        {
            var reads = Reads;
            Live.Send(new LiveSignal(LiveTopic.Reservations, [], [], [Shop], List));
            await UntilAsync(() => Reads > reads);
        }

        public async Task UntilAsync(Func<bool> seen)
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

        private static OrderDetail OrderOf(Guid id) => new(
            new OrderListItem(id, "MS-000001", CustomerOrderType.Order, DocumentKind.CustomerOrder, Shop, "MGZ", Customers[0], "C-1", "Müşteri 1", default, null, false, true, 1, null) { Version = [7] },
            [new OrderLine(Bearing, "RLM-1", "6205 ZZ", Guid.NewGuid(), "Adet", 0, 0, 0, 5, null, null) { Quantity = 5, InOutgoing = 5 }]);

        private async Task<object> WriteAsync<T>(Guid order, object body, Func<T> written)
        {
            Sent.Add((order, body));
            await Gate;
            return Answers.TryDequeue(out var refused) ? ApiResult<T>.Failed(refused) : ApiResult<T>.Success(written());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
