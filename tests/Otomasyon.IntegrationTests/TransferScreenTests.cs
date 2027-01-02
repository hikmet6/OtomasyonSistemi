using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pages.Deliveries;
using Otomasyon.Web.Ui.Pages.Transfers;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The transfer screens as they are used (T2-06, K9-K13b): which steps are offered to whom, what a window sends, and that a
/// step whose answer was lost is sent again as it was confirmed, or ends as done when the transfer shows it, whichever came
/// first. The pages are drawn whole; their clients answer from here.
/// </summary>
public sealed class TransferScreenTests
{
    private static readonly Guid Source = Guid.NewGuid();
    private static readonly Guid Target = Guid.NewGuid();
    private static readonly Guid Bearing = Guid.NewGuid();
    private static readonly Guid Grease = Guid.NewGuid();
    private static readonly Guid Boxed = Guid.NewGuid();
    private static readonly Guid Open = Guid.NewGuid();
    private static readonly BinInfo Shelf = new(Guid.NewGuid(), Source, "DEPO", BinKind.Shelf, "AA01", null, true, true);

    private static IncomingItem InIncoming(Guid product, decimal quantity) => new(product, "RLM-1", "6205", Guid.NewGuid(), "Adet", Boxed, "Kutulu", quantity, 0, quantity, null, null);

    private static readonly string[] Steps = ["Toplama listesi aç", "Rafa geri al", "Araç çıktı", "Transferi iptal et", "Teslim al", "Gönderende kalmış", "Kayıp yaz",
        "Fazla mal bildir", "Sevke ekle", "Reddet"];

    /// <summary>A transfer of ten bearings and four tins; seven bearings (two of them opened) are picked.</summary>
    private static TransferDetail Picked() => Of(TransferStatus.Preparing, outgoing: 1, sent: 0, received: 0);

    private static readonly Guid Batch = Guid.NewGuid();

    /// <summary>Picked goods as "Rafa geri al" lists them (T2-09).</summary>
    private static PutBackRow Lying(Guid condition, string name, decimal quantity) =>
        new(Bearing, "RLM-1", "6205", "Adet", false, quantity, Batch, new DateOnly(2026, 12, 1), condition, name, true);

    private static readonly DispatchSlipItem Slip = new(Guid.NewGuid(), "SF-000001", new DateTimeOffset(2026, 12, 28, 6, 5, 0, TimeSpan.Zero));

    /// <summary>The same goods on their way, with the vehicle's slip.</summary>
    private static TransferDetail OnTheWay() => Of(TransferStatus.OnTheWay, outgoing: 0, sent: 1, received: 0) with { Slips = [Slip] };

    private static TransferDetail Of(TransferStatus status, int outgoing, int sent, int received)
    {
        TransferGoods Goods(Guid condition, string name, decimal quantity) => new(
            Bearing, "RLM-1", "6205", "Adet", false, condition, name, quantity * outgoing, quantity * sent, quantity * received, quantity * (sent - received));
        return new TransferDetail(
            new TransferItem(Guid.NewGuid(), "TR-000007", Source, "DEPO", Target, "MAĞAZA", status, null, DateTimeOffset.UnixEpoch, "Ayşe", null, null, 2),
            [
                new TransferLineInfo(Bearing, "RLM-1", "6205", Guid.NewGuid(), "Adet", 10, 7 * outgoing, 7 * sent, 7 * received, 7 * (sent - received)),
                new TransferLineInfo(Grease, "GRS-1", "LGMT 2", Guid.NewGuid(), "Kutu", 4, 0, 0, 0, 0),
            ], null, null, null)
        {
            Goods = [Goods(Boxed, "Kutulu", 5), Goods(Open, "Açık", 2)],
            Held = outgoing == 0 ? [] : [Lying(Boxed, "Kutulu", 5), Lying(Open, "Açık", 2)],
            CanSend = true,
            CanPick = true,
            CanReceive = true,
        };
    }

