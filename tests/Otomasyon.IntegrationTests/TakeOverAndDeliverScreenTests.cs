using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Orders;
using Otomasyon.Web.Ui.Pages.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Teslim al ve teslim et" on the order's page (T2-08, K12): one press writes the receipt and then the delivery of what of it went
/// to the order. Whatever goes wrong after the receipt, it is not written twice and the user knows where the goods lie.
/// </summary>
public sealed class TakeOverAndDeliverScreenTests
{
    private const string Both = "Teslim al ve teslim et";
    private const string Waits = "Mal teslim alındı; siparişin Gidecekler'inde teslimi bekliyor.";
    private const string MaybeGiven = "Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın.";
    private const string NothingWaits = "Mal teslim alındı; siparişin teslim bekleyen malı kalmadı. Vermeden önce siparişin teslim fişlerine bakın.";

    private static readonly Guid Shop = Guid.NewGuid();
    private static readonly Guid Order = Guid.NewGuid();
    private static readonly Guid First = Guid.NewGuid();
    private static readonly Guid Second = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Belt = Guid.NewGuid();
    private static readonly Guid Condition = Guid.NewGuid();
    private static readonly string[] All = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver, TransferPermissions.View, TransferPermissions.Receive];

    private static ApiResult Unanswered => new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    private static ApiResult Refused(string text) => new() { Errors = [text] };

    /// <summary>Only for who may do both at the shop, of an open order that has goods on the way; with two vehicles the user names one.</summary>
    [Theory]
    [InlineData("", true)]
    [InlineData(InventoryPermissions.ReservationsDeliver, false)]
    [InlineData(TransferPermissions.Receive, false)]
    [InlineData(TransferPermissions.View, false)]
    [InlineData("shop", false)]
    [InlineData("preparing", false)]
    [InlineData("nothing", false)]
    [InlineData("closed", false)]
    public async Task Is_offered_to_who_may_do_both_while_goods_are_on_the_way(string without, bool offered)
    {
        await using var place = new Place([.. All.Where(p => p != without)])
        {
            WorksAtShop = without != "shop",
            Fetches = [Fetch(First, without == "preparing" ? TransferStatus.Preparing : TransferStatus.OnTheWay, without == "nothing" ? 0 : 3)],
            IsOpen = without != "closed",
        };
        await place.ShowAsync();

        Assert.Equal(offered ? 1 : 0, place.Screen.Buttons(Both).Count);
    }

    [Fact]
    public async Task Of_two_vehicles_the_user_names_one()
    {
        await using var place = new Place(All) { Fetches = [Fetch(First, TransferStatus.OnTheWay, 3), Fetch(Second, TransferStatus.OnTheWay, 3)] };
        await place.ShowAsync();
        Assert.Empty(place.Screen.Buttons(Both));

        await place.OpenAsync($"{Both}: {CodeOf(Second)}");
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(Second, Assert.Single(place.Received).Transfer);
    }

    /// <summary>F-4: filled in with what was sent, one press writes both; the delivery is exactly what went to the order.</summary>
    [Theory]
    [InlineData("3", 3, 3, "Teslim alındı ve teslim edildi.")]
    [InlineData("2", 2, 2, "Teslim alındı ve teslim edildi.")]
    [InlineData("3", 3, 1, "Müşteriye 1 Adet 6205 verin; 2 Adet Gelenler'de.")]
    public async Task One_press_takes_over_and_gives_what_is_the_orders(string typed, int came, int forOrder, string said)
    {
        await using var place = new Place(All) { ForOrder = forOrder };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        Assert.Equal(3m, place.Screen.Parts<QuantityField>().Single().Quantity);
        await place.Screen.TypeAsync("Gelen", typed);
        await place.Screen.TypeAsync("Teslim alan", "Mehmet Usta");
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(new TransferGoodsLine(Bearing, Condition, came), Assert.Single(Assert.Single(place.Received).Request.Lines!));
        var delivery = Assert.Single(place.Delivered);
        Assert.Equal(new DeliverLine(Bearing, forOrder), Assert.Single(delivery.Lines!));
        Assert.Equal("Mehmet Usta", delivery.ReceivedBy);
        Assert.NotEqual(place.Received[0].Request.IdempotencyKey, delivery.IdempotencyKey);
        Assert.Equal(["receive", "deliver"], place.Calls);
        Assert.Equal(said, Assert.Single(place.Said));
        Assert.Equal(came != forOrder, place.StaysUntilClosed);
        Assert.Empty(place.Screen.Parts<MudDialogContainer>());
    }

    /// <summary>Several products: what is given and what stays are named each.</summary>
    [Fact]
    public async Task What_is_given_and_what_stays_are_told_apart()
    {
        await using var place = new Place(All) { ForOrder = 1, Ready = 2 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal("Müşteriye 3 Adet 6205, 2 Adet SPB 2000 verin; 2 Adet 6205 Gelenler'de.", Assert.Single(place.Said));
    }

    /// <summary>Where the goods will lie is said of the order as it is now: cancelled meanwhile, all of them are the shop's.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_of_a_cancelled_order_are_said_to_go_to_Gelenler(bool before)
    {
        const string waited = "siparişin (MS-000042) beklediği kadarı MGZ lokasyonunun Gidecekler'ine";
        const string cancelled = "sipariş (MS-000042) iptal edildi, gelen malın hepsi MGZ lokasyonunun Gelenler'ine girer.";
        await using var place = new Place(All) { OrderIsCancelled = before };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        Assert.Contains(before ? cancelled : waited, await place.WindowsAsync(), StringComparison.Ordinal);

        place.OrderIsCancelled = true;
        place.Live.Send(new LiveSignal(LiveTopic.Transfers, [], [], [Shop], First));

        for (var i = 0; i < 100 && !(await place.WindowsAsync()).Contains(cancelled, StringComparison.Ordinal); i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Contains(cancelled, await place.WindowsAsync(), StringComparison.Ordinal);
    }

    /// <summary>Goods that lay ready before are said, and go along only when the user says so.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_that_were_ready_go_along_only_when_asked(bool along)
    {
        await using var place = new Place(All) { Ready = 2 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        Assert.Contains("Siparişin başka hazır malı da var: 2 Adet 6205, 2 Adet SPB 2000.", await place.WindowsAsync(), StringComparison.Ordinal);
        if (along)
        {
            await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        }

        await place.Screen.ClickAsync(Both, first: false);

        Assert.Equal(along ? [new DeliverLine(Bearing, 5), new DeliverLine(Belt, 2)] : [new DeliverLine(Bearing, 3)], Assert.Single(place.Delivered).Lines!);
    }

    /// <summary>A refused receipt writes nothing and gives nothing; put right, it goes as a new one.</summary>
    [Fact]
    public async Task A_refused_receipt_gives_nothing()
    {
        await using var place = new Place(All) { ReceiveAnswer = Refused("Yolda bu kadar yok.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.Empty(place.Delivered);
        Assert.Contains("Yolda bu kadar yok.", await place.WindowsAsync(), StringComparison.Ordinal);

        place.ReceiveAnswer = null;
        await place.Screen.ClickAsync(Both, first: false);
        Assert.NotEqual(place.Received[0].Request.IdempotencyKey, place.Received[1].Request.IdempotencyKey);
        Assert.Single(place.Delivered);
    }

    [Fact]
    public async Task A_lost_receipt_goes_again_as_it_was_and_the_delivery_follows()
    {
        await using var place = new Place(All) { ReceiveAnswer = Unanswered };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.True(place.Screen.Parts<QuantityField>().Single().Disabled);
        Assert.Empty(place.Delivered);

        place.ReceiveAnswer = null;
        await place.Screen.ClickAsync("Yeniden gönder");

        Assert.Same(place.Received[0].Request, place.Received[1].Request);
        Assert.Single(place.Delivered);
    }

    /// <summary>The goods are the shop's by then: the window says so and where they wait, and only the delivery goes again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_goes_wrong_after_the_receipt_does_not_write_it_again(bool lost)
    {
        await using var place = new Place(All) { DeliverAnswer = lost ? Unanswered : Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);

        var said = await place.WindowsAsync();
        Assert.Contains("Mal teslim alındı ve siparişin Gidecekler'inde bekliyor.", said, StringComparison.Ordinal);
        Assert.Contains(lost ? "Müşteriye teslimin yanıtı gelmedi." : "Müşteriye teslim yazılmadı.", said, StringComparison.Ordinal);
        Assert.Contains("Teslim edilecek: <b>3 Adet 6205</b>", said, StringComparison.Ordinal);
        Assert.Empty(place.Screen.Parts<QuantityField>());

        await place.Screen.ClickAsync(lost ? "Yeniden gönder" : "Teslim et", first: false);
        place.DeliverAnswer = null;
        await place.Screen.ClickAsync(lost ? "Yeniden gönder" : "Teslim et", first: false);

        Assert.Single(place.Received);
        Assert.Equal(3, place.Delivered.Count);
        Assert.Equal(lost ? 1 : 3, place.Delivered.Select(d => d.IdempotencyKey).Distinct().Count());
        Assert.All(place.Delivered, d => Assert.Equal([new DeliverLine(Bearing, 3)], d.Lines!));
        Assert.Equal("Teslim alındı ve teslim edildi.", Assert.Single(place.Said));
    }

    /// <summary>Closed instead, the page says where the goods wait; its "Teslim et" gives them.</summary>
    [Fact]
    public async Task Closed_after_the_receipt_the_page_says_where_the_goods_wait()
    {
        await using var place = new Place(All) { DeliverAnswer = Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);

        // A colleague gave as much of it meanwhile: this delivery was refused all the same.
        place.Given = 3;
        await place.Screen.ClickAsync("Kapat");

        await place.UntilAsync(() => place.Said.Count > 0 && place.Screen.Buttons("Teslim et").Count > 0);
        Assert.Equal(Waits, Assert.Single(place.Said));
    }

    /// <summary>The answer of the delivery was lost and the window closed: nobody knows yet, so the page says to look at the slips, whatever the order shows or if it cannot be read.</summary>
    [Theory]
    [InlineData(3, true)]
    [InlineData(0, true)]
    [InlineData(0, false)]
    public async Task Closed_on_a_lost_delivery_the_page_says_to_look_first(int given, bool readable)
    {
        await using var place = new Place(All) { DeliverAnswer = Unanswered, Ready = 2 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        (place.Given, place.IsReadable) = (given, readable);
        var reads = place.OrderReads;
        await place.Screen.ClickAsync("Kapat");

        await place.UntilAsync(() => place.OrderReads > reads && place.Said.Count > 0);
        Assert.Equal(MaybeGiven, Assert.Single(place.Said));
    }

    /// <summary>A colleague gave some of it: the refused window offers what still lies ready, and nothing when nothing does.</summary>
    [Theory]
    [InlineData(2, false)]
    [InlineData(0, false)]
    [InlineData(3, true)]
    public async Task After_a_refusal_only_what_lies_ready_is_offered(int left, bool closed)
    {
        await using var place = new Place(All) { DeliverAnswer = Refused("Gidecekler'de bu kadar yok.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        place.Taken = left;
        place.IsOpen = !closed;
        await place.Screen.ClickAsync(Both, first: false);

        var said = await place.WindowsAsync();
        Assert.Contains("Gidecekler'de bu kadar yok.", said, StringComparison.Ordinal);
        if (left == 0 || closed)
        {
            Assert.Contains(NothingWaits, said, StringComparison.Ordinal);
            Assert.DoesNotContain("Teslim edilecek", said, StringComparison.Ordinal);
            Assert.DoesNotContain("Gidecekler'inde bekliyor", said, StringComparison.Ordinal);
            Assert.Empty(place.Screen.Buttons("Teslim et"));
            await place.Screen.ClickAsync("Kapat");
            await place.UntilAsync(() => place.Said.Count > 0);
            Assert.Equal(NothingWaits, Assert.Single(place.Said));
            return;
        }

        Assert.Contains("Teslim edilecek: <b>2 Adet 6205</b>", said, StringComparison.Ordinal);
        place.DeliverAnswer = null;
        await place.Screen.ClickAsync("Teslim et", first: false);
        Assert.Equal([new DeliverLine(Bearing, 2)], place.Delivered[1].Lines!);
        Assert.NotEqual(place.Delivered[0].IdempotencyKey, place.Delivered[1].IdempotencyKey);
    }

    /// <summary>
    /// Of the vehicle's three some were given meanwhile. What lay ready before is not offered in their place unless the user said it
    /// goes along; when that is all there is, the window says so instead of "nothing left".
    /// </summary>
    [Theory]
    [InlineData(false, 1, "1 Adet 6205")]
    [InlineData(false, 0, null)]
    [InlineData(false, -1, null)]
    [InlineData(true, 0, "2 Adet 6205")]
    public async Task After_a_refusal_goods_that_were_ready_before_do_not_stand_in(bool along, int left, string? offered)
    {
        await using var place = new Place(All) { Ready = 2, DeliverAnswer = Refused("Gidecekler'de bu kadar yok.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(along));
        place.Taken = left;
        await place.Screen.ClickAsync(Both, first: false);

        var said = await place.WindowsAsync();
        if (offered is not null)
        {
            Assert.Contains($"Teslim edilecek: <b>{offered}</b>", said, StringComparison.Ordinal);
            Assert.Equal(along ? 2 : 1, said.Split("Teslim edilecek").Length - 1);
            return;
        }

        var lies = $"Bu araçla gelen mal bu arada verilmiş olabilir; siparişin Gidecekler'inde {2 + left} Adet 6205, 2 Adet SPB 2000 var. Vermeden önce siparişin teslim fişlerine bakın.";
        Assert.Contains(lies, said, StringComparison.Ordinal);
        Assert.DoesNotContain("Teslim edilecek", said, StringComparison.Ordinal);
        Assert.DoesNotContain("malı kalmadı", said, StringComparison.Ordinal);
        Assert.DoesNotContain("Teslim et<", said, StringComparison.Ordinal); // the page has its own, for what lies ready
        await place.Screen.ClickAsync("Kapat");
        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal(lies, Assert.Single(place.Said));
    }

    /// <summary>The order took two of the three: the third is named too, in the window and after it, whatever became of the delivery.</summary>
    [Theory]
    [InlineData(true, 2, MaybeGiven)]
    [InlineData(false, 2, Waits)]
    [InlineData(false, 0, NothingWaits)]
    public async Task What_went_to_Gelenler_is_said_of_a_failed_delivery(bool lost, int left, string said)
    {
        await using var place = new Place(All) { ForOrder = 2, Taken = left, DeliverAnswer = lost ? Unanswered : Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.Contains(" 1 Adet Gelenler'de.", await place.WindowsAsync(), StringComparison.Ordinal);

        await place.Screen.ClickAsync("Kapat");
        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal($"{said} 1 Adet Gelenler'de.", Assert.Single(place.Said));
    }

    /// <summary>The order took nothing of the vehicle and only what lay ready goes to the customer: what came is in Gelenler and nowhere else.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_the_order_did_not_take_are_not_said_to_wait(bool lost)
    {
        const string inIncoming = "Mal teslim alındı; siparişe gereken bir şey kalmadığı için Gelenler'de.";
        await using var place = new Place(All) { ForOrder = 0, Ready = 2, DeliverAnswer = lost ? Unanswered : Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        await place.Screen.ClickAsync(Both, first: false);

        var window = await place.WindowsAsync();
        Assert.Contains(inIncoming, window, StringComparison.Ordinal);
        Assert.DoesNotContain("Gidecekler", window, StringComparison.Ordinal);
        await place.Screen.ClickAsync("Kapat");
        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal(lost ? $"{MaybeGiven} 3 Adet Gelenler'de." : inIncoming, Assert.Single(place.Said));
    }

    /// <summary>A refusal names the line it was about as it was sent, though the window offers fewer lines by then.</summary>
    [Fact]
    public async Task A_refused_line_is_named_as_it_was_sent()
    {
        await using var place = new Place(All)
        {
            Ready = 2, Taken = -2, DeliverAnswer = new() { Errors = ["Bu kadar yok."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[1].quantity"] = ["Bu kadar yok."] } },
        };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        await place.Screen.ClickAsync(Both, first: false);

        var said = await place.WindowsAsync();
        Assert.Equal(["2 Adet SPB 2000"], said.Split("Teslim edilecek: <b>").Skip(1).Select(s => s[..s.IndexOf('<', StringComparison.Ordinal)]));
        Assert.Contains("SPB 2000: Bu kadar yok.", said, StringComparison.Ordinal);
    }

    /// <summary>The offer shrinks and grows with what lies ready, up to what the press was to give; the last message names what was given then.</summary>
    [Fact]
    public async Task The_offer_follows_what_lies_ready()
    {
        await using var place = new Place(All) { ForOrder = 2, Taken = 1, DeliverAnswer = Refused("Gidecekler'de bu kadar yok.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);
        Assert.Contains("Teslim edilecek: <b>1 Adet 6205</b>", await place.WindowsAsync(), StringComparison.Ordinal);
        place.Taken = 5;
        await place.Screen.ClickAsync("Teslim et", first: false);
        Assert.Contains("Teslim edilecek: <b>2 Adet 6205</b>", await place.WindowsAsync(), StringComparison.Ordinal);
        place.Taken = 1;
        await place.Screen.ClickAsync("Teslim et", first: false);
        place.DeliverAnswer = null;
        await place.Screen.ClickAsync("Teslim et", first: false);

        Assert.Equal([2m, 1m, 2m, 1m], place.Delivered.Select(d => d.Lines!.Single().Quantity));
        Assert.Equal("Müşteriye 1 Adet 6205 verin; 1 Adet Gelenler'de.", Assert.Single(place.Said));
    }

    /// <summary>The order could not be read after the refusal: the window keeps what it offered.</summary>
    [Fact]
    public async Task After_a_refusal_an_unreadable_order_changes_nothing()
    {
        await using var place = new Place(All) { DeliverAnswer = Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        place.IsReadable = false;
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Contains("Teslim edilecek: <b>3 Adet 6205</b>", await place.WindowsAsync(), StringComparison.Ordinal);
    }

    /// <summary>Left during the delivery: the user hears of its fate and of the goods, which are the shop's by now.</summary>
    [Theory]
    [InlineData("refused", "MS-000042 · Mal teslim alındı; siparişin Gidecekler'inde teslimi bekliyor. Müşteriye teslim yazılmadı: Sipariş değişti.")]
    [InlineData("lost", "MS-000042 · Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın; verilmediyse mal siparişin Gidecekler'inde bekliyor.")]
    [InlineData("lost before", "MS-000042 · Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın; verilmediyse mal siparişin Gidecekler'inde bekliyor.")]
    [InlineData("written", null)]
    public async Task Left_during_the_delivery_the_goods_are_named_too(string answer, string? said)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var place = new Place(All)
        {
            DeliverGate = answer == "lost before" ? Task.CompletedTask : gate.Task,
            DeliverAnswer = answer == "written" ? null : answer == "refused" ? Refused("Sipariş değişti.") : Unanswered,
        };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        var pressed = place.Screen.ClickAsync(Both, first: false);
        await place.UntilAsync(() => place.Delivered.Count == 1);
        if (answer == "lost before")
        {
            await pressed;
        }

        await place.Screen.LeaveAsync<OrderDetailPage>();
        await place.Screen.LeaveAsync<MudDialogProvider>();
        var reads = place.OrderReads;
        gate.SetResult();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(said is null ? [] : [said], place.Said);
        Assert.Equal(reads, place.OrderReads); // nobody is there to be offered the rest
    }

    /// <summary>The same when the order took a part of the vehicle, or nothing of it.</summary>
    [Theory]
    [InlineData(2, true, "MS-000042 · Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın; verilmediyse mal siparişin Gidecekler'inde bekliyor. 1 Adet Gelenler'de.")]
    [InlineData(2, false, "MS-000042 · Mal teslim alındı; siparişin Gidecekler'inde teslimi bekliyor. 1 Adet Gelenler'de. Müşteriye teslim yazılmadı: Sipariş değişti.")]
    [InlineData(0, true, "MS-000042 · Mal teslim alındı; müşteriye teslimin yanıtı gelmedi. Vermeden önce siparişin teslim fişlerine bakın. 3 Adet Gelenler'de.")]
    public async Task Left_during_the_delivery_the_rest_is_named_too(int forOrder, bool lost, string said)
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var place = new Place(All) { ForOrder = forOrder, Ready = 2, DeliverGate = gate.Task, DeliverAnswer = lost ? Unanswered : Refused("Sipariş değişti.") };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.RunAsync(() => place.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
        var pressed = place.Screen.ClickAsync(Both, first: false);
        await place.UntilAsync(() => place.Delivered.Count == 1);
        await place.Screen.LeaveAsync<OrderDetailPage>();
        await place.Screen.LeaveAsync<MudDialogProvider>();
        gate.SetResult();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(said, Assert.Single(place.Said));
    }

    /// <summary>The order needs nothing any more: what came is in Gelenler, and there is nothing to give.</summary>
    [Fact]
    public async Task Nothing_for_the_order_gives_nothing()
    {
        await using var place = new Place(All) { ForOrder = 0 };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Empty(place.Delivered);
        await place.UntilAsync(() => place.Said.Count > 0);
        Assert.Equal("Mal teslim alındı; siparişe gereken bir şey kalmadığı için Gelenler'de.", Assert.Single(place.Said));
    }

    [Fact]
    public async Task An_unreadable_quantity_writes_nothing()
    {
        await using var place = new Place(All) { InTwoConditions = true };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        await place.Screen.TypeAsync("Gelen", "abc", nth: 1);
        await place.Screen.ClickAsync(Both, first: false);

        Assert.Empty(place.Calls);
    }

    /// <summary>The page was left while the receipt was on its way: nobody hands the goods out any more, and the user reads where they lie.</summary>
    [Fact]
    public async Task Left_during_the_receipt_nothing_is_given()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var place = new Place(All) { Gate = gate.Task };
        await place.ShowAsync();
        await place.OpenAsync(Both);
        var pressed = place.Screen.ClickAsync(Both, first: false);
        await place.UntilAsync(() => place.Received.Count == 1);
        await place.Screen.LeaveAsync<MudDialogProvider>();
        gate.SetResult();
        await pressed.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Empty(place.Delivered);
        Assert.Equal($"{CodeOf(First)} · {Waits}", Assert.Single(place.Said));
    }

    private static string CodeOf(Guid transfer) => transfer == First ? "TR-000007" : "TR-000008";

    private static OrderFetch Fetch(Guid transfer, TransferStatus status, decimal coming) =>
        new(transfer, CodeOf(transfer), Guid.NewGuid(), "DEPO", status, default, [new OrderFetchLine(Bearing, 3, coming)]);

    private sealed class Place : IAsyncDisposable
    {
        private readonly TransferScreenTests.Navigation navigation = new();
        private HtmlRootComponent windows;

        public Place(IReadOnlyList<string> may) => Screen = ComponentRenderer.CreateFor(may, services =>
        {
            services.AddSingleton<NavigationManager>(navigation);
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton(Fake.Of<IOrdersClient>(async (name, args) =>
            {
                if (name == nameof(IOrdersClient.GetAsync))
                {
                    OrderReads++;
                    return IsReadable ? ApiResult<OrderDetail>.Success(Now) : ApiResult<OrderDetail>.Failed(["Okunamadı."]);
                }

                Assert.Equal(nameof(IOrdersClient.DeliverAsync), name);
                Calls.Add("deliver");
                Delivered.Add((DeliverOrderRequest)args[1]!);
                await DeliverGate;
                return DeliverAnswer is { } refusal ? ApiResult<OrderOperationResult>.Failed(refusal)
                    : ApiResult<OrderOperationResult>.Success(new OrderOperationResult(Now, new StockOperationResult(Guid.NewGuid(), false, [])));
            }));
            services.AddSingleton(Fake.Of<ITransfersClient>(async (name, args) =>
            {
                if (name == nameof(ITransfersClient.GetAsync))
                {
                    return ApiResult<TransferDetail>.Success(Vehicle((Guid)args[0]!));
                }

                Assert.Equal(nameof(ITransfersClient.ReceiveAsync), name);
                Calls.Add("receive");
                Received.Add(((Guid)args[0]!, (ReceiveTransferRequest)args[1]!));
                await Gate;
                Taken ??= ReceiveAnswer is null ? ForOrder : null;
                return ReceiveAnswer is { } refusal ? ApiResult<TransferOperationResult>.Failed(refusal)
                    : ApiResult<TransferOperationResult>.Success(new TransferOperationResult(Vehicle((Guid)args[0]!), new StockOperationResult(Guid.NewGuid(), false, []))
                    {
                        ForOrder = ForOrder > 0 ? [new OrderQuantity(Bearing, ForOrder)] : [],
                    });
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>((_, _) => Task.FromResult<object>(
                ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Shop, "MGZ", "Mağaza", WorksAtShop, 1, 1)]))));
            services.AddSingleton(Fake.Of<IPickingClient>((name, _) => throw new NotSupportedException(name)));
        });

        public ComponentRenderer Screen { get; }

        public bool WorksAtShop { get; init; } = true;

        public FakeLiveTransport Live { get; } = new();

        public bool IsOpen { get; set; } = true;

        public bool OrderIsCancelled { get; set; }

        /// <summary>What of the vehicle's bearings lies ready for the order; its share of the receipt, unless a colleague was faster.</summary>
        public decimal? Taken { get; set; }

        public bool IsReadable { get; set; } = true;

        public int OrderReads { get; private set; }

        /// <summary>The bearing comes boxed and unboxed, so in two rows.</summary>
        public bool InTwoConditions { get; init; }

        public IReadOnlyList<OrderFetch> Fetches { get; init; } = [Fetch(First, TransferStatus.OnTheWay, 3)];

        /// <summary>What of the receipt goes to the order.</summary>
        public decimal ForOrder { get; init; } = 3;

        /// <summary>What lies in the order's Gidecekler of each product.</summary>
        public decimal Ready { get; set; }

        /// <summary>What of the bearing the order says was given.</summary>
        public decimal Given { get; set; }

        public ApiResult? ReceiveAnswer { get; set; }

        public ApiResult? DeliverAnswer { get; set; }

        public Task Gate { get; init; } = Task.CompletedTask;

        public Task DeliverGate { get; init; } = Task.CompletedTask;

        /// <summary>The one message is there until the user closes it. MudBlazor shows a message's options to its own code only.</summary>
        public bool StaysUntilClosed
        {
            get
            {
                const System.Reflection.BindingFlags any = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                object shown = Screen.Service<ISnackbar>().ShownSnackbars.Single();
                var state = shown.GetType().GetProperty("State", any)!.GetValue(shown)!;
                var options = (SnackbarOptions)state.GetType().GetProperty("Options", any)!.GetValue(state)!;
                return options.RequireInteraction == true;
            }
        }

        public List<string> Calls { get; } = [];

        public List<(Guid Transfer, ReceiveTransferRequest Request)> Received { get; } = [];

        public List<DeliverOrderRequest> Delivered { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private OrderDetail Now => new(
            new OrderListItem(Order, "MS-000042", CustomerOrderType.Order, DocumentKind.CustomerOrder, Shop, "MGZ", Guid.NewGuid(), "C-1", "Çelik Makina", default, null, false, IsOpen, 2, null)
            {
                Version = [7],
            },
            [Line(Bearing, "RLM-1", "6205"), Line(Belt, "KYS-1", "SPB 2000")])
        {
            Fetches = Fetches,
        };

        private OrderLine Line(Guid product, string code, string name) =>
            new(product, code, name, Guid.NewGuid(), "Adet", 0, product == Bearing ? Given : 0, 0, ReadyOf(product), null, null) { Quantity = 5, InOutgoing = ReadyOf(product), Coming = product == Bearing ? 3 : 0 };

        private decimal ReadyOf(Guid product) => Ready + (product == Bearing && Calls.Contains("receive") ? Taken ?? 0 : 0);

        private TransferDetail Vehicle(Guid id) => new(
            new TransferItem(id, CodeOf(id), Guid.NewGuid(), "DEPO", Shop, "MGZ", TransferStatus.OnTheWay, null, default, "Ayşe", null, null, 1) { Order = new TransferOrder(Order, "MS-000042", OrderPriority.Urgent, OrderIsCancelled) { CanOpen = true, IsClosed = OrderIsCancelled } },
            [new TransferLineInfo(Bearing, "RLM-1", "6205", Guid.NewGuid(), "Adet", 3, 0, 3, 0, 3)], null, null, null)
        {
            Goods = [new TransferGoods(Bearing, "RLM-1", "6205", "Adet", false, Condition, "Kutulu", 0, 3, 0, 3),
                .. InTwoConditions ? [new TransferGoods(Bearing, "RLM-1", "6205", "Adet", false, Guid.NewGuid(), "Kutusuz", 0, 3, 0, 3)] : Array.Empty<TransferGoods>()],
            CanReceive = true,
        };

        public async Task ShowAsync()
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            await Screen.ShowAsync<OrderDetailPage>(new() { [nameof(OrderDetailPage.Id)] = Order });
        }

        /// <summary>Opens the window; the button is done only when it closes, so it is not waited for.</summary>
        public async Task OpenAsync(string button)
        {
            _ = Screen.ClickAsync(button);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 1);
        }

        public Task<string> WindowsAsync() => Screen.HtmlAsync(windows);

        public async Task UntilAsync(Func<bool> done)
        {
            for (var i = 0; i < 100 && !done(); i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.True(done());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
