using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Pages.Counts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The full count on the screens (T2-10, K7 to K15), drawn whole over a fake server: its tab, its page for who counts and who
/// approves, and the count that goes on to the next place of it.
/// </summary>
public sealed class CountRoundScreenTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();
    private static readonly string[] Counter = [InventoryPermissions.CountsView, InventoryPermissions.CountsPerform];
    private static readonly string[] Approver = [.. Counter, InventoryPermissions.CountsApprove];

    private static CountRoundPlace At(string code, CountRoundPlaceState state = CountRoundPlaceState.NotCounted, BinKind kind = BinKind.Shelf) =>
        state == CountRoundPlaceState.NotCounted ? new(Guid.NewGuid(), code, kind, state, null, null, null)
            : new(Guid.NewGuid(), code, kind, state, "Ayşe", Guid.NewGuid(), $"SAY-{code}");

    /// <summary>One place of each state, in the order the server gives them.</summary>
    private static List<CountRoundPlace> Each() =>
    [
        At("AA01", CountRoundPlaceState.Counted), At("AA02", CountRoundPlaceState.Counting), At("AA03", CountRoundPlaceState.Pending),
        At("AA04", CountRoundPlaceState.EarlierPending), At("AA05"), At(BinAreas.IncomingCode, kind: BinKind.Incoming),
    ];

    [Fact]
    public void The_next_place_is_the_first_nobody_has_after_the_one_just_counted_and_then_from_the_start()
    {
        var places = Each();
        string? Next(IReadOnlyList<CountRoundPlace> of, Guid? current) => CountRoundScreen.NextPlace(of, current)?.BinCode;

        Assert.Equal("AA05", Next(places, null));
        Assert.Equal("AA05", Next(places, places[1].BinId));
        Assert.Equal(BinAreas.IncomingCode, Next(places, places[4].BinId));
        Assert.Equal("AA05", Next(places, places[5].BinId)); // round again
        Assert.Equal("AA05", Next(places, Guid.NewGuid())); // a shelf that is not in it
        Assert.Null(Next(places[..4], places[0].BinId));
        Assert.Null(Next([places[4]], places[4].BinId)); // never the one just left
    }

    [Fact]
    public async Task A_counter_sees_how_far_it_is_and_what_is_left_and_counts_the_next_place()
    {
        await using var office = new Office(Counter) { Places = Each() };
        var html = await office.OpenAsync();

        Assert.All(["TS-000004", "2 / 6 yer", "Depo", "Sayılmadı (2)", "Sayılıyor (1)", "Onay bekliyor (2)", "Sayıldı (1)", "Tümü (6)", "<b>AA05</b>", "<b>Gelenler</b>", CountRoundScreen.PendingLocked],
            text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("<b>AA01</b>", html, StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Close)); // F-17
        Assert.DoesNotContain(CountRoundScreen.DocumentGoods, html, StringComparison.Ordinal); // without Stock.View

        await office.Screen.ClickAsync("Sıradaki raf: AA05");

        Assert.StartsWith("AA05 rafı sayıma açılacak. Sayım bitip onaylanana kadar raftan mal çıkamaz.", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal(office.Places[4].BinId, Assert.Single(office.Started).BinId);
        Assert.EndsWith($"/sayim/{office.NewCount}", office.Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_tapped_place_opens_its_count_or_the_question_that_begins_one()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();

        await office.FilterAsync(CountRoundFilter.Counting);
        Assert.True(office.Screen.KeepsItsTaps(office.Screen.Button("SAY-AA02"))); // else the row opens it a second time
        Assert.Equal($"/sayim/{office.Places[1].CountId}", office.Screen.Button("SAY-AA02").Href);

        await office.TapAsync("AA02");
        Assert.EndsWith($"/sayim/{office.Places[1].CountId}", office.Navigation.Uri, StringComparison.Ordinal);
        Assert.Empty(office.Questions);

        await office.TapAsync(BinAreas.IncomingCode);
        Assert.StartsWith("Gelenler sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal(office.Places[5].BinId, Assert.Single(office.Started).BinId);
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task Who_does_not_count_there_is_offered_no_start(bool counts, bool operates)
    {
        await using var office = new Office(counts ? Approver : [InventoryPermissions.CountsView, InventoryPermissions.CountsApprove]) { Places = [At("AA01"), At("AA02", CountRoundPlaceState.Counted)], Operates = operates };
        await office.OpenAsync();
        await office.FilterAsync(CountRoundFilter.All);
        Assert.Contains("<b>AA01</b>", await office.HtmlAsync(), StringComparison.Ordinal);

        Assert.Empty(office.Screen.Buttons("Sıradaki raf: AA01"));
        Assert.Empty(office.Screen.Buttons("Say"));
        await office.TapAsync("AA01");
        Assert.Empty(office.Questions);
        Assert.Equal(operates ? 1 : 0, office.Screen.Buttons(CountRoundScreen.Close).Count);
    }

    /// <summary>Two counters take the same place (F-2): the slower one is told, and the list shows whose it is.</summary>
    [Fact]
    public async Task A_place_somebody_took_meanwhile_says_so_and_the_list_is_read_again()
    {
        await using var office = new Office(Counter) { Places = [At("AA01"), At("AA02")], StartRefused = "Bu raf SAY-000007 sayımında." };
        await office.OpenAsync();
        office.Taken = () => office.Places = [At("AA01", CountRoundPlaceState.Counting), office.Places[1]];

        await office.Screen.ClickAsync("Sıradaki raf: AA01");

        var html = await office.HtmlAsync();
        Assert.Contains("Bu raf SAY-000007 sayımında.", html, StringComparison.Ordinal);
        Assert.Single(office.Screen.Buttons("Sıradaki raf: AA02"));
        Assert.Equal("https://localhost/", office.Navigation.Uri);
    }

    [Fact]
    public async Task An_approver_opens_at_what_waits_and_may_look_at_goods_set_aside_for_documents()
    {
        await using var office = new Office([.. Approver, InventoryPermissions.StockView]) { Places = Each() };
        var html = await office.OpenAsync();

        Assert.Contains("<b>AA03</b>", html, StringComparison.Ordinal);
        Assert.Contains("<b>AA04</b>", html, StringComparison.Ordinal);
        Assert.Contains("Eski sayım onay bekliyor", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>AA05</b>", html, StringComparison.Ordinal);
        Assert.Contains(CountRoundScreen.DocumentGoodsHelp, html, StringComparison.Ordinal);
        Assert.Contains($"lokasyon={Depo}", office.Screen.Button("Ayrılanlar içeriği").Href, StringComparison.Ordinal);
        Assert.Contains("alan=Outgoing", office.Screen.Button("Gidecekler içeriği").Href, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("alan=Reserved", office.Screen.Button("Ayrılanlar içeriği").Href, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task It_is_not_ended_while_a_count_is_open()
    {
        await using var office = new Office(Approver) { Places = [At("AA01"), At("AA02")] };
        await office.OpenAsync();
        office.Places = Each(); // begun on other devices since: read again before the question

        await office.Screen.ClickAsync(CountRoundScreen.Close);

        Assert.Empty(office.Questions);
        Assert.Empty(office.Closed);
        Assert.Contains("3 sayım açık ya da onay bekliyor.", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Ending_it_asks_with_the_number_not_counted_and_shows_them_first()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted), At("AA05"), At(BinAreas.DamagedCode, kind: BinKind.Damaged)], Answer = false };
        await office.OpenAsync();

        await office.Screen.ClickAsync(CountRoundScreen.Close);
        Assert.Equal("2 yer sayılmadı; stokları olduğu gibi kalır. Tam sayım yine de bitirilsin mi?", Assert.Single(office.Questions));
        Assert.Empty(office.Closed);

        office.Answer = true;
        await office.Screen.ClickAsync(CountRoundScreen.Close);

        Assert.Equal(2, Assert.Single(office.Closed).ConfirmUncounted);
        var html = await office.HtmlAsync();
        Assert.All(["Bitti", "Sayılmayan yerler (2)", "AA05, Hasarlı", "Tümü (3)", "<b>AA01</b>"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.DoesNotContain("Sayılıyor (", html, StringComparison.Ordinal);
        // Read-only: nothing is begun or ended any more.
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Close));
        Assert.Empty(office.Screen.Buttons("Say"));
        Assert.Empty(office.Screen.Buttons("Sıradaki raf: AA05"));
        await office.TapAsync("AA05");
        Assert.Empty(office.Started);
    }

    /// <summary>Review of 10b, M1: the question names the number it is answered for, so a higher one is asked about.</summary>
    [Fact]
    public async Task With_more_places_not_counted_by_then_it_asks_again()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted), At("AA02")] };
        await office.OpenAsync();
        office.Asked = () => office.Places = office.Questions.Count == 1 ? [.. office.Places, At("AA03")] : office.Places;

        await office.Screen.ClickAsync(CountRoundScreen.Close);

        Assert.Equal([CountRoundScreen.CloseQuestion(1), CountRoundScreen.CloseQuestion(2)], office.Questions);
        Assert.Equal([1, 2], office.Closed.Select(c => c.ConfirmUncounted));
        var html = await office.HtmlAsync();
        Assert.Contains("Sayılmayan yerler (2)", html, StringComparison.Ordinal);
        Assert.DoesNotContain(CountRoundTexts.Uncounted(2), html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task With_every_place_counted_it_ends_without_naming_any_and_a_refusal_is_shown()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted)], CloseRefused = "1 sayım açık ya da onay bekliyor." };
        await office.OpenAsync();

        await office.Screen.ClickAsync(CountRoundScreen.Close);

        Assert.Equal("Bütün yerler sayıldı. Tam sayım bitirilsin mi?", Assert.Single(office.Questions));
        Assert.Equal(0, Assert.Single(office.Closed).ConfirmUncounted);
        Assert.Contains("1 sayım açık ya da onay bekliyor.", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Single(office.Screen.Buttons(CountRoundScreen.Close));
    }

    /// <summary>Blazor keeps the page for another full count; an answer about the one before says nothing there.</summary>
    [Fact]
    public async Task What_became_of_one_is_not_said_on_the_page_of_another()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted)], CloseRefused = "1 sayım açık ya da onay bekliyor." };
        await office.OpenAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = gate.Task;
        var pressed = office.Screen.ClickAsync(CountRoundScreen.Close);

        await office.Screen.RunAsync(() => office.Screen.Root<CountRoundDetailPage>().SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(CountRoundDetailPage.Id)] = Guid.NewGuid() })));
        gate.SetResult();
        await pressed;

        Assert.Single(office.Closed);
        Assert.DoesNotContain(office.CloseRefused!, await office.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Another_device_moves_the_page_under_the_same_filter_and_another_location_does_not()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();
        await office.FilterAsync(CountRoundFilter.Counted);
        var reads = office.Reads;

        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Magaza]));
        await Task.Delay(LiveRefresher.DefaultDelay * 3, TestContext.Current.CancellationToken);
        Assert.Equal(reads, office.Reads);
        office.Places = [.. office.Places.Select((p, i) => i == 1 ? p with { State = CountRoundPlaceState.Counted } : p)];
        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        await office.UntilAsync("3 / 6 yer");

        Assert.Equal(reads + 1, office.Reads);
        var html = await office.HtmlAsync();
        Assert.Contains("<b>AA02</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>AA05</b>", html, StringComparison.Ordinal);

        office.ReadFails = true;
        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        for (var i = 0; i < 100 && office.Reads < reads + 2; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(reads + 2, office.Reads);
        Assert.Contains("3 / 6 yer", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_shelf_searched_or_scanned_is_shown_wherever_it_stands()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();
        var box = Assert.Single(office.Screen.Parts<BinPicker>());
        Assert.Equal([BinKind.Shelf, BinKind.Incoming, BinKind.Damaged], box.Kinds);
        BinInfo Bin(Guid id, string code) => new(id, Depo, "DEPO", BinKind.Shelf, code, null, true, true);

        await office.Screen.RunAsync(() => box.ValueChanged.InvokeAsync(Bin(office.Places[0].BinId, "AA01")));
        var html = await office.HtmlAsync();
        Assert.Contains("<b>AA01</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>AA05</b>", html, StringComparison.Ordinal);

        await office.Screen.RunAsync(() => box.ValueChanged.InvokeAsync(Bin(Guid.NewGuid(), "ZZ99")));
        Assert.Contains(CountRoundScreen.NotInIt, await office.HtmlAsync(), StringComparison.Ordinal);

        await office.FilterAsync(CountRoundFilter.NotCounted);
        Assert.Contains("<b>AA05</b>", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_few_hundred_shelves_are_drawn_a_page_at_a_time()
    {
        await using var office = new Office(Counter) { Places = [.. Enumerable.Range(1, 210).Select(i => At($"R{i:D3}"))] };
        var html = await office.OpenAsync();
        Assert.Contains("0 / 210 yer", html, StringComparison.Ordinal);
        Assert.Contains("<b>R050</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>R051</b>", html, StringComparison.Ordinal);

        await office.Screen.ClickAsync("Daha fazla göster (50 / 210)");
        Assert.Contains("<b>R100</b>", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_tab_shows_the_open_one_and_the_ended_ones_and_begins_no_second()
    {
        await using var office = new Office(Approver) { Places = Each(), Ended = 2 };
        var html = await office.OpenTabAsync(Depo);

        Assert.All(["TS-000004", "2 / 6 yer", "Sürüyor", "Geçmiş tam sayımlar", "TS-000001", "TS-000002"], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal($"/sayim/tam/{office.Id}", office.Screen.Button("TS-000004 aç").Href);
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Start));
    }

    [Theory]
    [InlineData(true, true, true)]
    [InlineData(false, true, false)] // F-17
    [InlineData(true, false, false)]
    public async Task Only_who_approves_there_begins_one(bool approves, bool operates, bool offered)
    {
        await using var office = new Office(approves ? Approver : Counter) { Open = false, Operates = operates };
        await office.OpenTabAsync(Depo);
        Assert.Equal(offered ? 1 : 0, office.Screen.Buttons(CountRoundScreen.Start).Count);
    }

    /// <summary>Begun, it opens; a page left while the window was open moves nobody (T2-06, P-4).</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Begun_it_opens_unless_the_page_was_left(bool left)
    {
        await using var office = new Office(Approver) { Open = false };
        await office.OpenTabAsync(Depo);
        var pressed = office.Screen.ClickAsync(CountRoundScreen.Start);
        if (left)
        {
            await office.Screen.LeaveAsync<CountRounds>();
        }

        office.Window.SetResult(DialogResult.Ok(office.Detail));
        await pressed;

        Assert.EndsWith(left ? "localhost/" : $"/sayim/tam/{office.Id}", office.Navigation.Uri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_window_says_what_to_know_first_and_begins_it()
    {
        await using var office = new Office([.. Approver, InventoryPermissions.ReservationsView], windows: true) { Open = false, PutBacks = 3, Summary = new(2, 1, 0) };
        var (html, dialog) = await office.OpenWindowAsync();

        Assert.All([
            "Rafa geri alınacak 3 belge var", "2 sayım açık;", "1 sayım onay bekliyor;", "Kontrolü bitmemiş mal ve teslim alınmamış koliler sayılmaz.",
        ], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal([(Guid?)Depo], office.PutBacksAsked);

        await office.Screen.TypeAsync("Not (isteğe bağlı)", " yıl sonu ");
        office.BeginRefused = "Bu lokasyonda TS-000004 tam sayımı sürüyor; önce onu bitirin.";
        await office.Screen.ClickAsync("Başlat");
        Assert.Contains(office.BeginRefused, await office.HtmlAsync(), StringComparison.Ordinal);

        office.BeginRefused = null;
        await office.Screen.ClickAsync("Başlat");
        Assert.Equal([(Depo, "yıl sonu"), (Depo, "yıl sonu")], office.Begun.Select(b => (b.BranchId, b.Note)));
        Assert.Equal(office.Begun[0].IdempotencyKey, office.Begun[1].IdempotencyKey); // the same form is the same full count
        Assert.NotNull(office.Begun[0].IdempotencyKey);
        Assert.Equal(office.Id, ((CountRoundDetail)(await dialog.Result)!.Data!).Header.Id);
    }

    [Fact]
    public async Task What_cannot_be_read_first_is_not_said_and_stops_nobody()
    {
        await using var blind = new Office(Approver, windows: true) { Open = false, PutBacks = 3 };
        var (html, _) = await blind.OpenWindowAsync();
        Assert.Empty(blind.PutBacksAsked);
        Assert.DoesNotContain("Rafa geri alınacak", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sayım açık", html, StringComparison.Ordinal);
        Assert.Contains("Kontrolü bitmemiş mal", html, StringComparison.Ordinal);

        await using var failing = new Office([.. Approver, InventoryPermissions.ReservationsView], windows: true) { Open = false, PutBacks = null };
        await failing.OpenWindowAsync();
        await failing.Screen.ClickAsync("Başlat");
        Assert.Single(failing.Begun);
    }

    /// <summary>While a full count goes on, "Sonraki raf" goes to its next place, an empty shelf or Gelenler too.</summary>
    [Fact]
    public async Task The_next_shelf_after_a_count_is_the_next_place_of_the_full_count()
    {
        await using var office = new Office(Counter) { Places = [At("AA01"), At("AA02", CountRoundPlaceState.Counting), At("AA03", CountRoundPlaceState.Counted), At(BinAreas.IncomingCode, kind: BinKind.Incoming)] };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting);
        await office.Screen.ClickAsync("Sayımı bitir (0)");

        await office.Screen.ClickAsync("Sonraki raf");

        Assert.StartsWith("Gelenler sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal(office.Places[3].BinId, Assert.Single(office.Started).BinId);

        office.Places = [At("AA02", CountRoundPlaceState.Pending)];
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Contains(CountRoundScreen.NoneLeft, office.Said);
        Assert.Single(office.Started);
    }

    [Fact]
    public async Task Without_a_full_count_the_next_shelf_is_the_next_uncounted_one_with_stock()
    {
        await using var office = new Office(Counter) { Open = false, Ended = 1 };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await office.Screen.ClickAsync("Sayımı bitir (0)");

        await office.Screen.ClickAsync("Sonraki raf");

        Assert.StartsWith("ZZ01 rafı sayıma açılacak.", Assert.Single(office.Questions), StringComparison.Ordinal);
    }

    /// <summary>K12: from one approval to the next, without the list between.</summary>
    [Fact]
    public async Task After_an_approval_the_next_waiting_count_is_offered()
    {
        await using var office = new Office(Approver) { Waiting = [Guid.NewGuid()] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        Assert.Empty(office.Screen.Buttons("Sonraki onay"));

        await office.Screen.ClickAsync("Onayla ve düzelt");
        await office.Screen.ClickAsync("Sonraki onay");

        Assert.EndsWith($"/sayim/{office.Waiting[0]}", office.Navigation.Uri, StringComparison.Ordinal);
        Assert.Equal((CountState.Pending, (Guid?)Depo), office.Lists[^1] is var asked ? (asked.State, asked.BranchId) : default);
    }

    [Fact]
    public async Task The_next_count_does_not_offer_what_the_one_before_did_and_one_cancelled_elsewhere_offers_none()
    {
        await using var office = new Office(Approver) { Waiting = [Guid.NewGuid()] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.Single(office.Screen.Buttons("Sonraki onay"));

        await office.GoOnAsync(office.Waiting[0], CountStatus.PendingApproval);
        Assert.Empty(office.Screen.Buttons("Sonraki onay"));

        office.CancelledElsewhere = true;
        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.Empty(office.Screen.Buttons("Onayla ve düzelt"));
        Assert.Empty(office.Screen.Buttons("Sonraki onay"));
    }

    /// <summary>The page was left while the next one was looked for (T2-06, P-4).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_next_waiting_count_moves_nobody_who_left(bool one)
    {
        await using var office = new Office(Approver) { Waiting = one ? [Guid.NewGuid()] : [] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await office.Screen.ClickAsync("Onayla ve düzelt");
        var said = office.Said.Count;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = gate.Task;

        var pressed = office.Screen.ClickAsync("Sonraki onay");
        await office.Screen.LeaveAsync<CountPage>();
        gate.SetResult();
        await pressed;

        Assert.Equal("https://localhost/", office.Navigation.Uri);
        Assert.Equal(said, office.Said.Count);
    }

    [Fact]
    public async Task With_nothing_left_to_approve_it_says_so_and_a_cancelled_count_offers_none()
    {
        await using var office = new Office(Approver);
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await office.Screen.ClickAsync("Onayla ve düzelt");
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Contains("Onay bekleyen sayım kalmadı.", office.Said);
        Assert.Equal("https://localhost/", office.Navigation.Uri);

        await using var other = new Office(Approver);
        await other.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await other.Screen.ClickAsync("İptal et");
        Assert.Empty(other.Screen.Buttons("Sonraki onay"));
    }

    private sealed class Office : IAsyncDisposable
    {
        private readonly string[] rights;
        private HtmlRootComponent root;
        private CountStatus status;
        private Guid counted;

        /// <summary>With <paramref name="windows"/> a dialog is drawn; else it is answered here.</summary>
        public Office(string[] permissions, bool windows = false) => (rights, Screen) = (permissions, ComponentRenderer.CreateFor(permissions, services =>
        {
            if (!windows)
            {
                AddDialogs(services);
            }

            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton<NavigationManager>(Navigation);
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((_, _) => Task.FromResult<object>(ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
            services.AddSingleton(Fake.Of<ICountRoundsClient>(async (name, args) =>
            {
                await (name == nameof(ICountRoundsClient.CloseAsync) ? Held : Task.CompletedTask);
                return name switch
                {
                    nameof(ICountRoundsClient.ListAsync) => List((CountRoundQuery)args[0]!),
                    nameof(ICountRoundsClient.GetAsync) => Get(),
                    nameof(ICountRoundsClient.StartAsync) => Begin((StartCountRoundRequest)args[0]!),
                    nameof(ICountRoundsClient.CloseAsync) => End((CloseCountRoundRequest)args[1]!),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<ICountsClient>(async (name, args) =>
            {
                await (name == nameof(ICountsClient.ListAsync) ? Held : Task.CompletedTask);
                return name switch
                {
                    nameof(ICountsClient.GetSummaryAsync) => ApiResult<CountSummary>.Success(Summary),
                    nameof(ICountsClient.ListAsync) => Counts((CountListQuery)args[0]!),
                    nameof(ICountsClient.StartAsync) => Start((StartCountRequest)args[0]!),
                    nameof(ICountsClient.GetAsync) => ApiResult<CountDetail>.Success(Count(counted, status)),
                    nameof(ICountsClient.GetUncountedAsync) => ApiResult<UncountedBinList>.Success(new(1, 0, [new(Guid.NewGuid(), "ZZ01", true, null, null, null)])),
                    nameof(ICountsClient.GetReviewAsync) => ApiResult<CountReview>.Success(new(Count(counted, status).Header, [], [], "stamp", [])),
                    nameof(ICountsClient.ApproveAsync) => Approve(),
                    nameof(ICountsClient.CancelAsync) => ApiResult<CountDetail>.Success(Count(counted, status = CountStatus.Cancelled)),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<IPutBackClient>((_, args) =>
            {
                PutBacksAsked.Add((Guid?)args[0]);
                return Task.FromResult<object>(PutBacks is { } documents ? ApiResult<PutBackSummary>.Success(new(documents)) : ApiResult<PutBackSummary>.Failed(["Okunamadı."]));
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((_, _) => Task.FromResult<object>(
                ApiResult<IReadOnlyList<StockReasonInfo>>.Success([new(Guid.NewGuid(), "Sayım farkı", StockReasonScope.CountDifference, false, 1, true)]))));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", Operates, 9, 9)])
                : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
        }));

        public ComponentRenderer Screen { get; }

        public FakeLiveTransport Live { get; } = new();

        public Recorded Navigation { get; } = new();

        public Guid Id { get; } = Guid.NewGuid();

        public Guid NewCount { get; } = Guid.NewGuid();

        public List<CountRoundPlace> Places { get; set; } = [];

        public bool Open { get; set; } = true;

        public int Ended { get; init; }

        public bool Operates { get; init; } = true;

        public bool Answer { get; set; } = true;

        public bool ReadFails { get; set; }

        public int? PutBacks { get; init; } = 0;

        public CountSummary Summary { get; init; } = new(0, 0, 0, LocksEntry: false);

        public string? StartRefused { get; init; }

        public string? BeginRefused { get; set; }

        public string? CloseRefused { get; init; }

        public Action? Taken { get; set; }

        /// <summary>What happens on another device while a question is open.</summary>
        public Action? Asked { get; set; }

        public bool CancelledElsewhere { get; set; }

        /// <summary>The list of counts and the end of a full count are answered after this.</summary>
        public Task Held { get; set; } = Task.CompletedTask;

        public IReadOnlyList<Guid> Waiting { get; init; } = [];

        /// <summary>What the window "Tam sayımı başlat" is closed with.</summary>
        public TaskCompletionSource<object> Window { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Reads { get; private set; }

        public List<string> Questions { get; } = [];

        public List<StartCountRequest> Started { get; } = [];

        public List<StartCountRoundRequest> Begun { get; } = [];

        public List<CloseCountRoundRequest> Closed { get; } = [];

        public List<CountListQuery> Lists { get; } = [];

        public List<Guid?> PutBacksAsked { get; } = [];

        public IReadOnlyList<string> Said => [.. Screen.Service<ISnackbar>().ShownSnackbars.Select(s => s.Message!)];

        private CountRoundItem Item(Guid id, string code, bool open) => new(
            id, code, Depo, "DEPO", new DateTimeOffset(2026, 12, 29, 6, 0, 0, TimeSpan.Zero), "Ali", open ? null : new DateTimeOffset(2026, 12, 29, 15, 0, 0, TimeSpan.Zero), open ? null : "Ali",
            null, Places.Count, Places.Count(p => p.State is CountRoundPlaceState.Pending or CountRoundPlaceState.Counted));

        public CountRoundDetail Detail => new(Item(Id, "TS-000004", Open), "Depo", Places) { CanOperate = Operates };

        private ApiResult<CountRoundPage> List(CountRoundQuery query)
        {
            CountRoundItem[] items = [.. Open ? [Detail.Header] : Array.Empty<CountRoundItem>(), .. Enumerable.Range(1, Ended).Reverse().Select(i => Item(Guid.NewGuid(), $"TS-{i:D6}", false))];
            return ApiResult<CountRoundPage>.Success(new(items.Length, [.. items.Skip(query.Skip).Take(query.Take)]));
        }

        private ApiResult<CountRoundDetail> Get()
        {
            Reads++;
            return ReadFails ? ApiResult<CountRoundDetail>.Failed(["Sunucuya ulaşılamadı."]) : ApiResult<CountRoundDetail>.Success(Detail);
        }

        private ApiResult<CountRoundDetail> Begin(StartCountRoundRequest request)
        {
            Begun.Add(request);
            return BeginRefused is { } why ? ApiResult<CountRoundDetail>.Failed([why]) : ApiResult<CountRoundDetail>.Success(Detail);
        }

        private ApiResult<CountRoundDetail> End(CloseCountRoundRequest request)
        {
            Closed.Add(request);
            if (CloseRefused is { } why)
            {
                return ApiResult<CountRoundDetail>.Failed([why]);
            }

            if (Places.Count(p => p.State == CountRoundPlaceState.NotCounted) is var left && left > (request.ConfirmUncounted ?? 0))
            {
                return ApiResult<CountRoundDetail>.Failed(new ApiResult
                {
                    Errors = [CountRoundTexts.Uncounted(left)],
                    Fields = new Dictionary<string, IReadOnlyList<string>> { ["confirmUncounted"] = [CountRoundTexts.Uncounted(left)] },
                });
            }

            Open = false;
            return ApiResult<CountRoundDetail>.Success(Detail);
        }

        private ApiResult<CountList> Counts(CountListQuery query)
        {
            Lists.Add(query);
            return ApiResult<CountList>.Success(query.State == CountState.Pending
                ? new(Waiting.Count, [.. Waiting.Select(id => Count(Guid.NewGuid(), CountStatus.PendingApproval).Header with { Id = id })])
                : new(0, []));
        }

        private ApiResult<CountDetail> Start(StartCountRequest request)
        {
            Started.Add(request);
            Taken?.Invoke();
            return StartRefused is { } why ? ApiResult<CountDetail>.Failed([why])
                : ApiResult<CountDetail>.Success(Count(request.BinId, CountStatus.Counting) with { Header = Count(request.BinId, CountStatus.Counting).Header with { Id = NewCount } });
        }

        private ApiResult<ApproveCountResult> Approve()
        {
            if (CancelledElsewhere)
            {
                status = CountStatus.Cancelled;
                return ApiResult<ApproveCountResult>.Failed(new ApiResult { Errors = ["Sayım iptal edildi."], Fields = new Dictionary<string, IReadOnlyList<string>> { ["count"] = ["Sayım iptal edildi."] } });
            }

            status = CountStatus.Approved;
            return ApiResult<ApproveCountResult>.Success(new(Guid.NewGuid(), false, 1, 0));
        }

        private static CountDetail Count(Guid bin, CountStatus status) => new(
            new CountListItem(Guid.NewGuid(), "SAY-000013", Depo, "DEPO", bin, "AA02", status, default, null, null, 0, false, null), null, []);

        private void AddDialogs(IServiceCollection services) => services.AddSingleton(Fake.Of<IDialogService>((name, args) =>
        {
            if (name == nameof(IDialogService.ShowMessageBoxAsync))
            {
                Questions.Add((string)args[1]!);
                Asked?.Invoke();
                return Task.FromResult<object>(Answer);
            }

            if ((string)args[0]! == CountRoundScreen.Start)
            {
                return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Window.Task));
            }

            status = CountStatus.PendingApproval;
            return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(new SubmitCountResult(CountStatus.PendingApproval)))));
        }));

        public async Task<string> OpenAsync()
        {
            root = await Screen.ShowAsync<CountRoundDetailPage>(new() { [nameof(CountRoundDetailPage.Id)] = Id });
            return await HtmlAsync();
        }

        public async Task OpenCountAsync(Guid bin, CountStatus now)
        {
            (counted, status) = (bin, now);
            root = await Screen.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Guid.NewGuid() });
        }

        /// <summary>The same page, for another count.</summary>
        public Task GoOnAsync(Guid id, CountStatus now)
        {
            status = now;
            return Screen.RunAsync(() => Screen.Root<CountPage>().SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(CountPage.Id)] = id })));
        }

        public async Task<string> OpenTabAsync(Guid? branch)
        {
            root = await Screen.ShowAsync<CountRounds>(new()
            {
                [nameof(CountRounds.BranchId)] = branch,
                [nameof(CountRounds.CanApprove)] = rights.Contains(InventoryPermissions.CountsApprove),
                [nameof(CountRounds.StartAt)] = Operates ? new BinBranchSummary(Depo, "DEPO", "Depo", true, 9, 9) : null,
            });
            return await HtmlAsync();
        }

        /// <summary>The window "Tam sayımı başlat" opens.</summary>
        public async Task<(string Html, IDialogReference Dialog)> OpenWindowAsync()
        {
            root = await Screen.ShowAsync<MudDialogProvider>([]);
            IDialogReference dialog = null!;
            await Screen.RunAsync(async () => dialog = await Screen.Service<IDialogService>().ShowAsync<StartCountRoundDialog>(CountRoundScreen.Start, new DialogParameters
            {
                [nameof(StartCountRoundDialog.BranchId)] = Depo, [nameof(StartCountRoundDialog.BranchName)] = "Depo",
            }));
            return (await HtmlAsync(), dialog);
        }

        public Task<string> HtmlAsync() => Screen.HtmlAsync(root);

        public Task FilterAsync(CountRoundFilter filter) => Screen.RunAsync(() => Screen.Parts<FacetChips<CountRoundFilter>>().Single().SelectedChanged.InvokeAsync(filter));

        public Task TapAsync(string code) => Screen.RunAsync(() => Screen.Parts<MudTable<CountRoundPlace>>().Single().OnRowClick.InvokeAsync(
            new TableRowClickEventArgs<CountRoundPlace>(new(), new MudTr(), Places.Single(p => p.BinCode == code))));

        public async Task UntilAsync(string text)
        {
            for (var i = 0; i < 100 && !(await HtmlAsync()).Contains(text, StringComparison.Ordinal); i++)
            {
                await Task.Delay(50, TestContext.Current.CancellationToken);
            }

            Assert.Contains(text, await HtmlAsync(), StringComparison.Ordinal);
        }

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }

    private sealed class Recorded : NavigationManager
    {
        public Recorded() => Initialize("https://localhost/", "https://localhost/");

        protected override void NavigateToCore(string uri, NavigationOptions options) => Uri = ToAbsoluteUri(uri).AbsoluteUri;
    }
}