    [Theory]
    [InlineData(TransferStatus.Preparing, true, true, true, "Toplama listesi aç,Rafa geri al,Araç çıktı,Transferi iptal et")]
    [InlineData(TransferStatus.Preparing, true, false, true, "Rafa geri al,Araç çıktı,Transferi iptal et")]
    [InlineData(TransferStatus.Preparing, false, true, true, "Toplama listesi aç")]
    [InlineData(TransferStatus.Preparing, false, false, true, "")]
    [InlineData(TransferStatus.OnTheWay, true, true, true, "Teslim al,Fazla mal bildir")]
    [InlineData(TransferStatus.OnTheWay, true, true, false, "")]
    [InlineData(TransferStatus.Received, true, true, true, "Fazla mal bildir")]
    [InlineData(TransferStatus.Received, true, true, false, "")]
    [InlineData(TransferStatus.Cancelled, true, true, true, "")]
    public async Task Each_side_is_offered_its_own_steps(TransferStatus status, bool sends, bool picks, bool receives, string offered)
    {
        await using var shop = new Shop();
        shop.Now = (status == TransferStatus.Preparing ? Picked() : OnTheWay()) with { CanSend = sends, CanPick = picks, CanReceive = receives };
        shop.Now = shop.Now with { Header = shop.Now.Header with { Status = status } };
        await shop.OpenAsync();

        Assert.Equal(offered.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal), Steps.Where(s => shop.Screen.Buttons(s).Count > 0).Order(StringComparer.Ordinal));
        Assert.Equal(shop.Now.Slips.Count, shop.Screen.Buttons("Sevk fişini yazdır").Count); // none before a vehicle left
    }

    /// <summary>K17: the sender decides on what is on the way, whoever takes goods over; once nothing is, there is nothing to decide.</summary>
    [Theory]
    [InlineData(TransferStatus.OnTheWay, true, false, "Gönderende kalmış,Kayıp yaz")]
    [InlineData(TransferStatus.OnTheWay, true, true, "Teslim al,Gönderende kalmış,Kayıp yaz,Fazla mal bildir")]
    [InlineData(TransferStatus.OnTheWay, false, true, "Teslim al,Fazla mal bildir")]
    [InlineData(TransferStatus.Received, true, false, "")]
    public async Task Who_may_decide_is_offered_the_decisions(TransferStatus status, bool resolves, bool receives, string offered)
    {
        await using var shop = new Shop();
        var sent = status == TransferStatus.OnTheWay ? OnTheWay() : Of(status, outgoing: 0, sent: 1, received: 1);
        shop.Now = sent with { CanResolve = resolves, CanReceive = receives };
        await shop.OpenAsync();

        Assert.Equal(offered.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal), Steps.Where(s => shop.Screen.Buttons(s).Count > 0).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Lost_goods_leave_the_stock_after_the_window_said_that_nobody_can_take_it_back()
    {
        await using var shop = new Shop { Now = OnTheWay() with { CanResolve = true } };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Kayıp yaz");
        Assert.Contains("Bu işlem geri alınamaz", await shop.WindowAsync(), StringComparison.Ordinal);
        Assert.All(shop.Screen.Parts<QuantityField>(), box => Assert.Null(box.Quantity));
        await shop.Screen.TypeAsync("Kayıp (", "2", nth: 1);
        Assert.True(shop.Screen.Button("Kayıp yaz", first: false).Disabled); // no reason yet
        await shop.Screen.TypeAsync("Gerekçe", " Yolda düşmüş ");
        await shop.ConfirmAsync("Kayıp yaz");

        var sent = Assert.IsType<LoseTransferRequest>(Assert.Single(shop.Sent));
        Assert.Equal("Yolda düşmüş", sent.Reason);
        Assert.Equal([new(Bearing, Open, 2)], sent.Lines!);
        Assert.Equal(["Mal kayıp yazıldı."], shop.Said);
    }

    [Fact]
    public async Task Goods_that_stayed_need_their_shelf_and_a_reason()
    {
        await using var shop = new Shop { Now = OnTheWay() with { CanResolve = true } };
        shop.Now = shop.Now with { Goods = [shop.Now.Goods[0]] };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Gönderende kalmış");
        Assert.Contains("Bu karar geri alınamaz", await shop.WindowAsync(), StringComparison.Ordinal);
        await shop.Screen.ClickAsync("Kalanın hepsi");
        await shop.Screen.TypeAsync("Gerekçe", "Araca binmemiş");
        Assert.True(shop.Screen.Button("Gönderende kalmış", first: false).Disabled);
        await shop.BinAsync(Shelf);
        await shop.ConfirmAsync("Gönderende kalmış");

        var sent = Assert.IsType<KeepTransferRequest>(Assert.Single(shop.Sent));
        Assert.Equal([new(Bearing, Boxed, 5, Shelf.Id)], sent.Lines!);
        Assert.Equal("Araca binmemiş", sent.Reason);
    }

    /// <summary>K17: who, when, how much and why; the sender's shelf only when the answer carries it (K15).</summary>
    [Fact]
    public async Task Hareketler_say_what_became_of_the_goods()
    {
        await using var shop = new Shop(TransferPermissions.View);
        var at = new DateTimeOffset(2026, 12, 28, 6, 5, 0, TimeSpan.Zero);
        TransferStep Step(MovementKind kind, decimal quantity, string? reason, string? slip, string? place) =>
            new(kind, at, "Ayşe", reason, slip, [new TransferStepLine("RLM-1", "6205", "Adet", "Kutulu", quantity, place)]);
        var closed = Of(TransferStatus.Received, outgoing: 0, sent: 1, received: 0);
        shop.Now = closed with
        {
            Lines = [closed.Lines[0] with { OnTheWay = 0, Kept = 4, Lost = 3 }, closed.Lines[1]],
            Steps =
            [
                Step(MovementKind.TransferLoss, 3, "Yolda düşmüş", null, null), Step(MovementKind.TransferReturn, 4, "Araca binmemiş", null, "AA01"),
                Step(MovementKind.TransferDispatch, 7, null, "SF-000001", null),
            ],
        };
        await shop.OpenAsync();
        var html = await shop.HtmlAsync();

        Assert.All(
            ["Hareketler", ">Kayıp</b>", ">Gönderende kalmış</b>", ">Araç çıktı</b>", "SF-000001", "28.12.2026 09:05 Ayşe", "3 Adet", "Gerekçe: Yolda düşmüş", " · AA01", "Gönderende kalan",
                TransferTexts.NothingArrived],
            text => Assert.Contains(text, System.Net.WebUtility.HtmlDecode(html), StringComparison.Ordinal));
        shop.Now = OnTheWay();
        await shop.OpenAsync();
        html = await shop.HtmlAsync();
        Assert.All(["Gönderende kalan", "Kayıp", TransferTexts.NothingArrived], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
    }

    /// <summary>K18: an open report waits for the sender, on a closed transfer too; one that was decided on says how, to both.</summary>
    [Theory]
    [InlineData(TransferSurplusState.Open, true, "Sevke ekle,Reddet")]
    [InlineData(TransferSurplusState.Open, false, "")]
    [InlineData(TransferSurplusState.Added, true, "")]
    [InlineData(TransferSurplusState.Rejected, true, "")]
    public async Task A_report_of_surplus_goods_stands_with_its_state(TransferSurplusState state, bool resolves, string offered)
    {
        await using var shop = new Shop();
        shop.Now = Of(TransferStatus.Received, outgoing: 0, sent: 1, received: 1) with
        {
            CanReceive = false,
            CanResolve = resolves,
            Surpluses = [Surplus(state) with { Reason = state == TransferSurplusState.Rejected ? "Bizden çıkmadı" : null, SlipCode = state == TransferSurplusState.Added ? "SF-000002" : null }],
        };
        await shop.OpenAsync();
        var html = System.Net.WebUtility.HtmlDecode(await shop.HtmlAsync());

        Assert.Equal(offered.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(StringComparer.Ordinal), Steps.Where(s => shop.Screen.Buttons(s).Count > 0).Order(StringComparer.Ordinal));
        Assert.All(["Fazla mal", "2 Kutu", "LGMT 2", "Kutuda fazlaydı", TransferTexts.SurplusState(state)], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal((state == TransferSurplusState.Rejected, state == TransferSurplusState.Added),
            (html.Contains("Gerekçe: Bizden çıkmadı", StringComparison.Ordinal), html.Contains("SF-000002", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task Surplus_goods_are_reported_by_product_and_quantity_without_the_senders_stock()
    {
        await using var shop = new Shop { Now = Of(TransferStatus.Received, outgoing: 0, sent: 1, received: 1) };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Fazla mal bildir");
        Assert.Null(Assert.Single(shop.Screen.Parts<ProductPicker>()).BranchId); // no stock is shown (K15)
        await shop.AddAsync(Grease);
        Assert.True(shop.Screen.Button("Fazla mal bildir", first: false).Disabled);
        await shop.Screen.TypeAsync("Fazla miktar", "2");
        await shop.Screen.TypeAsync("Not (isteğe bağlı)", " Kutuda fazlaydı ");
        await shop.ConfirmAsync("Fazla mal bildir");

        var sent = Assert.IsType<ReportSurplusRequest>(Assert.Single(shop.Sent));
        Assert.Equal((Grease, 2m, "Kutuda fazlaydı"), (sent.ProductId, sent.Quantity, sent.Note));
        Assert.Equal(["Fazla mal gönderene bildirildi."], shop.Said);
    }

    /// <summary>K18, T2-03: goods allocated to orders are asked about; the confirmed request is the refused one with the flag.</summary>
    [Fact]
    public async Task Surplus_goods_allocated_to_orders_leave_only_after_a_confirmation()
    {
        await using var shop = new Shop(TransferPermissions.View, TransferPermissions.Resolve, InventoryPermissions.AllocationOverride);
        shop.Now = Of(TransferStatus.Received, outgoing: 0, sent: 1, received: 1) with { CanResolve = true, Surpluses = [Surplus(TransferSurplusState.Open)] };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Sevke ekle");
        await shop.BinAsync(Shelf);
        shop.Answer = new ApiResult { Errors = ["Bu üründen 4 siparişlere tahsisli."], Orders = [new AllocatedOrder(Guid.NewGuid(), "SP-000009", 4)] };
        await shop.ConfirmAsync("Sevke ekle");
        Assert.Contains("SP-000009", await shop.WindowAsync(), StringComparison.Ordinal);

        shop.Answer = null;
        var asking = shop.Screen.ClickAsync("Tahsisi aşarak devam et");
        await shop.UntilAsync(() => shop.Screen.Buttons("Tahsisi aş").Count == 1);
        await shop.Screen.ClickAsync("Tahsisi aş");
        await asking;

        Assert.Equal([(Shelf.Id, false), (Shelf.Id, true)], shop.Sent.Cast<AddSurplusRequest>().Select(s => (s.FromBinId!.Value, s.OverrideAllocation)));
        Assert.Equal(["Mal sevke eklendi; yolda."], shop.Said);
    }

    [Fact]
    public async Task A_report_is_rejected_with_a_reason()
    {
        await using var shop = new Shop();
        shop.Now = OnTheWay() with { CanResolve = true, Surpluses = [Surplus(TransferSurplusState.Open)] };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Reddet");
        Assert.True(shop.Screen.Button("Reddet", first: false).Disabled);
        await shop.Screen.TypeAsync("Gerekçe", " Bizden çıkmadı ");
        await shop.ConfirmAsync("Reddet");

        Assert.Equal("Bizden çıkmadı", Assert.IsType<RejectSurplusRequest>(Assert.Single(shop.Sent)).Reason);
    }

    /// <summary>Surplus goods were never picked, so "Toplanan" does not count them.</summary>
    [Fact]
    public void What_was_picked_leaves_out_what_was_added_afterwards() =>
        Assert.Equal(7m, TransferScreen.Picked(OnTheWay().Lines[0] with { Sent = 9, Added = 2 }));

    private static TransferSurplusInfo Surplus(TransferSurplusState state) => new(
        Guid.NewGuid(), Grease, "GRS-1", "LGMT 2", "Kutu", 2, "Kutuda fazlaydı", DateTimeOffset.UnixEpoch, "Veli", state,
        state == TransferSurplusState.Open ? null : DateTimeOffset.UnixEpoch, state == TransferSurplusState.Open ? null : "Ayşe", null, null);

    /// <summary>S31, K15: a slip stands on the page with its number and its print page, for the receiver as for the sender.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Both_sides_see_the_slip_and_print_it(bool sender)
    {
        await using var shop = new Shop(TransferPermissions.View);
        shop.Now = OnTheWay() with { CanSend = sender, CanPick = sender, CanReceive = !sender };
        await shop.OpenAsync();

        Assert.Contains("SF-000001", await shop.HtmlAsync(), StringComparison.Ordinal);
        var print = Assert.Single(shop.Screen.Buttons("Sevk fişini yazdır"));
        Assert.Equal($"/transferler/{shop.Now.Header.Id}/sevk-fisi/{Slip.Id}/yazdir", print.Href);
        Assert.Contains("touch-target", print.Class, StringComparison.Ordinal);
    }

    /// <summary>S29, S31: the paper names the company, both numbers, both locations and what left, has two lines to sign, and no price.</summary>
    [Fact]
    public async Task The_dispatch_slip_says_what_left_from_where_to_where()
    {
        await using var shop = new Shop(TransferPermissions.View);
        await shop.ShowAsync<DispatchSlipPrintPage>(new()
        {
            [nameof(DispatchSlipPrintPage.TransferId)] = shop.Now.Header.Id, [nameof(DispatchSlipPrintPage.Id)] = Slip.Id,
        });
        var paper = await shop.HtmlAsync();

        Assert.All(
            ["Rulman Ticaret A.Ş.", "Sevk fişi SF-000001", "TR-000007", "28.12.2026 09:05", "Merkez Depo", "DEPO", "Çarşı Mağaza", "MAĞAZA", "RLM-1", "6205", "SKF", "L-7", "Kutulu",
                "7 Adet", "Teslim eden", "Ayşe", "Teslim alan", "İmza", $"/transferler/{shop.Now.Header.Id}\""],
            text => Assert.Contains(text, paper, StringComparison.Ordinal));
        Assert.All(["Fiyat", "Tutar", "Raf", " TL"], text => Assert.DoesNotContain(text, paper, StringComparison.Ordinal));
        // The head of the table repeats on every page of the paper, and the signatures are in the table, so that their page has it too.
        Assert.Contains("Sevk fişi SF-000001 · TR-000007 · DEPO → MAĞAZA",
            paper[paper.IndexOf("<thead>", StringComparison.Ordinal)..paper.IndexOf("</thead>", StringComparison.Ordinal)], StringComparison.Ordinal);
        Assert.InRange(paper.IndexOf("İmza", StringComparison.Ordinal), 0, paper.IndexOf("</table>", StringComparison.Ordinal));
    }

    /// <summary>P-11, B-4: "Alan" is a place of the warehouse, so the receiving location is "Teslim alan"; the way back is 44 px high.</summary>
    [Fact]
    public async Task The_receiving_location_is_not_called_Alan_and_the_way_back_is_high_enough()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        var transfer = await shop.HtmlAsync();
        Assert.Contains(">Teslim alan<", transfer, StringComparison.Ordinal);
        Assert.DoesNotContain(">Alan<", transfer, StringComparison.Ordinal);
        Assert.Contains("touch-target", Assert.Single(shop.Screen.Buttons(TransferTexts.Title)).Class, StringComparison.Ordinal);

        await using var form = new Shop();
        await form.ShowAsync<NewTransferPage>();
        var html = await form.HtmlAsync();
        Assert.Contains("Teslim alan lokasyon", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Alan lokasyon", html, StringComparison.Ordinal);
        Assert.Contains("touch-target", Assert.Single(form.Screen.Buttons(TransferTexts.Title)).Class, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_pick_list_is_offered_only_while_none_is_open()
    {
        await using var open = new Shop();
        open.Now = open.Now with { OpenPickList = new OpenPickList(Guid.NewGuid(), "TL-000003") };
        await open.OpenAsync();
        Assert.Empty(open.Screen.Buttons("Toplama listesi aç"));
        Assert.Contains("TL-000003", await open.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>What lies in the sender's Gidecekler is not the receiver's to see (K15): there is no column for it either.</summary>
    [Fact]
    public async Task The_receiver_sees_no_picked_quantities_and_that_something_is_missing()
    {
        await using var shop = new Shop();
        var sent = OnTheWay();
        shop.Now = sent with { Header = sent.Header with { HasMissing = true }, CanSend = false, CanPick = false, Lines = [sent.Lines[0] with { InOutgoing = null, Received = 3, OnTheWay = 4 }, sent.Lines[1] with { InOutgoing = null }] };
        await shop.OpenAsync();

        var html = await shop.HtmlAsync();
        Assert.DoesNotContain("Toplanan", html, StringComparison.Ordinal);
        Assert.Contains("Eksik var", html, StringComparison.Ordinal);
    }

    /// <summary>S-4: whether goods are missing is the server's rule, on the page and in the list: goods added later may only be on their way.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Missing_goods_are_marked_as_the_server_says(bool missing)
    {
        await using var shop = new Shop();
        var sent = OnTheWay();
        shop.Now = sent with { Header = sent.Header with { HasMissing = missing }, Lines = [sent.Lines[0] with { Received = 3, OnTheWay = 4 }, sent.Lines[1]] };
        await shop.ShowAsync<TransfersPage>();
        Assert.Equal(missing, (await shop.HtmlAsync()).Contains("Eksik var", StringComparison.Ordinal));
        await shop.OpenAsync();
        Assert.Equal(missing, (await shop.HtmlAsync()).Contains("Eksik var", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_vehicle_leaves_with_what_the_window_shows_after_naming_what_stays()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.WindowOfAsync("Araç çıktı");

        var window = await shop.WindowAsync();
        Assert.Contains("6205: istenen 10, gidecek 7 Adet", window, StringComparison.Ordinal);
        Assert.Contains("LGMT 2: istenen 4, gidecek 0 Kutu", window, StringComparison.Ordinal);
        Assert.Contains("Kalan gönderilmeyecek.", window, StringComparison.Ordinal);
        Assert.Empty(shop.Sent);

        shop.Written = OnTheWay;
        await shop.ConfirmAsync("Araç çıktı");

        Assert.Equal([new(Bearing, Boxed, 5), new(Bearing, Open, 2)], Assert.IsType<DispatchTransferRequest>(Assert.Single(shop.Sent)).Lines!);
        Assert.Equal(["Araç çıktı; mal yolda. Sevk fişi: SF-000001."], shop.Said);
        Assert.Single(shop.Screen.Buttons("Teslim al")); // the page shows the answer
        Assert.Single(shop.Screen.Buttons("Sevk fişini yazdır"));
    }

    /// <summary>Somebody else pressed "Araç çıktı" first: the window says what the transfer is now and has nothing to send (P-5).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_vehicle_that_has_left_is_not_sent_again(bool whileOpen)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        var left = OnTheWay() with { Header = shop.Now.Header with { Status = TransferStatus.OnTheWay } };
        if (!whileOpen)
        {
            shop.Now = left; // seen only when the window reads it
        }

        await shop.WindowOfAsync("Araç çıktı");
        if (whileOpen)
        {
            shop.Now = left;
            await shop.SignalAsync();
        }

        var window = await shop.WindowAsync();
        Assert.Contains("Transfer artık hazırlanmıyor: Yolda.", window, StringComparison.Ordinal);
        Assert.All(["gidecek", "Kalan gönderilmeyecek", "yola çıkar"], text => Assert.DoesNotContain(text, window, StringComparison.Ordinal));
        Assert.Empty(shop.Screen.Buttons("Araç çıktı"));
        await shop.Screen.ClickAsync("Kapat");
        Assert.Empty(shop.Sent);
    }

    /// <summary>A transfer with goods in Gidecekler cannot be cancelled, so the window says only what comes first (P-13).</summary>
    [Fact]
    public async Task A_transfer_with_picked_goods_is_not_cancelled_before_they_are_back()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.WindowOfAsync("Transferi iptal et");
        var window = await shop.WindowAsync();
        Assert.Contains("Önce Gidecekler'deki malı rafa geri alın.", window, StringComparison.Ordinal);
        Assert.DoesNotContain("iptal edilir", window, StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Transferi iptal et", first: false).Disabled);

        // They came back meanwhile, and a list is still open.
        var back = Of(TransferStatus.Preparing, outgoing: 0, sent: 0, received: 0);
        shop.Now = back with { Header = shop.Now.Header, OpenPickList = new OpenPickList(Guid.NewGuid(), "TL-000003") };
        await shop.SignalAsync();
        window = await shop.WindowAsync();
        Assert.DoesNotContain("Gidecekler", window, StringComparison.Ordinal);
        Assert.Contains("TR-000007 iptal edilir, açık toplama listesi TL-000003 kapanır.", window, StringComparison.Ordinal);
        await shop.Screen.TypeAsync("Gerekçe", "Yanlış lokasyon");
        await shop.ConfirmAsync("Transferi iptal et");
        Assert.Equal("Yanlış lokasyon", Assert.IsType<CancelTransferRequest>(Assert.Single(shop.Sent)).Reason);
    }

    /// <summary>The user went to another page while the step was being sent: the window is gone, and a step that was not written is said anyway (P-14).</summary>
    [Theory]
    [InlineData(null)]
    [InlineData(409)]
    [InlineData(200)]
    public async Task What_became_of_a_step_whose_window_is_gone_is_not_lost(int? status)
    {
        await using var shop = new Shop();
        await shop.TypedAsync("Araç çıktı");
        shop.Answer = status switch { 200 => null, 409 => new ApiResult { Errors = ["Gidecekler'deki mal değişti."] }, _ => await LostAsync(null) };
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var sending = shop.ConfirmAsync("Araç çıktı");
        await shop.LeaveWindowsAsync();
        gate.SetResult();
        await sending;

        Assert.Equal(
            status switch
            {
                200 => [],
                409 => ["TR-000007 · Araç çıktı kaydedilmedi: Gidecekler'deki mal değişti."],
                _ => ["TR-000007 · Araç çıktı için yanıt gelmedi; kaydedilmiş olabilir. Transferi açıp bakın."],
            },
            shop.Said);
    }

    [Theory]
    [InlineData("Teslim al", "Gelen")]
    [InlineData("Rafa geri al", "Geri")]
    [InlineData("Gönderende kalmış", "Gönderende kalan")]
    [InlineData("Kayıp yaz", "Kayıp (")]
    public async Task A_part_of_a_whole_unit_is_told_while_it_is_typed(string step, string box)
    {
        await using var shop = new Shop();
        await shop.TypedAsync(step);
        Assert.DoesNotContain("Bu birimde kesirli miktar girilemez.", await shop.WindowAsync(), StringComparison.Ordinal);
        await shop.Screen.TypeAsync(box, "1,5");
        Assert.Contains("Bu birimde kesirli miktar girilemez.", await shop.WindowAsync(), StringComparison.Ordinal);

        await using var metres = new Shop { Fractions = true };
        await metres.TypedAsync(step);
        await metres.Screen.TypeAsync(box, "1,5");
        Assert.DoesNotContain("Bu birimde kesirli miktar girilemez.", await metres.WindowAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_receiver_counts_into_empty_boxes_and_sends_only_what_was_typed()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Teslim al");

        Assert.All(shop.Screen.Parts<QuantityField>(), box => Assert.Null(box.Quantity));
        Assert.Contains("gönderilen 5 · kalan <b", await shop.WindowAsync(), StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Teslim al", first: false).Disabled);
        await shop.Screen.TypeAsync("Gelen", "2", nth: 1);
        await shop.ConfirmAsync("Teslim al");

        Assert.Equal([new(Bearing, Open, 2)], Assert.IsType<ReceiveTransferRequest>(Assert.Single(shop.Sent)).Lines!);
    }

    [Fact]
    public async Task Everything_came_fills_the_boxes_with_what_is_left()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        shop.Now = shop.Now with { Goods = [shop.Now.Goods[0] with { Received = 1, OnTheWay = 4 }, shop.Now.Goods[1]] };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Teslim al");
        await shop.Screen.ClickAsync("Hepsi geldi");
        await shop.ConfirmAsync("Teslim al");

        Assert.Equal([new(Bearing, Boxed, 4), new(Bearing, Open, 2)], Assert.IsType<ReceiveTransferRequest>(shop.Sent[0]).Lines!);
    }

    /// <summary>A-1, A-2: "Teslim al" does not leave out the goods whose count nobody could read; "Hepsi geldi" writes over it.</summary>
    [Fact]
    public async Task A_count_nobody_could_read_is_not_left_out_and_everything_came_writes_over_it()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Teslim al");
        await shop.Screen.TypeAsync("Gelen", "5x");
        await shop.Screen.TypeAsync("Gelen", "2", nth: 1);
        await shop.ConfirmAsync("Teslim al");
        Assert.Empty(shop.Sent);
        Assert.Contains(TypedNumber.NotANumberMessage, await shop.WindowAsync(), StringComparison.Ordinal);

        await shop.Screen.ClickAsync("Hepsi geldi");
        Assert.DoesNotContain(TypedNumber.NotANumberMessage, await shop.WindowAsync(), StringComparison.Ordinal);
        await shop.ConfirmAsync("Teslim al");
        Assert.Equal([new(Bearing, Boxed, 5), new(Bearing, Open, 2)], Assert.IsType<ReceiveTransferRequest>(Assert.Single(shop.Sent)).Lines!);
    }

    [Fact]
    public async Task Everything_came_keeps_what_was_counted()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Teslim al");
        await shop.Screen.TypeAsync("Gelen", "3");
        await shop.Screen.ClickAsync("Hepsi geldi");

        Assert.Equal([3m, 2m], shop.Screen.Parts<QuantityField>().Select(b => b.Quantity));
    }

    [Fact]
    public async Task A_refusal_stands_under_its_box_keeps_what_was_typed_and_shows_what_is_left_now()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        await shop.OpenAsync();
        await shop.WindowOfAsync("Teslim al");
        await shop.Screen.TypeAsync("Gelen", "2", nth: 1);
        shop.Answer = new ApiResult { Errors = ["En çok 1 yolda."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[0].quantity"] = ["En çok 1 yolda."] } };
        shop.Now = shop.Now with { Goods = [shop.Now.Goods[0], shop.Now.Goods[1] with { Received = 1, OnTheWay = 1 }] };
        await shop.ConfirmAsync("Teslim al");

        Assert.Equal([null, "En çok 1 yolda."], shop.Screen.Parts<QuantityField>().Select(b => b.Error));
        Assert.Equal([null, 2m], shop.Screen.Parts<QuantityField>().Select(b => b.Quantity));
        Assert.Contains("kalan <b>1</b>", await shop.WindowAsync(), StringComparison.Ordinal);

        shop.Answer = null;
        await shop.Screen.TypeAsync("Gelen", "1", nth: 1);
        await shop.ConfirmAsync("Teslim al");
        Assert.Equal([new(Bearing, Open, 1)], Assert.IsType<ReceiveTransferRequest>(shop.Sent[1]).Lines!);
        Assert.NotEqual(KeyOf(shop.Sent[0]), KeyOf(shop.Sent[1]));
    }

    [Fact]
    public async Task Goods_go_back_only_to_a_chosen_shelf()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.WindowOfAsync("Rafa geri al");
        Assert.True(shop.Screen.Button("Rafa geri al", first: false).Disabled);
        await shop.BinAsync(Shelf);
        Assert.True(shop.Screen.Button("Rafa geri al", first: false).Disabled); // the opened ones have no shelf yet
        await shop.BinAsync(Shelf, nth: 1);
        await shop.ConfirmAsync("Rafa geri al");

        Assert.Equal(
            [
                new(Bearing, 5, Shelf.Id) { FromBatchId = Batch, FromConditionId = Boxed },
                new(Bearing, 2, Shelf.Id) { FromBatchId = Batch, FromConditionId = Open },
            ], Assert.IsType<ReturnTransferRequest>(Assert.Single(shop.Sent)).Lines!);
    }

    [Fact]
    public async Task A_double_tap_sends_once()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        await shop.WindowOfAsync("Araç çıktı");
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var button = shop.Screen.Button("Araç çıktı", first: false);
        var both = shop.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(null), button.OnClick.InvokeAsync(null)));
        gate.SetResult();
        await both;

        Assert.Single(shop.Sent);
    }

    public static TheoryData<string, int?, bool> LostSteps => Lost("Araç çıktı", "Teslim al", "Rafa geri al", "Transferi iptal et", "Gönderende kalmış", "Kayıp yaz",
        "Fazla mal bildir", "Sevke ekle", "Reddet");

    private static TheoryData<string, int?, bool> Lost(params string[] steps) => new(
        from step in steps
        from status in new int?[] { null, 502 }
        from readFirst in new[] { true, false }
        select (step, status, readFirst));

    /// <summary>A vehicle leaves once and a transfer is cancelled once: the transfer's state, read live, says that it is done.</summary>
    public static TheoryData<string, int?, bool> OnceSteps => Lost("Araç çıktı", "Transferi iptal et");

    /// <summary>Goods can come, or go back, any number of times: the figures do not say whose step they show.</summary>
    public static TheoryData<string, int?, bool> RepeatedSteps => Lost("Teslim al", "Rafa geri al", "Gönderende kalmış", "Kayıp yaz", "Sevke ekle");

    /// <summary>The server wrote the step and its answer was lost: the transfer read live shows it, before the loss or after it.</summary>
    [Theory]
    [MemberData(nameof(OnceSteps))]
    public async Task A_lost_step_the_transfer_shows_is_a_success_whichever_came_first(string step, int? status, bool readFirst)
    {
        await using var shop = new Shop();
        var after = await shop.TypedAsync(step);
        shop.Answer = await LostAsync(status);
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var sending = shop.ConfirmAsync(step);
        if (readFirst)
        {
            shop.Now = after;
            await shop.SignalAsync();
            Assert.Empty(shop.Said); // it is still on its way
        }

        gate.SetResult();
        await sending;
        if (!readFirst)
        {
            Assert.Contains("işlem kaydedilmiş olabilir", await shop.WindowAsync(), StringComparison.Ordinal);
            Assert.Empty(shop.Said);
            shop.Now = after;
            await shop.SignalAsync();
        }

        await shop.UntilAsync(() => shop.Said.Count == 1);
        Assert.Empty(shop.Screen.Buttons("Yeniden gönder")); // the window is gone
        Assert.Empty(shop.Screen.Buttons("Vazgeç"));
        Assert.Single(shop.Sent);
        Assert.Equal(after.Header.Status, shop.Shown.Header.Status);
        Assert.Equal(step == "Araç çıktı", shop.Said[0].Contains("Sevk fişi: SF-000001.", StringComparison.Ordinal));
    }

    /// <summary>
    /// The figures moved by exactly what was sent, and a colleague's equal step would show the same: only the server's answer to
    /// the very same request ends the window.
    /// </summary>
    [Theory]
    [MemberData(nameof(RepeatedSteps))]
    public async Task Figures_that_moved_by_what_was_sent_are_not_taken_for_its_answer(string step, int? status, bool readFirst)
    {
        await using var shop = new Shop();
        var after = await shop.TypedAsync(step);
        shop.Answer = await LostAsync(status);
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var sending = shop.ConfirmAsync(step);
        if (readFirst)
        {
            shop.Now = after;
            await shop.SignalAsync();
        }

        gate.SetResult();
        await sending;
        if (!readFirst)
        {
            Assert.DoesNotContain("Miktarlar değişti", await shop.WindowAsync(), StringComparison.Ordinal);
            shop.Now = after;
            await shop.SignalAsync();
        }

        Assert.Empty(shop.Said);
        Assert.Contains("Miktarlar değişti; yeniden gönderince önceki işleminiz yazıldıysa iki kez yazılmaz.", await shop.WindowAsync(), StringComparison.Ordinal);

        // It was the colleague's: the server refuses it, and the window says so instead of a success.
        shop.Answer = new ApiResult { Errors = ["Miktar yetmiyor."] };
        await shop.Screen.ClickAsync("Yeniden gönder");
        Assert.Empty(shop.Said);
        Assert.Contains("Miktar yetmiyor.", await shop.WindowAsync(), StringComparison.Ordinal);
        Assert.Equal(2, shop.Sent.Count);
        Assert.Same(shop.Sent[0], shop.Sent[1]);
    }

    /// <summary>
    /// The transfer changed by another hand and shows nothing of the lost step: what goes again is what was confirmed, with its
    /// key, not what the screen would send now.
    /// </summary>
    [Theory]
    [MemberData(nameof(LostSteps))]
    public async Task A_lost_step_is_sent_again_as_it_was_confirmed(string step, int? status, bool readFirst)
    {
        await using var shop = new Shop();
        var after = await shop.TypedAsync(step);
        shop.Answer = await LostAsync(status);
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var sending = shop.ConfirmAsync(step);
        var elsewhere = Elsewhere(step, shop.Now);
        if (readFirst)
        {
            shop.Now = elsewhere;
            await shop.SignalAsync();
        }

        gate.SetResult();
        await sending;
        if (!readFirst)
        {
            shop.Now = elsewhere;
            await shop.SignalAsync();
        }

        Assert.Empty(shop.Said);
        Assert.All(shop.Screen.Parts<QuantityField>(), box => Assert.True(box.Disabled)); // nothing of it can be changed
        await shop.Screen.ClickAsync("Yeniden gönder"); // lost again
        (shop.Answer, shop.Written, shop.Posted) = (null, () => after, true);
        await shop.Screen.ClickAsync("Yeniden gönder");

        Assert.Equal(3, shop.Sent.Count);
        Assert.All(shop.Sent, sent => Assert.Same(shop.Sent[0], sent));
        await shop.UntilAsync(() => shop.Screen.Parts<MudDialogContainer>().Count == 0);
        Assert.Single(shop.Said);
        Assert.DoesNotContain("yanıt gelmedi", shop.Said[0], StringComparison.Ordinal);
    }

    /// <summary>N-1: a window that closes with the server's answer says nothing of a lost one; the page says that the step is written.</summary>
    [Theory]
    [InlineData("Araç çıktı")]
    [InlineData("Teslim al")]
    [InlineData("Rafa geri al")]
    [InlineData("Transferi iptal et")]
    [InlineData("Gönderende kalmış")]
    [InlineData("Kayıp yaz")]
    [InlineData("Fazla mal bildir")]
    [InlineData("Sevke ekle")]
    [InlineData("Reddet")]
    public async Task A_written_step_is_not_said_to_be_lost(string step)
    {
        await using var shop = new Shop();
        var after = await shop.TypedAsync(step);
        shop.Written = () => after;
        await shop.ConfirmAsync(step);
        await shop.UntilAsync(() => shop.Screen.Parts<MudDialogContainer>().Count == 0 && shop.Said.Count > 0);
        Assert.DoesNotContain("yanıt gelmedi", Assert.Single(shop.Said), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_lost_step_that_was_given_up_is_not_sent_again_and_the_next_one_starts_from_what_is_there()
    {
        await using var shop = new Shop();
        var after = await shop.TypedAsync("Teslim al");
        shop.Answer = await LostAsync(null);
        await shop.ConfirmAsync("Teslim al");

        // It was written, and neither a signal nor the page's own read brought it: the window opens over a fresh one.
        shop.Reads = false;
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.Screen.ClickAsync("Teslim al");
        Assert.Contains("Sunucuya ulaşılamadı.", shop.Said);
        Assert.Empty(shop.Screen.Buttons("Hepsi geldi"));

        (shop.Reads, shop.Now, shop.Answer) = (true, after, null);
        await shop.WindowOfAsync("Teslim al");
        await shop.Screen.ClickAsync("Hepsi geldi");
        await shop.ConfirmAsync("Teslim al");

        Assert.Equal([new(Bearing, Boxed, 2), new(Bearing, Open, 2)], Assert.IsType<ReceiveTransferRequest>(shop.Sent[1]).Lines!);
        Assert.NotEqual(KeyOf(shop.Sent[0]), KeyOf(shop.Sent[1]));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_lost_pick_list_that_the_transfer_shows_is_open_whichever_came_first(bool readFirst)
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.Answer = await LostAsync(null);
        var gate = new TaskCompletionSource();
        shop.Gate = gate.Task;
        var opening = shop.Screen.ClickAsync("Toplama listesi aç");
        var after = shop.Now with { OpenPickList = new OpenPickList(Guid.NewGuid(), "TL-000003") };
        if (readFirst)
        {
            shop.Now = after;
            await shop.SignalAsync();
        }

        gate.SetResult();
        await opening;
        if (!readFirst)
        {
            Assert.Equal(["Sunucuya ulaşılamadı."], shop.Said);
            shop.Now = after;
            await shop.SignalAsync();
        }

        Assert.Equal(["Toplama listesi açık: TL-000003."], shop.Said);
        Assert.Single(shop.Sent);
    }

    [Fact]
    public async Task A_lost_pick_list_that_is_not_there_is_asked_for_again_as_the_same_one()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        shop.Answer = await LostAsync(null);
        await shop.Screen.ClickAsync("Toplama listesi aç");
        await shop.SignalAsync();
        shop.Answer = null;
        await shop.Screen.ClickAsync("Toplama listesi aç");

        Assert.Equal(2, shop.Sent.Count);
        Assert.Same(shop.Sent[0], shop.Sent[1]);
        Assert.Equal("https://localhost/toplama/" + Shop.List, shop.Address);
    }

    [Fact]
    public async Task The_page_follows_its_own_transfer_only()
    {
        await using var shop = new Shop();
        await shop.OpenAsync();
        var reads = shop.ReadCount;
        shop.Live.Send(new LiveSignal(LiveTopic.Transfers, [Bearing], [], [Source, Target], Guid.NewGuid()));
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(reads, shop.ReadCount);

        shop.Now = OnTheWay() with { Header = shop.Now.Header with { Status = TransferStatus.OnTheWay } };
        await shop.SignalAsync();
        Assert.Single(shop.Screen.Buttons("Teslim al"));
    }

    /// <summary>Two signals of a burst become one without a document: at one of the transfer's locations it may be this transfer.</summary>
    [Fact]
    public void A_signal_that_names_no_transfer_concerns_those_of_its_locations()
    {
        var (shown, other) = (Picked(), Guid.NewGuid());
        LiveSignal Of(Guid? document, params Guid[] branches) => new(LiveTopic.Transfers, [Bearing], [], branches, document);
        bool Concerns(LiveSignal signal, bool known = true) => TransferScreen.Concerns(signal, shown.Header.Id, known ? shown : null);

        Assert.True(Concerns(Of(shown.Header.Id, Source, Target)));
        Assert.False(Concerns(Of(other, Source, Target)));
        Assert.True(Concerns(Of(null, Source)));
        Assert.True(Concerns(Of(null, other, Target)));
        Assert.True(Concerns(Of(null)));
        Assert.False(Concerns(Of(null, other)));
        Assert.True(Concerns(Of(null, other), known: false)); // not read yet: it may be
        Assert.True(Concerns(LiveSignal.Everything(LiveTopic.Transfers)));
        Assert.False(Concerns(Of(null, other) with { Wide = true }));
    }

    [Fact]
    public async Task The_list_asks_for_the_direction_and_the_state_chosen()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<TransfersPage>();
        Assert.Equal(["state=open&direction=all&skip=0&take=50"], shop.Queries);
        Assert.Contains("DEPO → MAĞAZA", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Single(shop.Screen.Buttons("Yeni transfer"));

        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<TransferDirection>>().Single().SelectedValueChanged.InvokeAsync(TransferDirection.In));
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<TransferState>>().Single().SelectedValueChanged.InvokeAsync(TransferState.OnTheWay));
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudSelect<Guid?>>().Single().ValueChanged.InvokeAsync(Target));
        Assert.Equal($"state=ontheway&direction=in&skip=0&take=50&branchId={Target}", shop.Queries[^1]);

        var before = shop.Queries.Count;
        shop.Live.Send(new LiveSignal(LiveTopic.Transfers, [Bearing], [], [Source], Guid.NewGuid())); // another location's
        await Task.Delay(500, TestContext.Current.CancellationToken);
        Assert.Equal(before, shop.Queries.Count);
        shop.Live.Send(new LiveSignal(LiveTopic.Transfers, [Bearing], [], [Source, Target], Guid.NewGuid()));
        await shop.UntilAsync(() => shop.Queries.Count == before + 1);
    }

    /// <summary>Step 12: a row of Bekleyen İşler opens the list at its transfers, also while the page is open; the files are for who may export.</summary>
    [Fact]
    public async Task Transferler_opens_at_the_work_a_link_names()
    {
        await using var shop = new Shop(TransferPermissions.View, TransferPermissions.Export);
        shop.Screen.Service<NavigationManager>().NavigateTo(Otomasyon.Web.Ui.Pending.PendingRoutes.TransfersToPick);
        await shop.ShowAsync<TransfersPage>();
        Assert.Equal(["state=topick&direction=all&skip=0&take=50"], shop.Queries);
        Assert.Equal(["Excel'e aktar", "Ayrıntılı Excel"], shop.Screen.Parts<ExcelExportButton>().Select(b => b.Label));

        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<TransferDirection>>().Single().SelectedValueChanged.InvokeAsync(TransferDirection.Out));
        await shop.Screen.RunAsync(() =>
        {
            shop.Screen.Service<NavigationManager>().NavigateTo(Otomasyon.Web.Ui.Pending.PendingRoutes.TransfersIncoming);
            return Task.CompletedTask;
        });
        await shop.UntilAsync(() => shop.Queries.Count == 3);
        Assert.Equal("state=incoming&direction=all&skip=0&take=50", shop.Queries[^1]);
    }

    /// <summary>S-3: what the chips choose stands in the address, so a reload keeps it and the same link of Bekleyen İşler works again.</summary>
    [Fact]
    public async Task The_chosen_state_and_direction_stand_in_the_address()
    {
        await using var shop = new Shop();
        await GoAsync(Otomasyon.Web.Ui.Pending.PendingRoutes.TransfersToPick);
        await shop.ShowAsync<TransfersPage>();

        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<TransferState>>().Single().SelectedValueChanged.InvokeAsync(TransferState.OnTheWay));
        Assert.Equal("https://localhost/transferler?durum=yolda", shop.Address);
        await shop.Screen.RunAsync(() => shop.Screen.Parts<MudChipSet<TransferDirection>>().Single().SelectedValueChanged.InvokeAsync(TransferDirection.In));
        Assert.Equal("https://localhost/transferler?durum=yolda&yon=gelen", shop.Address);
        Assert.Equal(["state=topick&direction=all&skip=0&take=50", "state=ontheway&direction=all&skip=0&take=50", "state=ontheway&direction=in&skip=0&take=50"], shop.Queries);

        await GoAsync(Otomasyon.Web.Ui.Pending.PendingRoutes.TransfersToPick);
        await shop.UntilAsync(() => shop.Queries.Count == 4);
        Assert.Equal("state=topick&direction=all&skip=0&take=50", shop.Queries[^1]);
        await GoAsync("/transferler?durum=toplanacak&yon=giden"); // only the direction differs
        await shop.UntilAsync(() => shop.Queries.Count == 5);
        Assert.Equal("state=topick&direction=out&skip=0&take=50", shop.Queries[^1]);

        Task GoAsync(string address) => shop.Screen.RunAsync(() =>
        {
            shop.Screen.Service<NavigationManager>().NavigateTo(address);
            return Task.CompletedTask;
        });
    }

    /// <summary>A reload opens the list as the address has it; an unknown word is ignored.</summary>
    [Theory]
    [InlineData("/transferler?durum=biten&yon=gelen", "state=closed&direction=in&skip=0&take=50")]
    [InlineData("/transferler?yon=giden", "state=open&direction=out&skip=0&take=50")]
    [InlineData("/transferler?durum=x&yon=y", "state=open&direction=all&skip=0&take=50")]
    public async Task Transferler_opens_as_its_address_says(string address, string asked)
    {
        await using var shop = new Shop();
        shop.Screen.Service<NavigationManager>().NavigateTo(address);
        await shop.ShowAsync<TransfersPage>();
        Assert.Equal([asked], shop.Queries);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Gidecekler_sends_the_vehicle_from_a_location_one_may_send_from(bool maySend)
    {
        await using var shop = new Shop();
        await shop.ShowAsync<OutgoingTransfers>(new() { [nameof(OutgoingTransfers.MaySend)] = (Func<Guid, bool>)(id => maySend && id == Source) });
        Assert.Contains("TR-000007", await shop.HtmlAsync(), StringComparison.Ordinal);
        if (!maySend)
        {
            Assert.Empty(shop.Screen.Buttons("Araç çıktı"));
            return;
        }

        await shop.WindowOfAsync("Araç çıktı");
        Assert.Contains("istenen 10, gidecek 7", await shop.WindowAsync(), StringComparison.Ordinal);
        shop.Written = OnTheWay;
        await shop.ConfirmAsync("Araç çıktı");

        Assert.Equal(["TR-000007: araç çıktı; mal yolda. Sevk fişi: SF-000001."], shop.Said);
        Assert.DoesNotContain("TR-000007", await shop.HtmlAsync(), StringComparison.Ordinal); // read again: none waits
    }

    /// <summary>The orders' page asks for transfers only for who may see them, and a customer has none.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Gidecekler_shows_its_transfers_beside_the_orders(bool seesTransfers)
    {
        await using var shop = new Shop([InventoryPermissions.ReservationsView, .. seesTransfers ? new[] { TransferPermissions.View } : []]);
        await shop.ShowAsync<OutgoingPage>();
        Assert.Equal(seesTransfers, (await shop.HtmlAsync()).Contains("TR-000007", StringComparison.Ordinal));
        Assert.Empty(shop.Screen.Buttons("Araç çıktı")); // it needs the sender's permission

        if (seesTransfers)
        {
            var customer = new PartyListItem(Guid.NewGuid(), "C-1", "Çelik Makina", PartyKind.Company, true, false, true);
            await shop.Screen.RunAsync(() => shop.Screen.Parts<PartyPicker>().Single().ValueChanged.InvokeAsync(customer));
            Assert.DoesNotContain("TR-000007", await shop.HtmlAsync(), StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task A_new_transfer_goes_to_another_location_with_every_quantity_typed()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<NewTransferPage>();
        var places = shop.Screen.Parts<MudSelect<Guid?>>();
        Assert.All(places, p => Assert.Equal(Origin.BottomCenter, p.AnchorOrigin));
        await shop.AddAsync(Bearing);
        await shop.AddAsync(Bearing);
        Assert.Contains("RLM zaten listede.", await shop.HtmlAsync(), StringComparison.Ordinal);
        await shop.AddAsync(Grease);
        Assert.All(shop.Screen.Parts<ProductPicker>(), p => Assert.Null(p.BranchId)); // no stock is shown (K15)
        await shop.Screen.TypeAsync("Miktar", "10");
        Assert.True(shop.Screen.Button("Transferi aç").Disabled);
        await shop.Screen.TypeAsync("Miktar", "4", nth: 1);
        shop.Answer = await LostAsync(502);
        await shop.Screen.ClickAsync("Transferi aç");
        shop.Answer = null;
        await shop.Screen.ClickAsync("Yeniden gönder");

        var form = Assert.IsType<OpenTransferRequest>(shop.Sent[0]);
        Assert.Equal((Source, Target), (form.SourceBranchId, form.TargetBranchId)); // the only other location comes chosen
        Assert.Equal([new(Bearing, 10), new(Grease, 4)], form.Lines!);
        Assert.Same(form, shop.Sent[1]);
        Assert.Equal($"https://localhost/transferler/{shop.Now.Header.Id}", shop.Address);
        await shop.Screen.LeaveAsync<NewTransferPage>();
        Assert.Empty(shop.Screen.Service<ISnackbar>().ShownSnackbars); // the answer came: nothing to look up
        await shop.QuietlyClosedAsync();
    }

    /// <summary>
    /// K19: "Depoya gönder" from the list of Gelenler sends the chosen rows with their condition to the depot; a request whose
    /// answer was lost goes again as it was, and only the server's answer moves the user.
    /// </summary>
    [Fact]
    public async Task Goods_in_Gelenler_are_sent_on_from_their_list()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create);
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.Screen.TypeAsync("Listeye alınacak", "3");
        await shop.WindowOfAsync("Depoya gönder");
        Assert.Contains("3 Adet · 6205 RLM-1 · Kutulu", System.Net.WebUtility.HtmlDecode(await shop.WindowAsync()), StringComparison.Ordinal);
        Assert.Equal(Origin.BottomCenter, shop.Screen.Parts<MudSelect<Guid?>>().Last().AnchorOrigin);

        shop.Answer = await LostAsync(502);
        await shop.ConfirmAsync("Depoya gönder");
        Assert.Equal("https://localhost/", shop.Address);
        shop.Answer = null;
        await shop.Screen.ClickAsync("Yeniden gönder");

        var form = Assert.IsType<SendIncomingRequest>(shop.Sent[0]);
        Assert.Equal((Source, Target, false), (form.SourceBranchId, form.TargetBranchId, form.OverrideAllocation));
        Assert.Equal([new(Bearing, 3, ConditionId: Boxed)], form.Lines!);
        Assert.Same(form, shop.Sent[1]);
        Assert.Equal($"https://localhost/transferler/{shop.Now.Header.Id}", shop.Address);
        await shop.QuietlyClosedAsync();
    }

    /// <summary>S-6: the list of one receipt sends on only what that receipt brought, as "Listeyi aç" shelves only that.</summary>
    [Fact]
    public async Task One_receipts_list_sends_on_only_its_own_goods()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create);
        var receipt = Guid.NewGuid();
        shop.Screen.Service<NavigationManager>().NavigateTo($"/raflama/yeni?kaynakTuru=4&kaynakNo={receipt}");
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.WindowOfAsync("Depoya gönder");
        await shop.ConfirmAsync("Depoya gönder");
        Assert.Equal(new DocumentRef(DocumentKind.GoodsReceipt, receipt), Assert.IsType<SendIncomingRequest>(shop.Sent[0]).SourceDocument);
        await shop.QuietlyClosedAsync();
    }

    /// <summary>
    /// S-1: a lost sending that is given up may have been written. The page says so, reads Gelenler again and asks for the
    /// quantities of what was sent anew, so nothing goes twice by one more press; the other rows keep what was typed.
    /// </summary>
    [Theory]
    [InlineData(null)]
    [InlineData(502)]
    public async Task A_lost_sending_given_up_is_not_sent_again_by_the_old_form(int? status)
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create) { Incoming = [InIncoming(Bearing, 7), InIncoming(Grease, 5)] };
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.Screen.TypeAsync("Listeye alınacak", "3");
        await shop.Screen.TypeAsync("Listeye alınacak", "2", nth: 1);
        await PickAsync(false);
        await shop.WindowOfAsync("Depoya gönder");
        shop.Answer = await LostAsync(status);
        await shop.ConfirmAsync("Depoya gönder");
        shop.Incoming = [InIncoming(Bearing, 4), InIncoming(Grease, 5)];
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.UntilAsync(() => shop.IncomingReads == 2);

        var html = System.Net.WebUtility.HtmlDecode(await shop.HtmlAsync());
        Assert.Contains(TransferTexts.LostSending, html, StringComparison.Ordinal);
        Assert.Contains("href=\"/transferler\"", html, StringComparison.Ordinal);
        Assert.Contains("Gelenler'de 4 Adet", html, StringComparison.Ordinal);
        Assert.Equal([null, 2m], shop.Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Value)));
        Assert.Contains("0 / 2 satır seçili", html, StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Depoya gönder").Disabled);

        // What is sent now is a new decision, without the goods that went before.
        shop.Answer = null;
        await PickAsync(true);
        await shop.WindowOfAsync("Depoya gönder");
        await shop.ConfirmAsync("Depoya gönder");
        Assert.Equal([new(Grease, 2, ConditionId: Boxed)], Assert.IsType<SendIncomingRequest>(shop.Sent[1]).Lines!);

        Task PickAsync(bool picked) => shop.Screen.RunAsync(() => shop.Screen.Parts<MudCheckBox<bool>>()[2].ValueChanged.InvokeAsync(picked));
    }

    /// <summary>S-1: when Gelenler cannot be read after the loss, no old figure stays to be sent, and the page can ask again.</summary>
    [Fact]
    public async Task Gelenler_is_asked_again_when_it_could_not_be_read_after_a_lost_sending()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create);
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.WindowOfAsync("Depoya gönder");
        shop.Answer = await LostAsync(null);
        await shop.ConfirmAsync("Depoya gönder");
        shop.Incoming = null;
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.UntilAsync(() => shop.IncomingReads == 2);
        Assert.Contains("Gelenler okunamadı.", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Depoya gönder").Disabled);

        shop.Incoming = [InIncoming(Bearing, 7)];
        await shop.Screen.ClickAsync("Yenile");
        Assert.DoesNotContain("Gelenler okunamadı.", await shop.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal([null], shop.Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Value)));
        Assert.True(shop.Screen.Button("Depoya gönder").Disabled);
        Assert.Contains(TransferTexts.LostSending, await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>S-1: a refusal says the figures are old; the page reads them again and keeps what was typed.</summary>
    [Fact]
    public async Task Gelenler_is_read_again_after_a_refused_sending()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create) { Incoming = [InIncoming(Bearing, 7), InIncoming(Grease, 5)] };
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.Screen.TypeAsync("Listeye alınacak", "3");
        await shop.WindowOfAsync("Depoya gönder");
        shop.Answer = new ApiResult { Errors = ["Gelenler'de 1 var, 5 istendi."] };
        await shop.ConfirmAsync("Depoya gönder");
        shop.Incoming = [InIncoming(Bearing, 7), InIncoming(Grease, 1)];
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.UntilAsync(() => shop.IncomingReads == 2);

        Assert.Equal([3m, 1m], shop.Screen.Parts<NumberBox>().Select(b => b.GetState(x => x.Value)));
        Assert.DoesNotContain(TransferTexts.LostSending, await shop.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>
    /// The list was asked for and its answer lost, then the same goods were refused for the depot, since the list has them: the form keeps its
    /// quantities, so "Listeyi aç" asks for the same list and not for a second one.
    /// </summary>
    [Fact]
    public async Task A_lost_list_is_asked_for_again_as_it_was_after_a_refused_sending()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create) { Incoming = [InIncoming(Bearing, 7), InIncoming(Grease, 5)] };
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.Screen.ClickAsync("Listeyi aç");
        await shop.WindowOfAsync("Depoya gönder");
        shop.Answer = new ApiResult { Errors = ["Gelenler'de 1 var, 5 istendi."] };
        await shop.ConfirmAsync("Depoya gönder");
        shop.Incoming = [InIncoming(Bearing, 7), InIncoming(Grease, 1)];
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.QuietlyClosedAsync();
        await shop.Screen.ClickAsync("Listeyi aç");

        var asked = shop.Sent.OfType<OpenPutawayRequest>().ToList();
        Assert.Equal(2, asked.Count);
        Assert.Equal(asked[0].IdempotencyKey, asked[1].IdempotencyKey);
        Assert.Equal(asked[0].Lines!, asked[1].Lines!);
    }

    /// <summary>S-1: the same for the form of a new transfer: a lost opening or sending given up leaves no quantity to send again.</summary>
    [Theory]
    [InlineData("Transferi aç", "Formu değiştir")]
    [InlineData("Gelenler'den gönder", "Vazgeç")]
    public async Task A_lost_new_transfer_given_up_asks_for_the_quantities_again(string step, string giveUp)
    {
        await using var shop = new Shop();
        await shop.ShowAsync<NewTransferPage>();
        await shop.AddAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "10");
        shop.Answer = await LostAsync(502);
        if (step == "Transferi aç")
        {
            await shop.Screen.ClickAsync(step);
        }
        else
        {
            await shop.WindowOfAsync(step);
            await shop.ConfirmAsync(step);
        }

        await shop.Screen.ClickAsync(giveUp);
        await shop.UntilAsync(() => shop.Screen.Parts<QuantityField>().Single().Quantity is null);
        var html = await shop.HtmlAsync();
        Assert.Contains(step == "Transferi aç" ? TransferTexts.LostOpening : TransferTexts.LostSending, html, StringComparison.Ordinal);
        Assert.Contains("href=\"/transferler\"", html, StringComparison.Ordinal);
        Assert.True(shop.Screen.Button("Transferi aç").Disabled);
        Assert.True(shop.Screen.Button("Gelenler'den gönder").Disabled);
    }

    /// <summary>T2-08: left with a lost answer on the screen, the page says once where to look, as the counter's page does.</summary>
    [Fact]
    public async Task A_new_transfer_left_with_a_lost_answer_says_where_to_look()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<NewTransferPage>();
        await shop.AddAsync(Bearing);
        await shop.Screen.TypeAsync("Miktar", "10");
        shop.Answer = await LostAsync(502);
        await shop.Screen.ClickAsync("Transferi aç");
        await shop.Screen.LeaveAsync<NewTransferPage>();

        Assert.Equal(TransferTexts.LostOpening, Assert.Single(shop.Screen.Service<ISnackbar>().ShownSnackbars).Message);
    }

    /// <summary>
    /// S-1: a report given up after its answer was lost is said to be possibly written, and the transfer is read again, so the
    /// report that was written is seen before the same goods are reported a second time.
    /// </summary>
    [Fact]
    public async Task A_lost_report_given_up_is_looked_up_on_the_transfer()
    {
        await using var shop = new Shop { Now = OnTheWay() };
        var reported = await shop.TypedAsync("Fazla mal bildir");
        shop.Answer = await LostAsync(null);
        await shop.ConfirmAsync("Fazla mal bildir");
        shop.Now = reported;
        var reads = shop.ReadCount;
        await shop.Screen.ClickAsync("Vazgeç");
        await shop.UntilAsync(() => shop.ReadCount > reads);

        Assert.Equal([TransferTexts.LostElsewhere(shop.Now.Header.Code, "Fazla mal bildir")], shop.Said);
        Assert.Equal(2, shop.Shown.Surpluses.Count);
    }

    /// <summary>The page was left with the window's answer still missing: it is said where the user went.</summary>
    [Fact]
    public async Task A_lost_sending_left_with_its_page_is_said_elsewhere()
    {
        await using var shop = new Shop(PutawayPermissions.Perform, TransferPermissions.Create);
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        await shop.WindowOfAsync("Depoya gönder");
        shop.Answer = await LostAsync(null);
        await shop.ConfirmAsync("Depoya gönder");
        await shop.LeaveWindowsAsync();
        Assert.Equal([TransferTexts.LostSending], shop.Said);
    }

    [Fact]
    public async Task Who_opens_no_transfers_is_not_offered_to_send_goods_on()
    {
        await using var shop = new Shop(PutawayPermissions.Perform);
        await shop.ShowAsync<Otomasyon.Web.Ui.Pages.Putaway.NewPutawayPage>();
        Assert.Single(shop.Screen.Buttons("Listeyi aç"));
        Assert.Empty(shop.Screen.Buttons("Depoya gönder"));
    }

    /// <summary>K19 from the new transfer's form: where to is what the form says; goods allocated to orders are asked about.</summary>
    [Fact]
    public async Task A_new_transfers_goods_are_taken_from_Gelenler_at_once()
    {
        await using var shop = new Shop(TransferPermissions.View, TransferPermissions.Create, InventoryPermissions.AllocationOverride);
        await shop.ShowAsync<NewTransferPage>();
        await shop.AddAsync(Bearing);
        Assert.True(shop.Screen.Button("Gelenler'den gönder").Disabled);
        await shop.Screen.TypeAsync("Miktar", "10");
        await shop.WindowOfAsync("Gelenler'den gönder");
        shop.Answer = new ApiResult { Errors = ["Bu üründen 4 siparişlere tahsisli."], Orders = [new AllocatedOrder(Guid.NewGuid(), "SP-000009", 4)] };
        await shop.ConfirmAsync("Gelenler'den gönder");
        Assert.Contains("SP-000009", await shop.WindowAsync(), StringComparison.Ordinal);
        shop.Answer = null;
        var asking = shop.Screen.ClickAsync("Tahsisi aşarak devam et");
        await shop.UntilAsync(() => shop.Screen.Buttons("Tahsisi aş").Count == 1);
        await shop.Screen.ClickAsync("Tahsisi aş");
        await asking;

        var (first, second) = (Assert.IsType<SendIncomingRequest>(shop.Sent[0]), Assert.IsType<SendIncomingRequest>(shop.Sent[1]));
        Assert.Equal((Target, false, true), (first.TargetBranchId, first.OverrideAllocation, second.OverrideAllocation));
        Assert.NotEqual(first.IdempotencyKey, second.IdempotencyKey);
        Assert.Equal([new(Bearing, 10)], second.Lines!);
        Assert.Equal($"https://localhost/transferler/{shop.Now.Header.Id}", shop.Address);
        await shop.QuietlyClosedAsync();
    }

    [Fact]
    public void Goods_go_on_to_the_only_other_warehouse_or_the_only_other_location()
    {
        static BranchInfo Place(BranchType type) => new(Guid.NewGuid(), "X", "X", type, [], false);
        var (shop, depot, second) = (Place(BranchType.Store), Place(BranchType.Warehouse), Place(BranchType.Store));

        Assert.Equal(depot.Id, TransferScreen.DefaultTarget([shop, depot, second], shop.Id));
        Assert.Equal(shop.Id, TransferScreen.DefaultTarget([shop, depot], depot.Id));
        Assert.Null(TransferScreen.DefaultTarget([shop, depot, second], depot.Id));
        Assert.Null(TransferScreen.DefaultTarget([shop, depot, Place(BranchType.Warehouse)], shop.Id));
    }

    /// <summary>The server counts the lines that were sent; the form's rows may have changed since (P-6).</summary>
    [Fact]
    public async Task A_refused_line_keeps_its_message_when_another_row_goes()
    {
        await using var shop = new Shop();
        await shop.ShowAsync<NewTransferPage>();
        foreach (var (product, quantity) in new[] { (Bearing, "10"), (Grease, "4"), (Boxed, "2") })
        {
            await shop.AddAsync(product);
            await shop.Screen.TypeAsync("Miktar", quantity, nth: shop.Screen.Parts<QuantityField>().Count - 1);
        }

        shop.Answer = new ApiResult { Errors = ["Ürün pasif."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[1].productId"] = ["Ürün pasif."] } };
        await shop.Screen.ClickAsync("Transferi aç");
        Assert.Equal([null, "Ürün pasif.", null], Errors());

        await RemoveAsync(0);
        Assert.Equal(["Ürün pasif.", null], Errors());
        await RemoveAsync(0);
        Assert.Equal([null], Errors());

        IEnumerable<string?> Errors() => shop.Screen.Parts<QuantityField>().Select(b => b.Error);

        Task RemoveAsync(int row) => shop.Screen.RunAsync(() => shop.Screen.Parts<MudIconButton>()
            .Where(b => b.UserAttributes.TryGetValue("aria-label", out var said) && said is string text && text.EndsWith("satırını kaldır", StringComparison.Ordinal))
            .ElementAt(row).OnClick.InvokeAsync(null));
    }

    [Fact]
    public void A_dispatch_is_shown_only_by_a_transfer_that_left_with_exactly_its_goods()
    {
        var sent = new DispatchTransferRequest("k", TransferScreen.Leaving(Picked()));

        Assert.False(TransferScreen.Shows(sent, Picked()));
        Assert.True(TransferScreen.Shows(sent, OnTheWay()));
        Assert.False(TransferScreen.Shows(sent with { Lines = [sent.Lines![0]] }, OnTheWay()));
        Assert.False(TransferScreen.Shows(sent, OnTheWay() with { Header = OnTheWay().Header with { Status = TransferStatus.Cancelled } }));
    }

    /// <summary>A transfer just opened, for another page's tests.</summary>
    internal static TransferDetail OpenedAs(Guid id)
    {
        var picked = Picked();
        return picked with { Header = picked.Header with { Id = id } };
    }

    private static string? KeyOf(object sent) => sent switch
    {
        DispatchTransferRequest dispatch => dispatch.IdempotencyKey,
        ReceiveTransferRequest receive => receive.IdempotencyKey,
        _ => null,
    };

    /// <summary>A cut connection, or a gateway that answered for the server.</summary>
    private static async Task<ApiResult> LostAsync(int? status) => status is { } code
        ? await ApiHttpTests.AnsweredAsync((HttpStatusCode)code, string.Empty)
        : new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };

    /// <summary>The transfer after another device's step: one opened bearing more was picked, or came.</summary>
    private static TransferDetail Elsewhere(string step, TransferDetail now) => step is not ("Araç çıktı" or "Rafa geri al" or "Transferi iptal et")
        ? now with { Goods = [now.Goods[0], now.Goods[1] with { Received = 1, OnTheWay = 1 }] }
        : now with
        {
            Lines = [now.Lines[0] with { InOutgoing = 8 }, now.Lines[1]],
            Goods = [now.Goods[0], now.Goods[1] with { InOutgoing = 3 }],
        };

    /// <summary>A transfer, and the server behind the screens.</summary>
    private sealed class Shop : IAsyncDisposable
    {
        public static readonly Guid List = Guid.NewGuid();

        private readonly Navigation navigation = new();
        private HtmlRootComponent root;
        private HtmlRootComponent windows;

        public Shop(params string[] permissions)
        {
            Screen = ComponentRenderer.CreateFor(
                permissions.Length > 0 ? permissions : [TransferPermissions.View, TransferPermissions.Create, TransferPermissions.Receive, PickListPermissions.Execute],
                services =>
                {
                    services.AddSingleton<NavigationManager>(navigation);
                    services.AddSingleton<ILiveTransport>(Live);
                    services.AddSingleton(Fake.Of<ITransfersClient>(TransfersAsync));
                    services.AddSingleton(Fake.Of<IPickingClient>(async (name, args) =>
                    {
                        Assert.Equal(nameof(IPickingClient.OpenAsync), name);
                        Sent.Add(args[0]!);
                        await Gate;
                        return Answer is { } lost ? ApiResult<PickListDetail>.Failed(lost) : ApiResult<PickListDetail>.Success(new PickListDetail(
                            new PickListItem(List, "TL-000003", Source, "DEPO", new DocumentRef(DocumentKind.Transfer, Now.Header.Id), "TR-000007", "→ MAĞAZA", null,
                                OrderPriority.Normal, DateTimeOffset.UnixEpoch, "Ayşe", true, null, null, null, 1, 10, 0, 10, null), [], true));
                    }));
                    services.AddSingleton(Fake.Of<IOrdersClient>((_, _) => Task.FromResult<object>(ApiResult<OutgoingOrderPage>.Success(new OutgoingOrderPage(0, [])))));
                    services.AddSupplyValueFromQueryProvider();
                    services.AddSingleton(Fake.Of<IPutawayClient>((name, args) => Task.FromResult<object>(name == nameof(IPutawayClient.GetIncomingAsync)
                        ? ReadIncoming()
                        : name == nameof(IPutawayClient.OpenAsync) ? LoseList((OpenPutawayRequest)args[0]!)
                        : throw new NotSupportedException(name))));
                    services.AddSingleton(Fake.Of<IDistributionListsClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IPartiesClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name switch
                    {
                        nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success(
                            [new(Source, "DEPO", "Depo", true, 1, 1), new(Target, "MAĞAZA", "Mağaza", false, 1, 1)]),
                        nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                        _ => throw new NotSupportedException(name),
                    })));
                    services.AddSingleton(Fake.Of<IOrganizationClient>((_, _) => Task.FromResult<object>(ApiResult<IReadOnlyList<BranchInfo>>.Success(
                        [new(Source, "DEPO", "Depo", BranchType.Warehouse, [], false), new(Target, "MAĞAZA", "Mağaza", BranchType.Store, [], false)]))));
                    services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
                    services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.GetCurrentDeviceAsync)
                        ? ApiResult<Otomasyon.Modules.Identity.Contracts.CurrentDeviceResponse>.Failed(["Cihaz yok."])
                        : throw new NotSupportedException(name))));
                });
        }

        /// <summary>A putaway list is asked for; its answer is lost.</summary>
        private ApiResult<PutawayDetail> LoseList(OpenPutawayRequest request)
        {
            Sent.Add(request);
            return new() { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true };
        }

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>The transfer as the server has it.</summary>
        public TransferDetail Now { get; set; } = Picked();

        /// <summary>What lies in Gelenler; null when it cannot be read.</summary>
        public IReadOnlyList<IncomingItem>? Incoming { get; set; } = [InIncoming(Bearing, 7)];

        public int IncomingReads { get; private set; }

        /// <summary>The goods are counted in a unit that can be divided.</summary>
        public bool Fractions { get; init; }

        /// <summary>What a write leaves of it; it stays as it is when null.</summary>
        public Func<TransferDetail>? Written { get; set; }

        /// <summary>The server knows the key: it had written the step before.</summary>
        public bool Posted { get; set; }

        /// <summary>What a write is answered with instead of being written.</summary>
        public ApiResult? Answer { get; set; }

        public Task Gate { get; set; } = Task.CompletedTask;

        /// <summary>Whether the transfer can be read.</summary>
        public bool Reads { get; set; } = true;

        public int ReadCount { get; private set; }

        /// <summary>Every request that was sent, as it was.</summary>
        public List<object> Sent { get; } = [];

        public List<string> Queries { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        public string Address => navigation.Uri;

        /// <summary>The transfer as the last read gave it.</summary>
        public TransferDetail Shown { get; private set; } = null!;

        public async Task ShowAsync<T>(Dictionary<string, object?>? parameters = null) where T : IComponent
        {
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            root = await Screen.ShowAsync<T>(parameters ?? []);
        }

        public Task OpenAsync() => ShowAsync<TransferDetailPage>(new() { [nameof(TransferDetailPage.Id)] = Now.Header.Id });

        /// <summary>The page with the step's window open and filled; returns the transfer as the step leaves it.</summary>
        public async Task<TransferDetail> TypedAsync(string step)
        {
            Now = step switch
            {
                "Araç çıktı" or "Rafa geri al" => Picked(),
                "Transferi iptal et" => Of(TransferStatus.Preparing, outgoing: 0, sent: 0, received: 0),
                _ => OnTheWay() with { CanResolve = true, Surpluses = [Surplus(TransferSurplusState.Open)] },
            };
            Now = Now with
            {
                Goods = [.. Now.Goods.Select(g => g with { BaseUnitAllowsFraction = Fractions })],
                Held = [.. Now.Held.Select(h => h with { BaseUnitAllowsFraction = Fractions })],
            };
            await OpenAsync();
            await WindowOfAsync(step);
            switch (step)
            {
                case "Teslim al":
                    await Screen.TypeAsync("Gelen", "3");
                    return Now with
                    {
                        Lines = [Now.Lines[0] with { Received = 3, OnTheWay = 4 }, Now.Lines[1]],
                        Goods = [Now.Goods[0] with { Received = 3, OnTheWay = 2 }, Now.Goods[1]],
                    };
                case "Gönderende kalmış":
                    await BinAsync(Shelf);
                    await Screen.TypeAsync("Gerekçe", "Araca binmemiş");
                    await Screen.TypeAsync("Gönderende kalan", "3");
                    return Now with { Lines = [Now.Lines[0] with { Kept = 3, OnTheWay = 4 }, Now.Lines[1]], Goods = [Now.Goods[0] with { OnTheWay = 2 }, Now.Goods[1]] };
                case "Kayıp yaz":
                    await Screen.TypeAsync("Gerekçe", "Yolda düşmüş");
                    await Screen.TypeAsync("Kayıp (", "3");
                    return Now with { Lines = [Now.Lines[0] with { Lost = 3, OnTheWay = 4 }, Now.Lines[1]], Goods = [Now.Goods[0] with { OnTheWay = 2 }, Now.Goods[1]] };
                case "Fazla mal bildir":
                    await AddAsync(Bearing);
                    await Screen.TypeAsync("Fazla miktar", "3");
                    return Now with { Surpluses = [Surplus(TransferSurplusState.Open), .. Now.Surpluses] };
                case "Sevke ekle":
                    return Now with
                    {
                        Surpluses = [Now.Surpluses[0] with { State = TransferSurplusState.Added }],
                        Goods = [Now.Goods[0] with { Sent = 7, OnTheWay = 7 }, Now.Goods[1]],
                    };
                case "Reddet":
                    await Screen.TypeAsync("Gerekçe", "Bizden çıkmadı");
                    return Now with { Surpluses = [Now.Surpluses[0] with { State = TransferSurplusState.Rejected, Reason = "Bizden çıkmadı" }] };
                case "Rafa geri al":
                    await BinAsync(Shelf);
                    await BinAsync(Shelf, nth: 1);
                    await Screen.TypeAsync("Geri", "2");
                    return Now with
                    {
                        Lines = [Now.Lines[0] with { InOutgoing = 3 }, Now.Lines[1]],
                        Goods = [Now.Goods[0] with { InOutgoing = 3 }],
                        Held = [Now.Held[0] with { Quantity = 3 }],
                    };
                case "Transferi iptal et":
                    await Screen.TypeAsync("Gerekçe", "Yanlış lokasyon");
                    return Now with { Header = Now.Header with { Status = TransferStatus.Cancelled }, CancelReason = "Yanlış lokasyon" };
                default:
                    return OnTheWay() with { Header = Now.Header with { Status = TransferStatus.OnTheWay } };
            }
        }

        /// <summary>Opens a step's window; the page's own button is done only when the window closes, so it is not waited for.</summary>
        public async Task WindowOfAsync(string step)
        {
            _ = Screen.ClickAsync(step);
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 1);
        }

        /// <summary>What was sent is written: no window is left, and nothing was said besides opening the transfer (N-1).</summary>
        public async Task QuietlyClosedAsync()
        {
            await UntilAsync(() => Screen.Parts<MudDialogContainer>().Count == 0);
            Assert.Empty(Said);
        }

        /// <summary>The user goes to another page: the windows go with the address.</summary>
        public Task LeaveWindowsAsync() => Screen.LeaveAsync<MudDialogProvider>();

        /// <summary>The window's own button, drawn after the page's of the same name.</summary>
        public Task ConfirmAsync(string text) => Screen.ClickAsync(text, first: false);

        public Task BinAsync(BinInfo bin, int nth = 0) => Screen.RunAsync(() => Screen.Parts<BinPicker>()[nth].ValueChanged.InvokeAsync(bin));

        public Task AddAsync(Guid product) => Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().ValueChanged.InvokeAsync(
            new ProductStockForm(product, "RLM", "6205", true, Guid.NewGuid(), "Adet", false, [], true, false)));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task<string> WindowAsync() => Screen.HtmlAsync(windows);

        /// <summary>Another hand changed the transfer; waits until every screen of it has read it again.</summary>
        public async Task SignalAsync()
        {
            var (before, readers) = (ReadCount, 1 + Screen.Parts<MudDialog>().Count);
            Live.Send(new LiveSignal(LiveTopic.Transfers, [Bearing], [], [Source, Target], Now.Header.Id));
            await UntilAsync(() => ReadCount >= before + readers);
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

        private object ReadIncoming()
        {
            IncomingReads++;
            return Incoming is { } items
                ? ApiResult<IncomingGoods>.Success(new IncomingGoods(Source, "DEPO", DocumentRef.None, items))
                : ApiResult<IncomingGoods>.Failed(["Gelenler okunamadı."]);
        }

        private async Task<object> TransfersAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ITransfersClient.GetAsync) when !Reads:
                    return ApiResult<TransferDetail>.Failed(["Sunucuya ulaşılamadı."]);
                case nameof(ITransfersClient.GetAsync):
                    ReadCount++;
                    Shown = Now;
                    return ApiResult<TransferDetail>.Success(Now);
                case nameof(ITransfersClient.GetSlipAsync):
                    Assert.Equal([Now.Header.Id, Slip.Id], args);
                    return ApiResult<DispatchSlip>.Success(new DispatchSlip(
                        Slip.Id, Slip.Code, Slip.CreatedAt, "Ayşe", Now.Header.Code, "Rulman Ticaret A.Ş.", "DEPO", "Merkez Depo", "MAĞAZA", "Çarşı Mağaza",
                        [new DispatchSlipLine("RLM-1", "6205", "Sabit bilyalı rulman", "SKF", "L-7", "Kutulu", 7, "Adet")]));
                case nameof(ITransfersClient.ListAsync):
                    Queries.Add(((TransferQuery)args[0]!).ToQueryString());
                    return ApiResult<TransferPage>.Success(new TransferPage(1, [Now.Header]));
                case nameof(ITransfersClient.ListOutgoingAsync):
                    var waits = Now.Header.Status == TransferStatus.Preparing;
                    return ApiResult<OutgoingTransferPage>.Success(new OutgoingTransferPage(waits ? 1 : 0, waits
                        ? [new(Now.Header.Id, Now.Header.Code, Source, "DEPO", Target, "MAĞAZA", 7, [new(Bearing, "RLM-1", "6205", "Adet", Boxed, "Kutulu", 7)])]
                        : []));
            }

            Sent.Add(args[^1]!);
            await Gate;
            var plain = name is nameof(ITransfersClient.OpenAsync) or nameof(ITransfersClient.CancelAsync) or nameof(ITransfersClient.ReportSurplusAsync)
                or nameof(ITransfersClient.RejectSurplusAsync);
            if (Answer is { } refused)
            {
                return plain ? ApiResult<TransferDetail>.Failed(refused) : ApiResult<TransferOperationResult>.Failed(refused);
            }

            if (Written?.Invoke() is { } written)
            {
                Now = written with { Header = written.Header with { Id = Now.Header.Id } };
            }

            Shown = Now;
            return plain
                ? ApiResult<TransferDetail>.Success(Now)
                : ApiResult<TransferOperationResult>.Success(new TransferOperationResult(Now, new StockOperationResult(Guid.NewGuid(), Posted, []))
                {
                    Slip = name == nameof(ITransfersClient.DispatchAsync) ? Now.Slips.SingleOrDefault() : null,
                });
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    /// <summary>Goes where a page sends the user, without a browser.</summary>
    internal sealed class Navigation : NavigationManager
    {
        public Navigation() => Initialize("https://localhost/", "https://localhost/");

        protected override void NavigateToCore(string uri, NavigationOptions options) => _ = GoAsync(uri);

        protected override void SetNavigationLockState(bool value)
        {
        }

        /// <summary>A page with something unsaved is asked first, as in the browser.</summary>
        private async Task GoAsync(string uri)
        {
            if (await NotifyLocationChangingAsync(uri, null, isNavigationIntercepted: false))
            {
                Uri = ToAbsoluteUri(uri).AbsoluteUri;
                NotifyLocationChanged(isInterceptedLink: false);
            }
        }
    }
}
