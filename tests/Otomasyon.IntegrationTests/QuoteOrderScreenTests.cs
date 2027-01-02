using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Crm;
using Otomasyon.Web.Ui.Parties;
using Otomasyon.Web.Ui.Preferences;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>"Siparişe çevir", "Tamamla" and the orders on the page of a quote, drawn whole (CRM-07).</summary>
public sealed class QuoteOrderScreenTests
{
    private const string Open = "Siparişe çevir";
    private const string Send = "Siparişi aç";
    private const string Stale = "Teklif bu arada değişti; son haline bakıp yeniden deneyin.";
    private const string InDoubt = "Son sipariş denemenizin yanıtı gelmedi; sipariş açılmış olabilir.";
    private const string NewsOfPage = "denemenizden sonra bu tekliften MS-000001 siparişi açıldı (Ayşe Kaya): 4 Adet RLM-1 6204 2RS.";
    private static readonly Guid Id = Guid.NewGuid();
    private static readonly Guid Party = Guid.NewGuid();
    private static readonly Guid Piece = Guid.NewGuid();
    private static readonly Guid Branch = Guid.NewGuid();
    private static readonly Guid Card = Guid.NewGuid();
    private static readonly DateTimeOffset Now = new(2027, 1, 1, 11, 30, 0, TimeSpan.Zero);

    private static readonly QuoteLineInfo Other = Line("RLM-9", "Muadil", 10, 4, "USD") with { OpenQuantity = null };
    private static readonly QuoteLineInfo Bearing = Line("RLM-1", "6204 2RS", 10, 5, "TRY") with { Alternatives = [Other] };
    private static readonly QuoteLineInfo Bush = Line(null, "Özel burç", 2, 9, "TRY") with { ProductId = null };

    private static readonly string[] Rights =
        [CrmPermissions.QuotesView, CrmPermissions.QuotesManage, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceView, PartiesPermissions.PartiesView];

    [Fact]
    public async Task The_whole_quote_goes_as_it_is_offered_and_the_page_shows_its_order()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        var window = await desk.WindowAsync();
        Assert.All(["6204 2RS", "Net 5,00 TL / Adet", "Alternatif:", "Net 4,00 USD / Adet", "Açık: 10 Adet", "50,00 TL", "Başına “Teklif TK-000001 / R1” yazılır."],
            text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.DoesNotContain("aday", window, StringComparison.Ordinal);
        Assert.DoesNotContain("geçerliliği", window, StringComparison.Ordinal);

        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();

        var sent = Assert.Single(desk.Sent);
        Assert.Equal((Branch, null, false, null, 1), (sent.BranchId, sent.DeliveryDate, sent.Urgent, sent.Note, sent.RowVersion![0]));
        Assert.Equal([new(Bearing.Id, 10)], sent.Lines!);
        Assert.False(string.IsNullOrEmpty(sent.IdempotencyKey));
        Assert.Equal(["MS-000001 siparişi açıldı."], desk.Toasts);
        var html = await desk.HtmlAsync();
        Assert.All([$"/siparisler/{desk.Stored.Orders[0].OrderId}", "MS-000001", "Açık · R1", "10 Adet · RLM-1 6204 2RS · 5,00 TL"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Empty(desk.Screen.Buttons(Open)); // nothing is open any more
    }

    /// <summary>Sent while the browser still keeps the choice of another location: the order is for that one (SOLID-10).</summary>
    [Fact]
    public async Task An_order_sent_while_the_choice_is_still_kept_is_for_the_location_chosen()
    {
        var shop = Guid.NewGuid();
        await using var desk = new Desk(Rights) { Second = shop };
        desk.Store.Kept.Add(Branch.ToString());
        await desk.OpenAsync();
        desk.Store.Writing = new TaskCompletionSource().Task;
        _ = desk.Screen.RunAsync(() => desk.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(shop));
        await desk.Screen.ClickAsync(Send);

        Assert.Equal(shop, Assert.Single(desk.Sent).BranchId);
    }

    /// <summary>Refused for the location just chosen, the first one or another: the message at its box stays when the shelves, which the window does not need, come after it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_refused_location_stays_said_when_its_shelves_come(bool first)
    {
        var (shop, shelves) = (Guid.NewGuid(), new TaskCompletionSource());
        await using var desk = new Desk(Rights) { Second = shop };
        if (!first)
        {
            desk.Store.Kept.Add(Branch.ToString());
        }

        desk.Answers.Enqueue(() => desk.Refuse("branchId", "Bu lokasyonda sipariş açamazsınız."));
        await desk.OpenAsync(located: !first);
        desk.Shelves = shelves.Task;
        var choosing = desk.Screen.RunAsync(() => desk.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(shop));
        await desk.Screen.ClickAsync(Send);
        shelves.SetResult();
        await choosing;

        Assert.Contains("Bu lokasyonda sipariş açamazsınız.", await desk.WindowAsync(), StringComparison.Ordinal);
    }

    /// <summary>What the server said of the location before is not said of the one chosen instead, from the choice on.</summary>
    [Fact]
    public async Task A_refused_location_is_forgotten_as_soon_as_another_one_is_chosen()
    {
        const string said = "Bu lokasyonda sipariş açamazsınız.";
        var shop = Guid.NewGuid();
        await using var desk = new Desk(Rights) { Second = shop };
        desk.Store.Kept.Add(Branch.ToString());
        desk.Answers.Enqueue(() => desk.Refuse("branchId", said));
        await desk.OpenAsync();
        await desk.Screen.ClickAsync(Send);
        Assert.Contains(said, await desk.WindowAsync(), StringComparison.Ordinal);

        desk.Shelves = new TaskCompletionSource().Task;
        _ = desk.Screen.RunAsync(() => desk.Screen.Parts<MudSelect<Guid?>>().Single(s => s.Label == "Lokasyon").ValueChanged.InvokeAsync(shop));
        Assert.DoesNotContain(said, await desk.WindowAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_part_of_an_alternative_goes_with_what_was_typed()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush with { OrderProductId = Card, OrderProductCode = "RLM-7" }) };
        await desk.OpenAsync();
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudRadioGroup<Guid>>().Single().ValueChanged.InvokeAsync(Other.Id));
        await desk.Screen.TypeAsync("Miktar (Adet)", "2,5");
        Assert.Contains("18,00 TL · 10,00 USD", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.TakeAsync(1, false);
        await desk.Screen.TypeAsync("Sipariş notu", " Acele ");
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudCheckBox<bool>>().Single(b => b.Label == "Acil").ValueChanged.InvokeAsync(true));
        await desk.DeliverAsync(new DateTime(2027, 1, 5));
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();

        var sent = Assert.Single(desk.Sent);
        Assert.Equal((new DateOnly(2027, 1, 5), true, "Acele"), (sent.DeliveryDate, sent.Urgent, sent.Note));
        Assert.Equal([new(Other.Id, 2.5m)], sent.Lines!);
    }

