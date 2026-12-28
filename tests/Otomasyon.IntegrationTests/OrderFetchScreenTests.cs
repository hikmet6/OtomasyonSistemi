using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Picking;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The screens of goods fetched for an order (T2-08, K9, K10): the order page asks another location and shows where its
/// requests stand, and the depot's transfer and picking pages name the order. The pages are drawn whole; their clients answer
/// from here.
/// </summary>
public sealed class OrderFetchScreenTests
{
    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Depot = Guid.NewGuid();
    private static readonly Guid Other = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid Transfer = Guid.NewGuid();
    private static readonly Guid List = Guid.NewGuid();

    private const string Fetch = "Depodan getir";
    private const string Ask = "Depodan iste";
    private const string Withdraw = "İsteği geri çek";
    private const string Dispatch = "Araç çıktı";
    private const string CancelledWarning = "Sipariş iptal edildi: malı rafa geri alın";

    private static readonly string[] Seller = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, TransferPermissions.View];

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static ApiResult Refused(string field, string message) =>
        new() { Errors = [message], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [message] } };

    private static TransferOrder Named(bool opens = true, bool cancelled = false, OrderPriority priority = OrderPriority.Urgent) =>
        new(Order, "MS-000042", priority, cancelled) { CanOpen = opens };

    private static OrderFetch Request(TransferStatus status, bool any = false, bool all = false, decimal arrived = 0) => new(
        Transfer, "TR-000007", Depot, "DEPO", status, DateTimeOffset.UnixEpoch, [new OrderFetchLine(Bearing, 3, status is TransferStatus.Preparing or TransferStatus.OnTheWay ? 3 - arrived : 0) { Arrived = arrived }])
    {
        AnyPicked = any, AllPicked = all,
    };

    // The order page

    [Theory]
    [InlineData(TransferStatus.Preparing, false, false, 0, "Hazırlanıyor", true)]
    [InlineData(TransferStatus.Preparing, true, false, 0, "Hazırlanıyor", false)]
    [InlineData(TransferStatus.Preparing, true, true, 0, "Toplandı", false)]
    [InlineData(TransferStatus.OnTheWay, false, false, 0, "Yolda", false)]
    [InlineData(TransferStatus.OnTheWay, false, false, 1, "Yolda", false)]
    [InlineData(TransferStatus.Received, false, false, 3, "Geldi", false)]
    [InlineData(TransferStatus.Received, false, false, 0, "Gelmedi", false)]
    [InlineData(TransferStatus.Cancelled, false, false, 0, "İptal", false)]
    public async Task The_order_shows_where_each_request_stands(TransferStatus status, bool any, bool all, int arrived, string said, bool withdraws)
    {
        await using var place = new Place();
        place.Now = place.Now with { Fetches = [Request(status, any, all, arrived)] };
        await place.OpenOrderAsync();
        var html = await place.HtmlAsync();

        Assert.Contains("Depodan gelen", html, StringComparison.Ordinal);
        Assert.Contains($"/transferler/{Transfer}", html, StringComparison.Ordinal);
        Assert.Contains("TR-000007", html, StringComparison.Ordinal);
        Assert.Contains($">{said}<", html.Replace(" ", string.Empty, StringComparison.Ordinal).Replace("\r", string.Empty, StringComparison.Ordinal).Replace("\n", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(arrived is 1, html.Contains("(1 geldi)", StringComparison.Ordinal));
        Assert.Equal(arrived is 1, html.Contains("geldi)", StringComparison.Ordinal)); // All of it came: the state says so.
        Assert.Equal(withdraws, place.Screen.Buttons(Withdraw).Count == 1);
    }

    [Fact]
    public async Task What_is_to_come_stands_in_the_line_and_only_when_something_is()
    {
        await using var place = new Place();
        await place.OpenOrderAsync();
        var html = await place.HtmlAsync();
        Assert.DoesNotContain("Yolda/istenen", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Depodan gelen", html, StringComparison.Ordinal);

        place.Now = place.Now with { Lines = [place.Now.Lines[0] with { Coming = 3, Waiting = 2 }, place.Now.Lines[1]], Fetches = [Request(TransferStatus.OnTheWay)] };
        await place.SignalAsync(LiveTopic.Transfers, Transfer);
        Assert.Contains("data-label=\"Yolda/istenen\"", await place.HtmlAsync(), StringComparison.Ordinal);

        // A signal of its transfer that names none of the order's products, such as its cancelling at the sender.
        place.Now = place.Before with { Fetches = [Request(TransferStatus.Cancelled)] };
        await place.SignalAsync(LiveTopic.Transfers, Transfer, Guid.NewGuid());
        html = await place.HtmlAsync();
        Assert.Contains("İptal", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Yolda/istenen", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", true)]
    [InlineData("permission", false)]
    [InlineData("operate", false)]
    [InlineData("alone", false)] // Sees no other location, so there is nowhere to ask.
    [InlineData("nothing", false)]
    [InlineData("reservation", false)]
    [InlineData("closed", false)]
    public async Task Goods_are_asked_for_by_who_may_and_only_while_the_order_waits(string without, bool offered)
    {
        await using var place = new Place(without == "permission" ? [InventoryPermissions.ReservationsView] : Seller);
        place.Now = without switch
        {
            "nothing" => place.Now with { Lines = [.. place.Now.Lines.Select(l => l with { Waiting = 0 })] },
            "reservation" => place.Now with { Header = place.Now.Header with { Type = CustomerOrderType.Reservation } },
            "closed" => place.Now with { Header = place.Now.Header with { IsOpen = false } },
            _ => place.Now,
        };
        place.Seen = without switch
        {
            "operate" => [place.Seen[0] with { CanOperate = false }, place.Seen[1]],
            "alone" => [place.Seen[0]],
            _ => place.Seen,
        };
        await place.OpenOrderAsync();

        Assert.Equal(offered, place.Screen.Buttons(Fetch).Count == 1);
    }

    /// <summary>A request that may still be given up is not for who may not write the order, or works elsewhere.</summary>
    [Theory]
    [InlineData("permission")]
    [InlineData("operate")]
    [InlineData("closed")]
    public async Task A_request_is_given_up_only_by_who_may_ask(string without)
    {
        await using var place = new Place(without == "permission" ? [InventoryPermissions.ReservationsView] : Seller);
        place.Now = place.Now with { Fetches = [Request(TransferStatus.Preparing)], Header = place.Now.Header with { IsOpen = without != "closed" } };
        place.Seen = without == "operate" ? [place.Seen[0] with { CanOperate = false }, place.Seen[1]] : place.Seen;
        await place.OpenOrderAsync();

        Assert.Contains("TR-000007", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons(Withdraw));
    }

    /// <summary>The boxes come with what waits, as far as the sender has it free; a product it does not have is not asked for.</summary>
    [Fact]
    public async Task The_window_comes_filled_with_what_the_sender_can_give()
    {
        await using var place = new Place { Free = new() { [(Depot, Bearing)] = 3 } };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        var window = await place.WindowHtmlAsync();
        Assert.Contains("bekleyen 5 Adet · satılabilir 3", window, StringComparison.Ordinal);
        Assert.Contains("bekleyen 2 Adet · satılabilir 0", window, StringComparison.Ordinal);

        await place.ConfirmAsync(Ask);

        var sent = Assert.IsType<FetchOrderRequest>(Assert.Single(place.Sent));
        Assert.Equal(Depot, sent.SourceBranchId);
        Assert.Equal([new OrderQuantity(Bearing, 3)], sent.Lines!);
        Assert.Equal(place.Before.Header.Version, sent.Version);
        await place.ClosedAsync();
        Assert.Contains("Hazırlanıyor", await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.Contains(place.Said, s => s.Contains("DEPO", StringComparison.Ordinal) && s.Contains("TR-000007", StringComparison.Ordinal));
    }

    /// <summary>Of several senders the one that has the most of the waiting products is chosen; another choice fills the boxes anew.</summary>
    [Fact]
    public async Task The_sender_that_has_the_goods_is_chosen_and_another_fills_the_boxes_anew()
    {
        await using var place = new Place { Free = new() { [(Depot, Bearing)] = 9, [(Depot, Belt)] = 1, [(Other, Bearing)] = 4 } };
        place.Seen = [.. place.Seen, new BinBranchSummary(Other, "MGZ2", "Mağaza 2", true, 1, 1)];
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        Assert.Equal(Depot, place.Source.GetState(x => x.Value));
        Assert.Equal([5m, 1m], place.Typed());

        await place.Screen.RunAsync(() => place.Source.ValueChanged.InvokeAsync(Other));
        Assert.Equal([4m, null], place.Typed());
        await place.ConfirmAsync(Ask);
        var sent = Assert.IsType<FetchOrderRequest>(Assert.Single(place.Sent));
        Assert.Equal(Other, sent.SourceBranchId);
        Assert.Equal([new OrderQuantity(Bearing, 4)], sent.Lines!);
    }

    [Fact]
    public async Task When_the_stock_cannot_be_read_all_that_waits_is_offered()
    {
        await using var place = new Place { StockReads = false };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);

        Assert.Equal([5m, 2m], place.Typed());
        Assert.DoesNotContain("satılabilir", await place.WindowHtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The answer was lost: the same request goes again with its key, whatever is typed, and the window cannot be changed or closed by accident.</summary>
    [Fact]
    public async Task A_lost_answer_is_asked_for_again_with_the_same_request()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.ConfirmAsync(Ask);
        Assert.Contains("Yanıt gelmedi", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Source.Disabled);
        Assert.All(place.Screen.Parts<NumberBox>(), b => Assert.True(b.Disabled));

        place.Answer = null;
        await place.ConfirmAsync("Yeniden gönder");

        Assert.Equal(2, place.Sent.Count);
        Assert.Same(place.Sent[0], place.Sent[1]);
        await place.ClosedAsync();
    }

    /// <summary>Given up without its answer the page says where to look, and reads the order again.</summary>
    [Fact]
    public async Task A_request_given_up_without_its_answer_is_named_on_the_page()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.ConfirmAsync(Ask);
        var reads = place.OrderReads;
        place.Now = place.Now with { Fetches = [Request(TransferStatus.Preparing)] };

        await place.ConfirmAsync("Vazgeç");
        await place.ClosedAsync();

        await place.UntilAsync(() => place.OrderReads > reads);
        var html = await place.HtmlAsync();
        Assert.Contains("gönderilmiş olabilir", html, StringComparison.Ordinal);
        Assert.Contains("TR-000007", html, StringComparison.Ordinal);
        await place.Screen.ClickAsync("Yenile");
        Assert.DoesNotContain("gönderilmiş olabilir", await place.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_left_while_the_answer_is_lost_says_so()
    {
        await using var place = new Place { Answer = Unanswered };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.ConfirmAsync(Ask);
        Assert.Empty(place.Said);

        await place.Screen.LeaveAsync<MudDialogProvider>();

        Assert.Contains("gönderilmiş olabilir", Assert.Single(place.Said), StringComparison.Ordinal);
    }

    /// <summary>A refusal stays under its box with what was typed; the figures are read again and the next send has a new key.</summary>
    [Fact]
    public async Task A_refusal_keeps_what_was_typed_and_reads_the_stock_again()
    {
        await using var place = new Place
        {
            Free = new() { [(Depot, Bearing)] = 5 },
            Answer = Refused("lines[0].quantity", "Depoda bu kadar yok."),
        };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.Screen.TypeAsync("İstenecek", "4");
        place.Free[(Depot, Bearing)] = 2;
        await place.ConfirmAsync(Ask);

        var window = await place.WindowHtmlAsync();
        Assert.Contains("Depoda bu kadar yok.", window, StringComparison.Ordinal);
        Assert.Contains("satılabilir 2", window, StringComparison.Ordinal);
        Assert.Equal(4m, place.Typed()[0]);

        place.Answer = null;
        await place.Screen.TypeAsync("İstenecek", "2");
        await place.ConfirmAsync(Ask);
        var sent = place.Sent.Cast<FetchOrderRequest>().ToList();
        Assert.Equal([4m, 2m], sent.Select(s => s.Lines![0].Quantity));
        Assert.NotEqual(sent[0].IdempotencyKey, sent[1].IdempotencyKey);
    }

    [Fact]
    public async Task An_order_that_changed_meanwhile_is_opened_again()
    {
        await using var place = new Place
        {
            Answer = Refused("version", "Sipariş bu arada değişti."),
        };
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.ConfirmAsync(Ask);

        Assert.Contains(OrderScreen.ReopenMessage, await place.WindowHtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc")] // Not a number: nothing goes, not even the other line.
    [InlineData("6")] // More than waits.
    public async Task What_cannot_be_asked_for_is_not_sent(string typed)
    {
        await using var place = new Place();
        await place.OpenOrderAsync();
        await place.WindowAsync(Fetch);
        await place.Screen.TypeAsync("İstenecek", typed);
        if (typed == "6")
        {
            Assert.Contains("En çok 5: siparişte bekleyen miktar.", await place.WindowHtmlAsync(), StringComparison.Ordinal);
            Assert.True(place.Screen.Button(Ask, first: false).Disabled);
            return;
        }

        await place.ConfirmAsync(Ask);
        Assert.Empty(place.Sent);
        Assert.Single(place.Screen.Parts<MudDialogContainer>());
    }

    [Fact]
    public async Task Giving_a_request_up_is_asked_first_and_sent_once()
    {
        await using var place = new Place { Answer = Unanswered };
        place.Now = place.Now with { Fetches = [Request(TransferStatus.Preparing)] };
        await place.OpenOrderAsync();

        // Asked, and answered no: nothing is sent.
        await place.WindowAsync(Withdraw);
        Assert.Contains("TR-000007", await place.WindowHtmlAsync(), StringComparison.Ordinal);
        await place.ConfirmAsync("Vazgeç");
        await place.ClosedAsync();
        Assert.Empty(place.Sent);

        // The answer is lost and the order shows nothing new: pressed again the same request goes.
        for (var i = 1; i <= 2; i++)
        {
            await place.WindowAsync(Withdraw);
            await place.ConfirmAsync(Withdraw);
            await place.ClosedAsync();
            await place.UntilAsync(() => place.Sent.Count == i && place.Said.Count == i && place.Screen.Buttons(Withdraw).All(b => !b.Disabled));
            place.Answer = null;
        }

        var sent = place.Sent.Cast<WithdrawFetchRequest>().ToList();
        Assert.Equal((sent[0].IdempotencyKey, place.Before.Header.Version), (sent[1].IdempotencyKey, sent[1].Version!));
        Assert.Contains(place.Said, s => s.Contains("Sunucuya ulaşılamadı.", StringComparison.Ordinal));
        Assert.Contains(place.Said, s => s.Contains("TR-000007 isteği geri çekildi", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_page_left_meanwhile_does_not_speak_of_the_request_given_up()
    {
        var gate = new TaskCompletionSource();
        await using var place = new Place { Gate = gate.Task };
        place.Now = place.Now with { Fetches = [Request(TransferStatus.Preparing)] };
        await place.OpenOrderAsync();
        await place.WindowAsync(Withdraw);
        await place.ConfirmAsync(Withdraw);
        await place.UntilAsync(() => place.Sent.Count == 1);

        await place.Screen.LeaveAsync<OrderDetailPage>();
        gate.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Empty(place.Said);
    }

    [Fact]
    public async Task The_list_of_orders_marks_those_with_goods_to_come()
    {
        await using var place = new Place();
        await place.ShowAsync<OrdersPage>();
        Assert.DoesNotContain(">Depodan<", place.Squeezed(await place.HtmlAsync()), StringComparison.Ordinal);

        place.Now = place.Now with { Header = place.Now.Header with { IsFetching = true } };
        await place.SignalAsync(LiveTopic.Reservations, Order);
        Assert.Contains(">Depodan<", place.Squeezed(await place.HtmlAsync()), StringComparison.Ordinal);
    }

    // The transfer pages

    /// <summary>The order's number is a link only for who may open it: with the right to see orders and access to its location.</summary>
    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    public async Task The_depots_pages_name_the_order(bool permission, bool access, bool links)
    {
        var orderPage = $"/siparisler/{Order}";
        string[] keys = [TransferPermissions.View, TransferPermissions.Create, PickListPermissions.View, .. permission ? [InventoryPermissions.ReservationsView] : Array.Empty<string>()];
        await using var place = new Place(keys);
        place.Named = Named(access);
        async Task SaysAsync(bool urgent = true)
        {
            var html = await place.HtmlAsync();
            Assert.Contains("MS-000042", html, StringComparison.Ordinal);
            Assert.Equal(links, html.Contains(orderPage, StringComparison.Ordinal));
            Assert.Equal(urgent, html.Contains("Acil", StringComparison.Ordinal));
        }

        await place.OpenTransferAsync();
        Assert.Contains("Müşteri siparişi", await place.HtmlAsync(), StringComparison.Ordinal);
        await SaysAsync();
        await place.ShowAsync<TransfersPage>();
        await SaysAsync();
        await place.ShowAsync<OutgoingTransfers>(new() { [nameof(OutgoingTransfers.MaySend)] = (Func<Guid, bool>)(_ => true) });
        await SaysAsync();
        await place.ShowAsync<PickListsPage>();
        await SaysAsync();
        await place.Screen.RunAsync(() => place.Screen.Parts<Web.Ui.Reports.ListModeSwitch>().Single().DetailedChanged.InvokeAsync(true));
        await SaysAsync();
        await place.ShowAsync<PickListDetailPage>(new() { [nameof(PickListDetailPage.Id)] = List });
        Assert.Contains("Müşteri siparişi", await place.HtmlAsync(), StringComparison.Ordinal);
        await SaysAsync();
        await place.ShowAsync<PickListPrintPage>(new() { [nameof(PickListPrintPage.Id)] = List });
        var paper = await place.HtmlAsync();
        Assert.Contains("Müşteri siparişi: <b>MS-000042</b>", paper, StringComparison.Ordinal);
        Assert.Contains("Öncelik: <b>Acil</b>", paper, StringComparison.Ordinal);

        // An order that is not urgent any more.
        place.Named = Named(access, priority: OrderPriority.Normal);
        await place.OpenTransferAsync();
        await SaysAsync(urgent: false);
    }

    /// <summary>K7: the picked goods of a cancelled order go back to a shelf; the vehicle takes nothing of them.</summary>
    [Fact]
    public async Task Goods_of_a_cancelled_order_are_not_sent()
    {
        await using var place = new Place([TransferPermissions.View, TransferPermissions.Create]);
        await place.OpenTransferAsync();
        Assert.DoesNotContain(CancelledWarning, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(place.Screen.Button(Dispatch).Disabled);

        // The order is cancelled at the shop while the page is open.
        place.Named = Named(cancelled: true);
        await place.SignalAsync(LiveTopic.Reservations, Order);
        Assert.Contains(CancelledWarning, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Button(Dispatch).Disabled);
        Assert.False(place.Screen.Button("Rafa geri al").Disabled);

        await place.ShowAsync<OutgoingTransfers>(new() { [nameof(OutgoingTransfers.MaySend)] = (Func<Guid, bool>)(_ => true) });
        Assert.Contains(CancelledWarning, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(place.Screen.Button(Dispatch, first: false).Disabled); // Drawn after the first page's.
    }

    /// <summary>Goods already on the way arrive all the same (K7), so nothing stops the receiver.</summary>
    [Fact]
    public async Task Goods_on_the_way_for_a_cancelled_order_are_taken_over()
    {
        await using var place = new Place([TransferPermissions.View, TransferPermissions.Receive]) { Named = Named(cancelled: true), Status = TransferStatus.OnTheWay };
        await place.OpenTransferAsync();

        Assert.DoesNotContain(CancelledWarning, await place.HtmlAsync(), StringComparison.Ordinal);
        Assert.False(place.Screen.Button("Teslim al").Disabled);
    }

    /// <summary>The window and the page say where the order's goods go; any other transfer says what it said.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Taking_over_says_where_the_goods_go(bool bound)
    {
        await using var place = new Place([TransferPermissions.View, TransferPermissions.Receive]) { Status = TransferStatus.OnTheWay };
        place.Named = bound ? place.Named : null;
        await place.OpenTransferAsync();
        await place.WindowAsync("Teslim al");
        Assert.Equal(bound, (await place.WindowHtmlAsync()).Contains("Gidecekler", StringComparison.Ordinal));

        await place.Screen.TypeAsync("Gelen", "3");
        await place.ConfirmAsync("Teslim al");
        await place.ClosedAsync();
        Assert.Equal(bound, Assert.Single(place.Said).Contains("Gidecekler", StringComparison.Ordinal));
    }

    /// <summary>What was cut from a bound transfer nobody can pick: a list is offered for what it still has set aside.</summary>
    [Theory]
    [InlineData(true, 0, false)]
    [InlineData(true, 1, true)]
    [InlineData(false, 0, true)]
    public async Task A_list_is_offered_while_something_can_be_picked(bool bound, int left, bool offered)
    {
        await using var place = new Place([TransferPermissions.View, PickListPermissions.Execute]) { Left = left };
        place.Named = bound ? place.Named : null;
        await place.OpenTransferAsync();

        Assert.Equal(offered, place.Screen.Buttons("Toplama listesi aç").Count > 0);
    }

    /// <summary>The order changed at the other end: its transfer and its pick list are read again; the same change of a stranger's order is not.</summary>
    [Theory]
    [InlineData("transfer", LiveTopic.Reservations, true)]
    [InlineData("transfer", LiveTopic.Picking, true)]
    [InlineData("transfer", LiveTopic.Reservations, false)]
    [InlineData("list", LiveTopic.Reservations, true)]
    [InlineData("list", LiveTopic.Transfers, true)]
    [InlineData("list", LiveTopic.Transfers, false)]
    public async Task The_depots_pages_follow_the_order(string page, LiveTopic topic, bool own)
    {
        await using var place = new Place([TransferPermissions.View, PickListPermissions.View]);
        await (page == "transfer" ? place.OpenTransferAsync() : place.ShowAsync<PickListDetailPage>(new() { [nameof(PickListDetailPage.Id)] = List }));
        var reads = place.Reads;

        // Another product at the shop, so that only the document tells whose it is.
        place.Live.Send(new LiveSignal(topic, [Guid.NewGuid()], [], [Shop], own ? topic == LiveTopic.Reservations ? Order : Transfer : Guid.NewGuid()));
        if (own)
        {
            await place.UntilAsync(() => place.Reads > reads);
            return;
        }

        await Task.Delay(LiveQuiet, TestContext.Current.CancellationToken);
        Assert.Equal(reads, place.Reads);
    }

    /// <summary>Longer than a page waits before it reads after a signal.</summary>
    private static readonly TimeSpan LiveQuiet = TimeSpan.FromMilliseconds(1500);

    /// <summary>The shop and the depot: an order that waits for two products, a transfer that fetches for it and its pick list, as their pages ask for them.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent root;
        private HtmlRootComponent windows;

        public Place(params string[] permissions)
        {
            Now = Before = new OrderDetail(
                new OrderListItem(Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Shop, "MGZ", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, true, 2, null)
                {
                    Version = [7], WaitingCount = 2,
                },
                [
                    new OrderLine(Bearing, "RLM-1", "6205", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 5, Waiting = 5 },
                    new OrderLine(Belt, "KYS-1", "SPB 2000", Guid.NewGuid(), "Adet", 0, 0, 0, 0, null, null) { Quantity = 2, Waiting = 2 },
                ]);
            Screen = ComponentRenderer.CreateFor(permissions.Length > 0 ? permissions : Seller, services =>
            {
                services.AddSingleton<NavigationManager>(navigation);
                services.AddSingleton<ILiveTransport>(Live);
                services.AddSupplyValueFromQueryProvider();
                services.AddSingleton(Fake.Of<IOrdersClient>(OrdersAsync));
                services.AddSingleton(Fake.Of<ITransfersClient>(TransfersAsync));
                services.AddSingleton(Fake.Of<IPickingClient>((name, _) => Task.FromResult<object>(name switch
                {
                    nameof(IPickingClient.GetAsync) => Read(new PickListDetail(Picking, [], CanPick: false)),
                    nameof(IPickingClient.ListAsync) => ApiResult<PickListPage>.Success(new PickListPage(1, [Picking])),
                    nameof(IPickingClient.ListLinesAsync) => ApiResult<PickListLinePage>.Success(new PickListLinePage(1,
                    [
                        new PickListLineRow(List, "TL-000003", Depot, "DEPO", true, null, default, "TR-000007", "→ MGZ", Bearing, "RLM-1", "6205", "Kutulu", "AA01", 3, 0, 3)
                        {
                            SourceDocument = Picking.SourceDocument, Order = Named, Priority = Picking.Priority,
                        },
                    ])),
                    _ => throw new NotSupportedException(name),
                })));
                services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                    ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success(Seen)
                    : name == nameof(IInventoryClient.GetStorageConditionsAsync) ? ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([])
                    : throw new NotSupportedException(name))));
                services.AddSingleton(Fake.Of<IStockClient>((name, args) => Task.FromResult<object>(name == nameof(IStockClient.GetProductStockAsync)
                    ? StockOf((Guid)args[0]!)
                    : throw new NotSupportedException(name))));
                services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success(
                    [new(Depot, "DEPO", "Depo", BranchType.Warehouse, [], false), new(Shop, "MGZ", "Mağaza", BranchType.Store, [], false)]))));
                services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPutawayClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                    ? ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."])
                    : throw new NotSupportedException(name))));
                services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            });
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>The order as the server has it.</summary>
        public OrderDetail Now { get; set; }

        /// <summary>The order as the first test step found it.</summary>
        public OrderDetail Before { get; }

        /// <summary>The locations the user sees.</summary>
        public IReadOnlyList<BinBranchSummary> Seen { get; set; } =
            [new(Shop, "MGZ", "Mağaza", true, 1, 1), new(Depot, "DEPO", "Depo", false, 1, 1)];

        /// <summary>What each location has free of a product.</summary>
        public Dictionary<(Guid Branch, Guid Product), decimal> Free { get; init; } = new() { [(Depot, Bearing)] = 9, [(Depot, Belt)] = 9 };

        public bool StockReads { get; init; } = true;

        /// <summary>The order the transfer and its list fetch for; null for a transfer of its own.</summary>
        public TransferOrder? Named { get; set; } = OrderFetchScreenTests.Named();

        public TransferStatus Status { get; init; } = TransferStatus.Preparing;

        /// <summary>What the transfer still has set aside.</summary>
        public decimal Left { get; init; }

        /// <summary>What a write is answered with instead of being written.</summary>
        public ApiResult? Answer { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        public List<object> Sent { get; } = [];

        public int OrderReads { get; private set; }

        /// <summary>How often a transfer or a pick list was read.</summary>
        public int Reads { get; private set; }

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public MudSelect<Guid?> Source => Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Nereden");

        private PickListItem Picking => new(
            List, "TL-000003", Depot, "DEPO", new DocumentRef(DocumentKind.Transfer, Transfer), "TR-000007", "→ MGZ", null, Named?.Priority ?? OrderPriority.Normal, default, "Ayşe",
            true, null, null, null, 1, 3, 0, 3, null)
        {
            Order = Named, TargetBranchId = Shop,
        };

        private TransferDetail Shipment
        {
            get
            {
                var (outgoing, sent) = Status == TransferStatus.Preparing ? (3m, 0m) : (0m, 3m);
                return new TransferDetail(
                    new TransferItem(Transfer, "TR-000007", Depot, "DEPO", Shop, "MGZ", Status, null, default, "Ayşe", null, null, 1) { Order = Named },
                    [new TransferLineInfo(Bearing, "RLM-1", "6205", Guid.NewGuid(), "Adet", 5, outgoing, sent, 0, sent) { Allocated = Left }], null, null, null)
                {
                    Goods = [new TransferGoods(Bearing, "RLM-1", "6205", "Adet", false, Guid.Empty, "Kutulu", outgoing, sent, 0, sent)],
                    CanSend = true, CanPick = true, CanReceive = true,
                };
            }
        }

        public async Task ShowAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            root = await Screen.ShowAsync<T>(parameters ?? []);
        }

        public Task OpenOrderAsync() => ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = Order });

        public Task OpenTransferAsync() => ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Transfer });

        /// <summary>Presses a button that opens a window; the button is done only when the window closes, so it is not waited for.</summary>
        public async Task WindowAsync(string button)
        {
            _ = Screen.ClickAsync(button);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 1);
        }

        public Task ClosedAsync() => UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 0);

        /// <summary>The window's own button, drawn after the page's of the same name.</summary>
        public Task ConfirmAsync(string text)
        {
            _ = Screen.ClickAsync(text, first: false);
            return Task.Delay(50, TestContext.Current.CancellationToken);
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task<string> WindowHtmlAsync() => Screen.HtmlAsync(windows);

        public string Squeezed(string html) => string.Concat(html.Where(c => !char.IsWhiteSpace(c)));

        /// <summary>What stands in the window's boxes.</summary>
        public IReadOnlyList<decimal?> Typed() => [.. Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Value))];

        /// <summary>Somebody changed the document; waits until the page has read it again.</summary>
        public async Task SignalAsync(LiveTopic topic, Guid document, Guid? product = null)
        {
            var (orders, others) = (OrderReads, Reads);
            Live.Send(new LiveSignal(topic, [product ?? Bearing], [], [Shop, Depot], document));
            await UntilAsync(() => OrderReads + Reads > orders + others);
        }

        public async Task UntilAsync(Func<bool> seen)
        {
            for (var i = 0; i < 100 && !await SeenAsync(); i++)
            {
                await Task.Delay(50);
            }

            Assert.True(await SeenAsync(), "The screen did not follow.");

            async Task<bool> SeenAsync()
            {
                var now = false;
                await Screen.RunAsync(() =>
                {
                    now = seen();
                    return Task.CompletedTask;
                });
                return now;
            }
        }

        private ApiResult<ProductStockDetail> StockOf(Guid product) => !StockReads
            ? ApiResult<ProductStockDetail>.Failed(["Stok okunamadı."])
            : ApiResult<ProductStockDetail>.Success(new ProductStockDetail(
                product, new ProductStockLevels(product, [.. Free.Where(f => f.Key.Product == product).Select(f => new BranchStockLevels(f.Key.Branch, f.Value, 0, 0, 0, 0, 0, []))]), []));

        private ApiResult<T> Read<T>(T value)
        {
            Reads++;
            return ApiResult<T>.Success(value);
        }

        private async Task<object> OrdersAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(IOrdersClient.GetAsync):
                    OrderReads++;
                    return ApiResult<OrderDetail>.Success(Now);
                case nameof(IOrdersClient.ListAsync):
                    OrderReads++;
                    return ApiResult<OrderList>.Success(new OrderList(1, [Now.Header]));
                case nameof(IOrdersClient.GetSummaryAsync):
                    return ApiResult<OrderSummary>.Success(new OrderSummary(1, 0, 0, 0, 0, 0));
                case nameof(IOrdersClient.FetchAsync) or nameof(IOrdersClient.WithdrawFetchAsync):
                    Assert.Equal(Order, args[0]);
                    Sent.Add(args[^1]!);
                    await Gate;
                    if (Answer is { } refused)
                    {
                        return ApiResult<OrderOperationResult>.Failed(refused);
                    }

                    Now = Now with { Fetches = [Request(name == nameof(IOrdersClient.FetchAsync) ? TransferStatus.Preparing : TransferStatus.Cancelled)] };
                    return ApiResult<OrderOperationResult>.Success(new OrderOperationResult(Now, null) { TransferId = Transfer });
                default:
                    throw new NotSupportedException(name);
            }
        }

        private Task<object> TransfersAsync(string name, object?[] args) => Task.FromResult<object>(name switch
        {
            nameof(ITransfersClient.GetAsync) => Read(Shipment),
            nameof(ITransfersClient.ListAsync) => ApiResult<TransferPage>.Success(new TransferPage(1, [Shipment.Header])),
            nameof(ITransfersClient.ListOutgoingAsync) => ApiResult<OutgoingTransferPage>.Success(new OutgoingTransferPage(1,
                [new OutgoingTransfer(Transfer, "TR-000007", Depot, "DEPO", Shop, "MGZ", 3, []) { Order = Named }])),
            nameof(ITransfersClient.ReceiveAsync) => ApiResult<TransferOperationResult>.Success(new TransferOperationResult(
                Shipment, new StockOperationResult(Guid.NewGuid(), false, [])) { ForOrder = Named is null ? [] : [new OrderQuantity(Bearing, 3)] }),
            _ => throw new NotSupportedException(name),
        });

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