    /// <summary>Nothing goes out that is not there, nobody could read, or has no card.</summary>
    [Fact]
    public async Task What_is_wrong_is_said_at_its_box_before_anything_is_sent()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        await desk.OpenAsync();
        foreach (var (typed, said) in new[] { ("10,5", "En çok 10 Adet sipariş edilebilir."), ("", "Miktar yazın."), ("0", "Miktar yazın."), ("beş", TypedNumber.NotANumberMessage) })
        {
            await desk.Screen.TypeAsync("Miktar (Adet)", typed);
            await desk.Screen.ClickAsync(Send);
            Assert.Contains(said, await desk.WindowAsync(), StringComparison.Ordinal);
        }

        await desk.Screen.TypeAsync("Miktar (Adet)", "10");
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.Contains("düzeltilecek yer: Satır 2.", window, StringComparison.Ordinal);
        Assert.Contains("Sipariş için önce stok kartını seçin.", window, StringComparison.Ordinal);

        await desk.Screen.ClickAsync("Hepsini bırak");
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("En az bir kalem seçin.", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.Empty(desk.Sent);
    }

    /// <summary>Review 07, M-1: the refusal moved the version, and the corrected form goes with the new one.</summary>
    [Fact]
    public async Task After_a_refusal_the_corrected_form_goes_with_the_version_of_now()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush with { OrderProductId = Card }) };
        desk.Answers.Enqueue(() => desk.Refuse("lines[0].quantity", "Pasif karta yeni mal gelmez: en çok 3 istenebilir."));
        desk.Answers.Enqueue(() => desk.Refuse("lines[0].lineId", "Aynı kart iki satırda farklı fiyatla seçildi; ayrı siparişlere çevirin."));
        desk.Answers.Enqueue(() => desk.Refuse("deliveryDate", "Teslim tarihi geçmiş olamaz."));
        await desk.OpenAsync();
        await desk.TakeAsync(0, false);
        await desk.TakeAsync(0, true);
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.TypeAsync("Sipariş notu", "Acele");
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.All(["Pasif karta yeni mal gelmez", "Acele"], text => Assert.Contains(text, window, StringComparison.Ordinal));

        await desk.Screen.TypeAsync("Miktar (Adet)", "3");
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Aynı kart iki satırda", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Teslim tarihi geçmiş olamaz.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();

        Assert.Equal([1, 2, 3, 4], desk.Sent.Select(s => (int)s.RowVersion![0]));
        Assert.Equal([4m, 3m, 3m, 3m], desk.Sent.Select(s => s.Lines![0].Quantity));
        Assert.All(desk.Sent, s => Assert.Equal("Acele", s.Note));
        Assert.Equal([false, true, true], desk.Sent.Zip(desk.Sent.Skip(1)).Select(p => p.First.IdempotencyKey == p.Second.IdempotencyKey)); // the same form keeps its key
    }

    /// <summary>Somebody else took a part: the untouched quantity follows, the typed one stays and is checked.</summary>
    [Fact]
    public async Task A_stale_form_shows_what_is_open_now_and_keeps_what_was_typed()
    {
        var second = Line("RLM-2", "6205", 8, 7, "TRY");
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, second) };
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "9", nth: 0);
        desk.Stored = desk.Stored with { RowVersion = [7], Current = desk.Stored.Current with { Lines = [Bearing with { OpenQuantity = 6 }, second with { OpenQuantity = 5 }] } };
        await desk.SignalAsync(html => html.Contains("data-label=\"Açık\">6<", StringComparison.Ordinal));
        Assert.Contains("Açık: 10 Adet", await desk.WindowAsync(), StringComparison.Ordinal); // the window is the user's until it is sent
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.ClickAsync(Send);

        var window = await desk.WindowAsync();
        Assert.All(["Teklif bu arada değişti (Satır 1, Satır 2).", "yazdıklarınız duruyor", "Açık: 6 Adet", "Açık: 5 Adet"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.DoesNotContain("yeniden deneyin", window, StringComparison.Ordinal); // the window has read it again itself
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("En çok 6 Adet sipariş edilebilir.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.TypeAsync("Miktar (Adet)", "6", nth: 0);
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal([6m, 5m], desk.Sent[^1].Lines!.Select(l => l.Quantity));
    }

    /// <summary>The same form goes again under its key; a changed one is another order.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task After_a_lost_answer_the_same_form_keeps_its_key(bool changed)
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(Lost);
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "6");
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("ikinci bir sipariş açılmaz", await desk.WindowAsync(), StringComparison.Ordinal);
        if (changed)
        {
            await desk.Screen.TypeAsync("Miktar (Adet)", "5");
        }

        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal(!changed, desk.Sent[0].IdempotencyKey == desk.Sent[1].IdempotencyKey);
        Assert.Equal([1, 1], desk.Sent.Select(s => (int)s.RowVersion![0]));
    }

    /// <summary>The answer is lost, but the quote read again has the order: it is not sent twice.</summary>
    [Fact]
    public async Task After_a_lost_answer_the_quote_itself_says_that_the_order_was_made()
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(() =>
        {
            desk.Make(desk.Sent[^1]);
            return Lost();
        });
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "6");
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Single(desk.Sent);
        Assert.Equal(["MS-000001 siparişi açıldı."], desk.Toasts);
    }

    /// <summary>Cut on the server: the same form completes it, and another form waits for "Tamamla".</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_that_was_cut_is_completed_by_the_same_form_only(bool changed)
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(() =>
        {
            desk.Make(desk.Sent[^1], pending: true);
            return Lost();
        });
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "6");
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Sipariş yarım kaldı.", await desk.WindowAsync(), StringComparison.Ordinal);
        if (!changed)
        {
            desk.Answers.Enqueue(desk.Finish);
            await desk.Screen.ClickAsync(Send);
            await desk.ClosedAsync();
            Assert.Equal(desk.Sent[0].IdempotencyKey, desk.Sent[1].IdempotencyKey);
            return;
        }

        await desk.Screen.TypeAsync("Miktar (Adet)", "5");
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("“Tamamla”ya basın", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.True(desk.Screen.Button(Send).Disabled);
    }

    /// <summary>
    /// The first answer and the read after it were both lost, and the form was changed: the order that is there is told, and nothing leads
    /// to a second one. Only who chooses a line again orders of the rest.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_order_found_later_is_told_and_another_one_is_a_choice_of_its_own(bool amount)
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "6");
        await desk.Screen.ClickAsync(Send);
        desk.Unreadable = false;
        await (amount ? desk.Screen.TypeAsync("Miktar (Adet)", "4") : desk.DeliverAsync(new DateTime(2027, 1, 5)));
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.All(["önceki denemeniz MS-000001 siparişini açmış: 6 Adet RLM-1 6204 2RS.", "bu siparişe girmedi"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.All(["yeniden basın", "bu arada değişti", "duruyor"], text => Assert.DoesNotContain(text, window, StringComparison.Ordinal));

        // Whoever presses once more without reading orders nothing.
        await desk.Screen.ClickAsync(Send);
        window = await desk.WindowAsync();
        Assert.All(["En az bir kalem seçin.", "önceki denemeniz MS-000001"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.Equal(2, desk.Sent.Count);

        await desk.TakeAsync(0, true);
        Assert.Contains("Açık: 4 Adet", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal([new(Bearing.Id, 4)], desk.Sent[2].Lines!);
        Assert.Equal(3, desk.Sent.Select(s => s.IdempotencyKey).Distinct().Count());
    }

    /// <summary>
    /// The window is left while nobody knows, and the page cannot read either. Opened again it knows nothing of the first try: the order
    /// is told all the same, and who follows the window orders nothing twice.
    /// </summary>
    [Theory]
    [InlineData("4")]
    [InlineData("3")]
    public async Task After_the_window_was_left_in_doubt_a_new_one_tells_the_order_too(string again)
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        await desk.LeaveAsync();
        Assert.Contains(InDoubt, await desk.HtmlAsync(), StringComparison.Ordinal);

        await desk.ReopenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", again);
        desk.Unreadable = false;
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.All(["MS-000001 siparişi açıldı (Ayşe Kaya): 4 Adet RLM-1 6204 2RS.", "Seçimleriniz kaldırıldı"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.All(["yeniden basın", "devam edin", "duruyor"], text => Assert.DoesNotContain(text, window, StringComparison.Ordinal));

        await desk.Screen.ClickAsync(Send);
        Assert.Contains("En az bir kalem seçin.", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.Equal(2, desk.Sent.Count);
        await desk.TakeAsync(0, true);
        Assert.Contains("30,00 TL", await desk.WindowAsync(), StringComparison.Ordinal); // what is left, not what was typed
        await desk.LeaveAsync();
        Assert.Contains(NewsOfPage, await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>No button of the page works before it has read what became of the try, and then it names the order above everything.</summary>
    [Fact]
    public async Task The_page_is_busy_until_it_has_read_what_became_of_the_order()
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        desk.Unreadable = false;
        desk.Reading = new();
        await desk.Screen.ClickAsync("Vazgeç");
        await desk.ClosedAsync();
        Assert.Contains(InDoubt, await desk.HtmlAsync(), StringComparison.Ordinal);
        Assert.All([Open, "Revize et", "Kapat"], text => Assert.True(desk.Screen.Button(text).Disabled));

        desk.Reading.SetResult();
        await desk.FreeAsync();
        var html = await desk.HtmlAsync();
        Assert.Contains(NewsOfPage, html, StringComparison.Ordinal);
        Assert.DoesNotContain(InDoubt, html, StringComparison.Ordinal);
    }

    /// <summary>A sign-in page in the place of the quote (guest Wi-Fi) breaks the read: the page works again all the same, and still warns.</summary>
    [Fact]
    public async Task A_read_that_breaks_does_not_leave_the_page_busy()
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        desk.Garbled = true;
        await desk.LeaveAsync();
        Assert.Contains(InDoubt, await desk.HtmlAsync(), StringComparison.Ordinal);

        (desk.Garbled, desk.Unreadable) = (false, false);
        await desk.SignalAsync(html => html.Contains(NewsOfPage, StringComparison.Ordinal));
    }

    /// <summary>A window closed without a doubt leaves the page free while it reads: that read does not end what the user began meanwhile.</summary>
    [Fact]
    public async Task The_read_after_a_closed_window_does_not_release_another_action()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        var reading = desk.Reading = new();
        await desk.Screen.ClickAsync("Vazgeç");
        await desk.ClosedAsync();
        await desk.FreeAsync();
        _ = desk.Screen.RunAsync(() => desk.Screen.Button("Revize et").OnClick.InvokeAsync(new()));
        await desk.AskedAsync();
        Assert.True(desk.Screen.Button(Open).Disabled);

        reading.SetResult();
        await desk.Screen.RunAsync(() => Task.CompletedTask);
        await Task.Delay(100, TestContext.Current.CancellationToken);
        await desk.HtmlAsync();
        Assert.True(desk.Screen.Button(Open).Disabled);
    }

    /// <summary>Once the quote has moved on, the lost try cannot come any more: later orders are not laid to it.</summary>
    [Fact]
    public async Task An_order_after_the_lost_one_was_found_is_not_named_with_it()
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        desk.Unreadable = false;
        await desk.LeaveAsync();
        Assert.Contains(NewsOfPage, await desk.HtmlAsync(), StringComparison.Ordinal);

        desk.Make(desk.Sent[0] with { Lines = [desk.Sent[0].Lines![0] with { Quantity = 1m }] });
        await desk.SignalAsync(html => html.Contains("MS-000002", StringComparison.Ordinal));
        var html = await desk.HtmlAsync();
        Assert.Contains(NewsOfPage, html, StringComparison.Ordinal);
        Assert.DoesNotContain("MS-000002 siparişi açıldı", html, StringComparison.Ordinal);
    }

    /// <summary>The try may still be on its way when the page reads: an order that comes later is named as well, also when it was cut before.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_that_comes_after_the_page_was_read_is_named(bool cut)
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(Lost);
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        await desk.LeaveAsync();
        Assert.DoesNotContain(InDoubt, await desk.HtmlAsync(), StringComparison.Ordinal); // it could be read

        desk.Make(desk.Sent[0], pending: cut);
        if (cut)
        {
            await desk.SignalAsync(html => html.Contains("Yarım kalan bir sipariş var", StringComparison.Ordinal));
            desk.Answers.Enqueue(desk.Finish);
            await desk.Screen.ClickAsync("Tamamla");
        }

        await desk.SignalAsync(html => html.Contains(NewsOfPage, StringComparison.Ordinal));
    }

    /// <summary>The page reads behind the window, and the quote changes once more: what the user could not see is still said when the window is left.</summary>
    [Fact]
    public async Task What_the_page_read_behind_the_window_is_said_when_it_is_left()
    {
        await using var desk = new Desk(Rights);
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        desk.Unreadable = false;
        await desk.SignalAsync(html => html.Contains("data-label=\"Açık\">6<", StringComparison.Ordinal));
        desk.Stored = desk.Stored with { RowVersion = [9], PartyTitle = "Çelik Rulman A.Ş." };
        await desk.SignalAsync(html => html.Contains("A.Ş.", StringComparison.Ordinal));
        desk.Unreadable = true;
        await desk.LeaveAsync();
        Assert.Contains(NewsOfPage, await desk.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The first try never arrived; the second did, and its answer ends the doubt.</summary>
    [Fact]
    public async Task An_order_that_was_answered_ends_the_doubt()
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(() =>
        {
            desk.Unreadable = true;
            return Lost();
        });
        await desk.OpenAsync();
        await desk.Screen.ClickAsync(Send);
        await desk.LeaveAsync();
        Assert.Contains(InDoubt, await desk.HtmlAsync(), StringComparison.Ordinal);
        await desk.ReopenAsync();
        desk.Unreadable = false;
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        await desk.FreeAsync();
        var html = await desk.HtmlAsync();
        Assert.All([InDoubt, "denemenizden sonra"], text => Assert.DoesNotContain(text, html, StringComparison.Ordinal));
        Assert.Equal(["MS-000001 siparişi açıldı."], desk.Toasts);
    }

    /// <summary>Somebody else orders while the window is open: their order is named, by sending and by tying a card, and nothing stays chosen.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_order_of_somebody_else_is_named_and_nothing_stays_chosen(bool tying)
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        desk.Make(new(null, null, Branch, [new(Bearing.Id, 6)]));
        if (tying)
        {
            desk.Ties.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
            await desk.PickAsync(Card);
        }
        else
        {
            await desk.TakeAsync(1, false);
            desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
            await desk.Screen.ClickAsync(Send);
        }

        Assert.Contains("Bu arada bu tekliften MS-000001 siparişi açıldı (Ayşe Kaya): 6 Adet", await desk.WindowAsync(), StringComparison.Ordinal);
        var sent = desk.Sent.Count;
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("En az bir kalem seçin.", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.Equal(sent, desk.Sent.Count);
    }

    /// <summary>The lines of a new revision come chosen: not when an order was made before it.</summary>
    [Fact]
    public async Task A_revision_after_an_order_lists_its_lines_without_a_choice()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        desk.Make(new(null, null, Branch, [new(Bearing.Id, 6)]));
        desk.Stored = desk.Stored with { Current = desk.Stored.Current with { No = 2, Lines = [Line("RLM-1", "6204 2RS", 4, 5, "TRY")] } };
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.All(["MS-000001 siparişi açıldı", "Bu arada R2 açıldı; kalemler yeniden listelendi."], text => Assert.Contains(text, window, StringComparison.Ordinal));
        await desk.Screen.ClickAsync(Send);
        Assert.Single(desk.Sent);
        await desk.TakeAsync(0, true);
        Assert.Contains("Açık: 4 Adet", await desk.WindowAsync(), StringComparison.Ordinal);
    }

    /// <summary>The quote is read again by tying a card too: that read must not pass over the order.</summary>
    [Fact]
    public async Task An_order_found_while_a_card_is_tied_is_told_as_well()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        desk.LoseAfterMaking();
        await desk.OpenAsync();
        await desk.TakeAsync(1, false);
        await desk.Screen.TypeAsync("Miktar (Adet)", "6");
        await desk.Screen.ClickAsync(Send);
        desk.Answers.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("son hali okunamadı", await desk.WindowAsync(), StringComparison.Ordinal);
        desk.Unreadable = false;
        desk.Ties.Enqueue(() => ApiResult<QuoteDetail>.Failed([Stale]));
        await desk.TakeAsync(1, true);
        await desk.PickAsync(Card);

        Assert.Contains("önceki denemeniz MS-000001", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        Assert.Equal(2, desk.Sent.Count);
    }

    /// <summary>Everything a form can say is found again in the order it made.</summary>
    [Fact]
    public async Task A_lost_form_with_a_note_a_date_an_alternative_and_two_lines_is_found()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush with { OrderProductId = Card, OrderProductCode = "RLM-7" }) };
        desk.Answers.Enqueue(() =>
        {
            desk.Make(desk.Sent[^1]);
            return Lost();
        });
        await desk.OpenAsync();
        await desk.Screen.RunAsync(() => desk.Screen.Parts<MudRadioGroup<Guid>>().Single().ValueChanged.InvokeAsync(Other.Id));
        await desk.Screen.TypeAsync("Miktar (Adet)", "2,5");
        await desk.Screen.TypeAsync("Sipariş notu", " Acele ");
        await desk.DeliverAsync(new DateTime(2027, 1, 5));
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal([new(Other.Id, 2.5m), new(Bush.Id, 2)], Assert.Single(desk.Sent).Lines!);
        Assert.Equal(["MS-000001 siparişi açıldı."], desk.Toasts);
    }

    /// <summary>With ten lines, or on a phone, the message at the box is out of sight: the place is named where the button is.</summary>
    [Theory]
    [InlineData("lines[1].lineId", false, "Satır 2", "Aynı kart iki satırda farklı fiyatla seçildi.")]
    [InlineData("lines[0].quantity", false, "Satır 1", "Pasif karta yeni mal gelmez.")]
    [InlineData("lines[1].productId", true, "Satır 2", "Seri takipli kart sipariş edilemez.")]
    [InlineData("deliveryDate", true, "Teslim tarihi", "Teslim tarihi geçmiş olamaz.")]
    [InlineData("branchId", true, "Lokasyon", "Bu lokasyonda sipariş açamazsınız.")]
    [InlineData("note", false, "Sipariş notu", "Not uzun.")]
    public async Task What_the_server_refuses_is_named_above_the_buttons(string field, bool moved, string place, string message)
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush with { OrderProductId = Card, OrderProductCode = "RLM-7" }) };
        desk.Answers.Enqueue(() => desk.Refuse(field, message, moved));
        await desk.OpenAsync();
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.Contains(message, window, StringComparison.Ordinal);
        Assert.Contains($"Sipariş açılmadı; düzeltilecek yer: {place}.", window, StringComparison.Ordinal);
        Assert.DoesNotContain("yeniden basın", window, StringComparison.Ordinal); // as it is, it would be refused again
    }

    /// <summary>An answer nobody could read: the window keeps the key that finds the order again, so the page is not to be loaded anew.</summary>
    [Fact]
    public async Task After_an_unreadable_answer_the_order_is_to_be_sent_again_from_its_window()
    {
        await using var desk = new Desk(Rights);
        var unreadable = ApiResult<QuoteDetail>.Failed(await ApiHttpTests.AnsweredAsync(System.Net.HttpStatusCode.OK, "<html>Misafir ağı</html>"));
        desk.Answers.Enqueue(() => unreadable);
        await desk.OpenAsync();
        await desk.Screen.ClickAsync(Send);

        var window = await desk.WindowAsync();
        Assert.All(["Sunucudan okunabilir bir yanıt gelmedi.", "Formu değiştirmeden yeniden basın"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.DoesNotContain("Sayfayı yenileyin", window, StringComparison.Ordinal);
    }

    /// <summary>The same where a card is tied: the window keeps what was typed, so its line does not ask to load the page anew either.</summary>
    [Fact]
    public async Task After_an_unreadable_answer_to_a_card_the_line_does_not_ask_to_load_the_page_anew()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        var unreadable = ApiResult<QuoteDetail>.Failed(await ApiHttpTests.AnsweredAsync(System.Net.HttpStatusCode.OK, "<html>Misafir ağı</html>"));
        desk.Ties.Enqueue(() => unreadable);
        await desk.OpenAsync();
        await desk.PickAsync(Card);

        var window = await desk.WindowAsync();
        Assert.Contains("Sunucudan okunabilir bir yanıt gelmedi.", window, StringComparison.Ordinal);
        Assert.DoesNotContain("Sayfayı yenileyin", window, StringComparison.Ordinal);
    }

    /// <summary>The library gives no day for a text it cannot read: the order would go without the day the window shows.</summary>
    [Theory]
    [InlineData("32.01.2027")]
    [InlineData("5.1.2027")]
    public async Task A_delivery_day_nobody_can_read_stops_the_order(string typed)
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        foreach (var before in new[] { string.Empty, "04.01.2027" })
        {
            await desk.Screen.TypeAsync("Teslim tarihi", before);
            await desk.Screen.TypeAsync("Teslim tarihi", typed);
            await desk.Screen.ClickAsync(Send);
            Assert.Empty(desk.Sent);
            Assert.Contains("Tarih okunamadı", await desk.WindowAsync(), StringComparison.Ordinal);
        }

        await desk.Screen.TypeAsync("Teslim tarihi", "05.01.2027");
        Assert.DoesNotContain("Tarih okunamadı", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal(new DateOnly(2027, 1, 5), Assert.Single(desk.Sent).DeliveryDate);
    }

    [Fact]
    public async Task What_was_refused_of_a_box_is_forgotten_with_its_change()
    {
        await using var desk = new Desk(Rights);
        desk.Answers.Enqueue(() => desk.Refuse("deliveryDate", "Gün olmaz."));
        desk.Answers.Enqueue(() => desk.Refuse("note", "Not olmaz."));
        await desk.OpenAsync();
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Gün olmaz.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.DeliverAsync(new DateTime(2027, 1, 5));
        Assert.DoesNotContain("Gün olmaz.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Not olmaz.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.Screen.TypeAsync("Sipariş notu", "Başka");
        Assert.DoesNotContain("Not olmaz.", await desk.WindowAsync(), StringComparison.Ordinal);
    }

    /// <summary>Another card or a smaller quantity in one line of many is found by nobody who is not told where.</summary>
    [Fact]
    public async Task The_lines_that_others_changed_are_named()
    {
        var (second, third) = (Line("RLM-2", "6205", 8, 7, "TRY"), Line("RLM-3", "6206", 3, 7, "TRY"));
        var bush = Bush with { OrderProductId = Card, OrderProductCode = "RLM-7" };
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, second, bush, third) };
        await desk.OpenAsync();
        desk.Answers.Enqueue(() =>
        {
            desk.Stored = desk.Stored with { RowVersion = [7], Current = desk.Stored.Current with { Lines = [Bearing, second with { OpenQuantity = 0 }, bush with { OrderProductId = Guid.NewGuid() }, third] } };
            return ApiResult<QuoteDetail>.Failed([Stale]);
        });
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Teklif bu arada değişti (Satır 2: açığı kalmadı, Satır 3).", await desk.WindowAsync(), StringComparison.Ordinal);
    }

    /// <summary>Somebody else tied the same card, and changed another line before: that is not one's own success.</summary>
    [Fact]
    public async Task A_tie_refused_as_old_says_what_changed_even_when_the_card_is_the_same()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        await desk.OpenAsync();
        desk.Ties.Enqueue(() =>
        {
            desk.Stored = desk.Stored with { Current = desk.Stored.Current with { Lines = [Bearing with { OpenQuantity = 3 }, Bush] } };
            desk.Tie(Card);
            return ApiResult<QuoteDetail>.Failed([Stale]);
        });
        await desk.PickAsync(Card);
        var window = await desk.WindowAsync();
        Assert.All(["Teklif bu arada değişti (Satır 1, Satır 2).", "RLM-7"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        Assert.Empty(desk.Screen.Parts<ProductPicker>());
    }

    /// <summary>A wrong scan is written at once, so it is taken off again here too.</summary>
    [Fact]
    public async Task A_card_is_untied_again()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush with { OrderProductId = Card, OrderProductCode = "RLM-7" }) };
        desk.Ties.Enqueue(() =>
        {
            desk.Tie(null);
            return ApiResult<QuoteDetail>.Success(desk.Stored);
        });
        await desk.OpenAsync();
        await desk.Screen.ClickAsync("Kart bağını kaldır");
        Assert.Equal((Bush.Id, null), (desk.Tied.Single().Line, desk.Tied.Single().Request.ProductId));
        Assert.DoesNotContain("RLM-7", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.Single(desk.Screen.Parts<ProductPicker>());
        await desk.Screen.ClickAsync(Send);
        Assert.Contains("Sipariş için önce stok kartını seçin.", await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.Empty(desk.Sent);
    }

    /// <summary>The sentence for a customer nobody could read would come and go again on every quote.</summary>
    [Fact]
    public async Task Nothing_is_said_of_a_candidate_while_the_customer_is_read()
    {
        await using var desk = new Desk(Rights) { Customer = new() };
        await desk.OpenAsync();
        Assert.DoesNotContain("aday", await desk.WindowAsync(), StringComparison.Ordinal);
        desk.Customer.SetResult();
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
    }

    [Fact]
    public async Task A_second_press_before_the_answer_sends_nothing()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        var held = desk.Hold();
        var button = desk.Screen.Button(Send);
        var first = desk.Screen.RunAsync(() => button.OnClick.InvokeAsync(new()));
        await desk.Screen.RunAsync(() => button.OnClick.InvokeAsync(new()));
        held.SetResult();
        await first;
        await desk.ClosedAsync();
        Assert.Single(desk.Sent);
    }

    [Fact]
    public async Task An_answer_after_the_page_was_left_says_nothing()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        var held = desk.Hold();
        var sending = desk.Screen.ClickAsync(Send);
        await desk.Screen.LeaveAsync<QuoteDetailPage>();
        held.SetResult();
        await sending;
        await desk.ClosedAsync();
        Assert.Empty(desk.Toasts);
    }

    /// <summary>The card is tied at once and the order goes with the version after it; a card that does not fit is refused at the line.</summary>
    [Fact]
    public async Task A_free_text_line_is_tied_to_a_card_in_the_window()
    {
        await using var desk = new Desk(Rights) { Stored = Quote(Bearing, Bush) };
        desk.Ties.Enqueue(() => desk.Refuse("productId", "Kart bu birimi kullanmıyor."));
        desk.Ties.Enqueue(() =>
        {
            desk.Tie(Card);
            return Lost();
        });
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "4");
        await desk.PickAsync(Card);
        Assert.Contains("Kart bu birimi kullanmıyor.", await desk.WindowAsync(), StringComparison.Ordinal);
        await desk.PickAsync(Card);
        var window = await desk.WindowAsync();
        Assert.Contains("RLM-7", window, StringComparison.Ordinal);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", window, StringComparison.Ordinal); // the quote says it was tied
        Assert.Empty(desk.Screen.Parts<ProductPicker>());

        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal([(Bush.Id, Card, 1), (Bush.Id, Card, 2)], desk.Tied.Select(t => (t.Line, t.Request.ProductId!.Value, (int)t.Request.RowVersion![0])));
        Assert.Equal([new(Bearing.Id, 4), new(Bush.Id, 2)], desk.Sent[0].Lines!);
        Assert.Equal(3, desk.Sent[0].RowVersion![0]);
    }

    [Theory]
    [InlineData(true, true, "Çelik Rulman aday müşteri; sipariş açılınca müşteri olur.")]
    [InlineData(false, true, "Cari aday müşteriyse sipariş açılınca müşteri olur.")]
    public async Task An_expired_quote_and_a_candidate_are_said_and_keep_nobody(bool seesParties, bool candidate, string said)
    {
        await using var desk = new Desk(seesParties ? Rights : [.. Rights.Except([PartiesPermissions.PartiesView])]) { Candidate = candidate };
        desk.Stored = desk.Stored with { Status = QuoteStatus.Expired, Expired = true, Current = desk.Stored.Current with { ValidUntil = new(2026, 12, 31) } };
        await desk.OpenAsync();
        var window = await desk.WindowAsync();
        Assert.Contains("Teklifin geçerliliği 31.12.2026 günü bitti.", window, StringComparison.Ordinal);
        Assert.Contains(said, window, StringComparison.Ordinal);
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Single(desk.Sent);
    }

    [Theory]
    [InlineData("closed", "Teklif kapatılmış")]
    [InlineData("revised", "Açık bir revizyon taslağı var; önce gönderin ya da silin.")]
    [InlineData("taken", "açık miktarı kalmadı")]
    public async Task What_became_of_the_quote_meanwhile_stops_the_window(string change, string said)
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        desk.Answers.Enqueue(() =>
        {
            desk.Stored = change switch
            {
                "closed" => desk.Stored with { CloseKind = QuoteCloseKind.Lost, RowVersion = [5] },
                "revised" => desk.Stored with { Current = desk.Stored.Current with { No = 2, SentAt = null }, DraftRevisionNo = 2, RowVersion = [5] },
                _ => desk.Stored with { Current = desk.Stored.Current with { Lines = [Bearing with { OpenQuantity = 0 }] }, RowVersion = [5] },
            };
            return ApiResult<QuoteDetail>.Failed([Stale]);
        });
        await desk.Screen.ClickAsync(Send);
        Assert.Contains(said, await desk.WindowAsync(), StringComparison.Ordinal);
        Assert.True(desk.Screen.Button(Send).Disabled);
    }

    /// <summary>The lines of R1 are not those of R2: what was typed for them cannot stay, and the window says so.</summary>
    [Fact]
    public async Task A_revision_sent_meanwhile_lists_its_own_lines()
    {
        await using var desk = new Desk(Rights);
        await desk.OpenAsync();
        await desk.Screen.TypeAsync("Miktar (Adet)", "3");
        await desk.Screen.TypeAsync("Sipariş notu", "Acele");
        var line = Line("RLM-1", "6204 2RS", 7, 6, "TRY");
        desk.Answers.Enqueue(() =>
        {
            desk.Stored = desk.Stored with { RowVersion = [5], Current = desk.Stored.Current with { No = 2, Lines = [line] } };
            return ApiResult<QuoteDetail>.Failed([Stale]);
        });
        await desk.Screen.ClickAsync(Send);
        var window = await desk.WindowAsync();
        Assert.All(["Bu arada R2 açıldı; kalemler yeniden listelendi.", "Açık: 7 Adet", "Acele"], text => Assert.Contains(text, window, StringComparison.Ordinal));
        await desk.Screen.ClickAsync(Send);
        await desk.ClosedAsync();
        Assert.Equal([new(line.Id, 7)], desk.Sent[^1].Lines!);
    }

    [Theory]
    [InlineData("all", 1)]
    [InlineData(CrmPermissions.QuotesManage, 0)]
    [InlineData(InventoryPermissions.ReservationsCreate, 0)]
    [InlineData(InventoryPermissions.PriceView, 0)]
    public async Task Ordering_and_completing_are_offered_only_with_all_three_rights(string missing, int offered)
    {
        await using var desk = new Desk([.. Rights.Except([missing])]);
        await desk.ShowAsync();
        Assert.Equal(offered, desk.Screen.Buttons(Open).Count);
        desk.Make(new(null, null, Branch, [new(Bearing.Id, 6)]), pending: true);
        await desk.SignalAsync(html => html.Contains("Yarım kalan bir sipariş var", StringComparison.Ordinal));
        Assert.Equal((0, offered), (desk.Screen.Buttons(Open).Count, desk.Screen.Buttons("Tamamla").Count));
    }

    [Theory]
    [InlineData("done")]
    [InlineData("lost")]
    [InlineData("refused")]
    public async Task An_order_that_was_cut_is_completed_from_the_page(string outcome)
    {
        await using var desk = new Desk(Rights);
        desk.Make(new(null, null, Branch, [new(Bearing.Id, 6)]), pending: true);
        var cut = desk.Stored.PendingOrder!.Id;
        desk.Answers.Enqueue(() =>
        {
            if (outcome == "refused")
            {
                desk.Stored = Quote(Bearing);
                return ApiResult<QuoteDetail>.Failed(["Yarım kalan sipariş tamamlanamadı: RLM-1: Kart pasif."]);
            }

            var done = desk.Finish();
            return outcome == "lost" ? Lost() : done;
        });
        await desk.ShowAsync();
        await desk.Screen.ClickAsync("Tamamla");

        Assert.Equal([cut], desk.Completed);
        Assert.Equal(outcome == "refused" ? [] : ["MS-000001 siparişi tamamlandı."], desk.Toasts);
        var html = await desk.HtmlAsync();
        Assert.Equal(outcome == "refused", html.Contains("tamamlanamadı: RLM-1", StringComparison.Ordinal));
        Assert.Empty(desk.Screen.Buttons("Tamamla"));
        Assert.Single(desk.Screen.Buttons(Open));
    }

    [Fact]
    public async Task The_page_shows_what_is_open_and_the_pdf_of_the_revision_on_the_screen()
    {
        await using var desk = new Desk([.. Rights, PartiesPermissions.PartiesDetails]);
        desk.Make(new(null, null, Branch, [new(Bearing.Id, 6)]));
        desk.Stored = desk.Stored with { Revisions = [new(1, new(2027, 1, 1), new(2027, 1, 31), Now, null), new(2, new(2027, 1, 1), new(2027, 1, 31), Now, null)], Current = desk.Stored.Current with { No = 2 } };
        desk.Old = Quote(Bearing with { OpenQuantity = null }).Current;
        var html = await desk.ShowAsync();
        Assert.Contains("data-label=\"Açık\">4<", html, StringComparison.Ordinal);
        Assert.Contains("href=\"/teklifler\"", html, StringComparison.Ordinal);
        Assert.Contains($"href=\"/cari-kartlar/{Party}\"", html, StringComparison.Ordinal);
        await desk.Screen.ClickAsync("PDF indir");

        await desk.Screen.RunAsync(() => desk.Screen.Parts<FacetChips<int>>().Single().SelectedChanged.InvokeAsync(1));
        Assert.DoesNotContain("data-label=\"Açık\"", await desk.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(desk.Screen.Buttons(Open)); // it would order of a revision that is not on the screen
        await desk.Screen.ClickAsync("PDF indir");
        Assert.Equal([2, 1], desk.Pdfs);
    }

    private static ApiResult<QuoteDetail> Lost() => ApiResult<QuoteDetail>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true });

    private static QuoteLineInfo Line(string? code, string text, decimal quantity, decimal net, string currency) =>
        new(Guid.NewGuid(), Guid.NewGuid(), code, text, null, quantity, Piece, "Adet", null, null, net, currency, 20m, null, null, false, []) { OpenQuantity = quantity };

    private static QuoteDetail Quote(params QuoteLineInfo[] lines) => new(
        Id, "TK-000001", Party, "Çelik Rulman", QuoteStatus.Sent, false, null, false, null, null, null, null, null, Now, "Ayşe Kaya",
        new(Id, 1, new(2027, 1, 1), new(2027, 1, 31), null, null, null, null, null, null, null, false, null, null, Now, "Ayşe Kaya", lines, [1]),
        [new(1, new(2027, 1, 1), new(2027, 1, 31), Now, "Ayşe Kaya")], [], [1]);

    private sealed class Desk : IAsyncDisposable
    {
        private HtmlRootComponent page;
        private HtmlRootComponent windows;
        private TaskCompletionSource? held;

        public Desk(params string[] permissions) => Screen = ComponentRenderer.CreateFor([.. permissions, InventoryPermissions.ReservationsView], services =>
        {
            services.AddCascadingValue(_ => Breakpoint.Lg);
            services.AddSingleton<TimeProvider>(new Standing());
            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton<IPreferenceStore>(Store);
            services.AddSingleton(Fake.Of<IPartiesClient>(async (_, _) =>
            {
                await (Customer?.Task ?? Task.CompletedTask);
                return ApiResult<PartySummary>.Success(
                    new(Party, "C-1", "Çelik Rulman", PartyKind.Company, null, null, null, null, null, !Candidate, false, true, Now, null, [1]) { IsCandidate = Candidate });
            }));
            services.AddSingleton(Fake.Of<IInventoryClient>(async (name, _) =>
            {
                await (name == nameof(IInventoryClient.GetBinsAsync) ? Shelves : Task.CompletedTask);
                return name switch
                {
                    nameof(IInventoryClient.GetBinBranchesAsync) => ApiResult<IReadOnlyList<BinBranchSummary>>.Success(
                        [new(Branch, "DEPO", "Ana Depo", true, 1, 1), .. Second is { } second ? [new BinBranchSummary(second, "MGZ", "Mağaza", true, 1, 1)] : Array.Empty<BinBranchSummary>()]),
                    nameof(IInventoryClient.GetStorageConditionsAsync) => ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]),
                    nameof(IInventoryClient.GetBinsAsync) => ApiResult<IReadOnlyList<BinInfo>>.Success([]),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => name == nameof(ISearchClient.GetCurrentDeviceAsync)
                ? Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["yok"])) : throw new NotSupportedException(name)));
            services.AddSingleton<IFileDownloader>(new NoDownloads());
            services.AddSingleton(Fake.Of<ICrmClient>(AnswerAsync));
        });

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        /// <summary>What the browser keeps of the chosen locations.</summary>
        public SlowStore Store { get; } = new();

        /// <summary>The shelves of a location.</summary>
        public Task Shelves { get; set; } = Task.CompletedTask;

        /// <summary>A location besides <see cref="Branch"/>.</summary>
        public Guid? Second { get; init; }

        public QuoteDetail Stored { get; set; } = Quote(Bearing);

        public QuoteRevisionInfo? Old { get; set; }

        public bool Candidate { get; init; }

        /// <summary>The customer is read once this is done.</summary>
        public TaskCompletionSource? Customer { get; init; }

        /// <summary>The quote cannot be read.</summary>
        public bool Unreadable { get; set; }

        /// <summary>What comes in the place of the quote is no answer of the server.</summary>
        public bool Garbled { get; set; }

        /// <summary>The quote is read once this is done.</summary>
        public TaskCompletionSource? Reading { get; set; }

        /// <summary>What the next orders and completions are answered with; then an order is made.</summary>
        public Queue<Func<ApiResult<QuoteDetail>>> Answers { get; } = [];

        public Queue<Func<ApiResult<QuoteDetail>>> Ties { get; } = [];

        public List<OrderQuoteRequest> Sent { get; } = [];

        public List<Guid> Completed { get; } = [];

        public List<(Guid Line, TieQuoteLineRequest Request)> Tied { get; } = [];

        public List<int> Pdfs { get; } = [];

        public IReadOnlyList<string> Toasts => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message ?? string.Empty)];

        public TaskCompletionSource Hold() => held = new();

        private byte[] Next() => [(byte)(Stored.RowVersion![0] + 1)];

        /// <summary>The server makes the order, or is cut before its end.</summary>
        public void Make(OrderQuoteRequest request, bool pending = false)
        {
            var all = Stored.Current.Lines.SelectMany(l => l.Alternatives.Prepend(l)).ToDictionary(l => l.Id);
            var order = new QuoteOrderInfo(
                Guid.NewGuid(), 1, pending ? QuoteOrderState.Pending : QuoteOrderState.Open, pending ? null : Guid.NewGuid(), pending ? null : $"MS-{Stored.Orders.Count + 1:000000}", request.BranchId, request.DeliveryDate,
                request.Urgent, "Teklif TK-000001 / R1" + (request.Note is null ? null : $" – {request.Note}"), Now, "Ayşe Kaya",
                [.. request.Lines!.Select(l => new QuoteOrderLineInfo(l.LineId, all[l.LineId].ProductId ?? Card, l.Quantity, all[l.LineId].NetPrice!.Value, all[l.LineId].Currency)
                {
                    Code = all[l.LineId].Code, Description = all[l.LineId].Description, UnitName = "Adet",
                })]);
            Stored = Stored with
            {
                RowVersion = Next(), Orders = [.. Stored.Orders, order],
                Current = Stored.Current with
                {
                    Lines = [.. Stored.Current.Lines.Select(l => l with
                    {
                        OpenQuantity = l.OpenQuantity - request.Lines!.Where(o => l.Alternatives.Prepend(l).Any(c => c.Id == o.LineId)).Sum(o => o.Quantity),
                    })],
                },
            };
        }

        public ApiResult<QuoteDetail> Finish()
        {
            Stored = Stored with { RowVersion = Next(), Orders = [.. Stored.Orders.Select(o => o with { State = QuoteOrderState.Open, OrderId = Guid.NewGuid(), OrderCode = "MS-000001" })] };
            return ApiResult<QuoteDetail>.Success(Stored);
        }

        /// <summary>The next order is made, but neither its answer nor the quote reaches the window.</summary>
        public void LoseAfterMaking() => Answers.Enqueue(() =>
        {
            Make(Sent[^1]);
            Unreadable = true;
            return Lost();
        });

        /// <summary>A refusal by the stock side moved the version, for the pending row came and went; one by the quote's own rules did not.</summary>
        public ApiResult<QuoteDetail> Refuse(string field, string message, bool moved = true)
        {
            Stored = moved ? Stored with { RowVersion = Next() } : Stored;
            return ApiResult<QuoteDetail>.Failed(new ApiResult { Errors = [message], Fields = new Dictionary<string, IReadOnlyList<string>> { [field] = [message] } });
        }

        public void Tie(Guid? card) => Stored = Stored with
        {
            RowVersion = Next(), Current = Stored.Current with { Lines = [.. Stored.Current.Lines.Select(l => l.ProductId is null ? l with { OrderProductId = card, OrderProductCode = card is null ? null : "RLM-7" } : l)] },
        };

        private async Task<object> AnswerAsync(string name, object?[] args)
        {
            switch (name)
            {
                case nameof(ICrmClient.GetQuoteAsync):
                    await (Reading?.Task ?? Task.CompletedTask);
                    return Garbled ? throw new System.Text.Json.JsonException() : Unreadable ? Lost() : ApiResult<QuoteDetail>.Success(Stored);
                case nameof(ICrmClient.GetQuoteRevisionAsync):
                    return ApiResult<QuoteRevisionInfo>.Success(Old!);
                case nameof(ICrmClient.GetQuotePdfAsync):
                    Pdfs.Add((int)args[1]!);
                    return ApiResult<ExcelFile>.Success(new("TK-000001.pdf", [1]));
                case nameof(ICrmClient.OrderQuoteAsync):
                    Sent.Add((OrderQuoteRequest)args[1]!);
                    if (held is { } gate)
                    {
                        held = null;
                        await gate.Task;
                    }

                    if (Answers.TryDequeue(out var answer))
                    {
                        return answer();
                    }

                    Make(Sent[^1]);
                    return ApiResult<QuoteDetail>.Success(Stored);
                case nameof(ICrmClient.CompleteQuoteOrderAsync):
                    Completed.Add((Guid)args[1]!);
                    return Answers.Dequeue()();
                case nameof(ICrmClient.TieQuoteLineAsync):
                    Tied.Add(((Guid)args[1]!, (TieQuoteLineRequest)args[2]!));
                    return Ties.Dequeue()();
                default:
                    throw new NotSupportedException(name);
            }
        }

        public async Task<string> ShowAsync()
        {
            await Screen.ShowAsync<MudPopoverProvider>([]);
            windows = await Screen.ShowAsync<MudDialogProvider>([]);
            page = await Screen.ShowAsync<QuoteDetailPage>(new() { [nameof(QuoteDetailPage.Id)] = Id });
            return await HtmlAsync();
        }

        /// <summary>Opens the window and waits until it can be sent.</summary>
        /// <param name="located">Without a location to start at the window waits for one.</param>
        public async Task OpenAsync(bool located = true)
        {
            await ShowAsync();
            await ReopenAsync(located);
        }

        public async Task ReopenAsync(bool located = true)
        {
            _ = Screen.RunAsync(() => Screen.Button(Open).OnClick.InvokeAsync(new()));
            await UntilAsync(async () => Screen.Buttons(Send) is [{ } send] && (located ? !send.Disabled : (await WindowAsync()).Contains("İşlem yapılacak lokasyonu seçin", StringComparison.Ordinal)));
        }

        /// <summary>"Vazgeç", and the page has read what it could.</summary>
        public async Task LeaveAsync()
        {
            await Screen.ClickAsync("Vazgeç");
            await ClosedAsync();
            await FreeAsync();
        }

        /// <summary>The page is not busy any more.</summary>
        public Task FreeAsync() => UntilAsync(() => Task.FromResult(Screen.Buttons("Kapat") is [{ Disabled: false }]));

        /// <summary>A question stands over the page.</summary>
        public Task AskedAsync() => UntilAsync(() => Task.FromResult(Screen.Parts<MudDialogContainer>().Count == 1));

        public Task ClosedAsync() => UntilAsync(() => Task.FromResult(Screen.Parts<MudDialogContainer>().Count == 0));

        public Task TakeAsync(int row, bool taken) => Screen.RunAsync(() => Screen.Parts<MudCheckBox<bool>>().Where(b => b.Label is null).ElementAt(row).ValueChanged.InvokeAsync(taken));

        public Task DeliverAsync(DateTime day) => Screen.RunAsync(() => Screen.Parts<MudDatePicker>().Single().DateChanged.InvokeAsync(day));

        public Task PickAsync(Guid card) => Screen.RunAsync(() => Screen.Parts<ProductPicker>().Single().Picked.InvokeAsync(card));

        public Task<string> HtmlAsync() => Screen.HtmlAsync(page);

        public Task<string> WindowAsync() => Screen.HtmlAsync(windows);

        public async Task SignalAsync(Func<string, bool> shown)
        {
            Live.Send(new LiveSignal(LiveTopic.Quotes, [], [], [], Id));
            await UntilAsync(async () => shown(await HtmlAsync()));
        }

        private static async Task UntilAsync(Func<Task<bool>> so)
        {
            for (var i = 0; i < 200 && !await so(); i++)
            {
                await Task.Delay(20, TestContext.Current.CancellationToken);
            }

            Assert.True(await so());
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        private sealed class NoDownloads : IFileDownloader
        {
            public Task DownloadAsync(string fileName, byte[] content, string contentType) => Task.CompletedTask;

            public Task OpenAsync(string contentType, Func<Task<ExcelFile?>> file) => file();
        }

        private sealed class Standing : TimeProvider
        {
            public override DateTimeOffset GetUtcNow() => Now;
        }
    }
}
