using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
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
        Assert.Equal("AA05", Next([places[4]], places[4].BinId)); // cancelled or put off: it is still left, but the last to come
    }

    /// <summary>Review of 10b, 3: one left undecided comes back only after the others.</summary>
    [Fact]
    public void The_next_count_to_approve_is_the_first_that_waits_after_this_one_and_then_from_the_start()
    {
        var places = Each();
        string? Next(IReadOnlyList<CountRoundPlace> of, Guid current, Guid? count = null) => CountRoundScreen.NextWaiting(of, current, count ?? of.FirstOrDefault(p => p.BinId == current)?.CountId ?? default)?.BinCode;

        Assert.Equal("AA03", Next(places, places[1].BinId));
        Assert.Equal("AA04", Next(places, places[2].BinId)); // one of before the full count, too
        Assert.Equal("AA03", Next(places, places[3].BinId));
        Assert.Equal("AA03", Next(places, Guid.NewGuid()));
        Assert.Null(Next(places[..3], places[2].BinId));
        Assert.Equal("AA03", Next(places[..3], places[2].BinId, Guid.NewGuid())); // cancelled and counted again: the same shelf, another count
        Assert.Equal("AA04", Next(places, places[2].BinId, Guid.NewGuid()));

        CountListItem Item(int number, int hour) => new(
            Guid.NewGuid(), $"SAY-{number:D6}", Depo, "DEPO", Guid.NewGuid(), "AA02", CountStatus.PendingApproval, new(2026, 12, 29, hour, 0, 0, TimeSpan.Zero), null, null, 0, false, null);
        CountListItem[] waiting = [Item(3, 9), Item(1, 8), Item(2, 8)];
        Assert.Equal("SAY-000002", CountFlow.NextWaiting(waiting, waiting[1])?.Code);
        Assert.Equal("SAY-000003", CountFlow.NextWaiting(waiting, waiting[2])?.Code);
        Assert.Equal("SAY-000001", CountFlow.NextWaiting(waiting, waiting[0])?.Code);
        Assert.Equal("SAY-000003", CountFlow.NextWaiting(waiting, Item(9, 8))?.Code); // decided, so no more in the list
        Assert.Null(CountFlow.NextWaiting([waiting[0]], waiting[0]));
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
        // Its count knows the way back, and the page the user left where they were, for the browser's back button.
        Assert.Equal($"/sayim/{office.NewCount}?tam={office.Id}&durum=sayilmadi", office.Navigation.At);
        Assert.Equal([($"/sayim/tam/{office.Id}?durum=sayilmadi&saydigim={office.Places[4].BinId}", true), (office.Navigation.At, false)], office.Navigation.Went);
    }

    [Fact]
    public async Task A_tapped_place_opens_its_count_or_the_question_that_begins_one()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();

        await office.FilterAsync(CountRoundFilter.Counting);
        Assert.True(office.Screen.KeepsItsTaps(office.Screen.Button("SAY-AA02"))); // else the row opens it a second time
        Assert.Equal($"/sayim/{office.Places[1].CountId}?tam={office.Id}&durum=sayiliyor", office.Screen.Button("SAY-AA02").Href);

        await office.TapAsync("AA02");
        Assert.Equal(office.Screen.Button("SAY-AA02").Href, office.Navigation.At);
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
        Assert.Empty(office.Navigation.Went);
        // The message stands at the top of the page, and the row tapped may be far below it.
        Assert.Equal(["Bu raf SAY-000007 sayımında."], office.Said);
    }

    /// <summary>Review of 10b, 1: the page is found again as it was left, by a reload and by the way back from a count.</summary>
    [Fact]
    public async Task The_address_keeps_the_filter_and_the_place_looked_for()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();
        await office.FilterAsync(CountRoundFilter.Counted);
        Assert.Equal([($"/sayim/tam/{office.Id}?durum=sayildi", true)], office.Navigation.Went);
        await office.Screen.RunAsync(() => office.Screen.Parts<BinPicker>().Single().ValueChanged.InvokeAsync(
            new(office.Places[1].BinId, Depo, "DEPO", BinKind.Shelf, "AA02", null, true, true)));
        Assert.Equal($"/sayim/tam/{office.Id}?durum=sayildi&yer={office.Places[1].BinId}", office.Navigation.At);
        Assert.Contains("<b>AA02</b>", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal(1, office.Reads); // the address is no reason to read again

        // A link to the same page as it stood elsewhere is followed, without another read either.
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/tam/{office.Id}?durum=sayiliyor"); return Task.CompletedTask; });
        Assert.Contains("<b>AA02</b>", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Null(office.Screen.Parts<BinPicker>().Single().Value);
        Assert.Equal(1, office.Reads);

        await using var again = new Office(Counter) { Places = office.Places };
        var html = await again.OpenAsync($"?durum=sayildi&yer={office.Places[2].BinId}");
        Assert.Contains("<b>AA03</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>AA01</b>", html, StringComparison.Ordinal);
        Assert.Equal((office.Places[2].BinId, "AA03"), again.Screen.Parts<BinPicker>().Single().Value is { } shown ? (shown.Id, shown.Code) : default);
        await again.FilterAsync(CountRoundFilter.Counted);
        Assert.Contains("<b>AA01</b>", await again.HtmlAsync(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("?durum=olmayan&yer=olmayan&saydigim=olmayan&son=olmayan", "AA05")]
    [InlineData("?durum=sayildi", "AA01")]
    [InlineData("?durum=onay", "AA03")]
    public async Task What_the_address_says_wrong_is_ignored(string query, string shown)
    {
        await using var office = new Office(Counter) { Places = Each() };
        Assert.Contains($"<b>{shown}</b>", await office.OpenAsync(query), StringComparison.Ordinal);
        Assert.Empty(office.Navigation.Went);

        // An ended one has no counts under way.
        await using var ended = new Office(Counter) { Places = Each(), Open = false };
        var html = await ended.OpenAsync("?durum=sayiliyor");
        Assert.Contains("<b>AA05</b>", html, StringComparison.Ordinal);
        Assert.Contains("<b>AA01</b>", html, StringComparison.Ordinal);
    }

    /// <summary>Back from a count, whoever's it is and whatever became of it, the list reaches to where the user was.</summary>
    [Theory]
    [InlineData("saydigim", CountRoundPlaceState.Pending)]
    [InlineData("saydigim", CountRoundPlaceState.NotCounted)] // cancelled: its place has no count any more
    [InlineData("son", CountRoundPlaceState.Pending)]
    public async Task Back_from_a_count_the_list_is_drawn_as_far_as_it(string name, CountRoundPlaceState state)
    {
        await using var office = new Office(Counter) { Places = [.. Enumerable.Range(1, 210).Select(i => At($"R{i:D3}", i == 120 ? state : CountRoundPlaceState.NotCounted))] };
        var html = await office.OpenAsync($"?durum=sayilmadi&{name}={office.Places[119].BinId}");
        Assert.Single(office.Screen.Buttons($"Sıradaki raf: {(name == "son" ? "R001" : "R121")}")); // another's count is no place the user counted

        Assert.Contains("<b>R121</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<b>R160</b>", html, StringComparison.Ordinal);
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
        Assert.Contains("3 sayım açık ya da onay bekliyor. Sayılıyor ve Onay bekliyor süzgeçlerine bakın.", await office.HtmlAsync(), StringComparison.Ordinal);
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

    /// <summary>The answer to the end was lost: read again it is over, so nothing went wrong.</summary>
    [Fact]
    public async Task Ended_with_a_lost_answer_it_says_no_error()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted)], CloseRefused = "Sunucuya ulaşılamadı.", CloseLost = true };
        await office.OpenAsync();

        await office.Screen.ClickAsync(CountRoundScreen.Close);

        var html = await office.HtmlAsync();
        Assert.Contains("Bitti", html, StringComparison.Ordinal);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
    }

    /// <summary>A live read sent before the end and answered after it does not open it again.</summary>
    [Fact]
    public async Task An_older_answer_does_not_open_an_ended_one_again()
    {
        await using var office = new Office(Approver) { Places = [At("AA01", CountRoundPlaceState.Counted)] };
        await office.OpenAsync();
        TaskCompletionSource ending = new(TaskCreationOptions.RunContinuationsAsynchronously), reading = new(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = ending.Task;
        var pressed = office.Screen.ClickAsync(CountRoundScreen.Close);
        office.ReadHeld = reading.Task;
        var reads = office.Reads;
        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        for (var i = 0; i < 100 && office.Reads == reads; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        Assert.Equal(reads + 1, office.Reads);
        ending.SetResult();
        await pressed;
        reading.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Contains("Bitti", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Close));
    }

    /// <summary>A row has no button to disable: tapped twice it asks once.</summary>
    [Fact]
    public async Task A_place_tapped_twice_is_asked_about_once()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenAsync();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = gate.Task;

        var taps = Task.WhenAll(office.TapAsync("AA05"), office.TapAsync("AA05"));
        gate.SetResult();
        await taps;

        Assert.Single(office.Questions);
        Assert.Single(office.Started);
    }

    /// <summary>Two counters who began at different ends are not sent to the same shelf.</summary>
    [Fact]
    public async Task The_next_place_is_after_the_users_own_last_count()
    {
        await using var office = new Office(Counter) { Places = Each(), Answer = false };
        await office.OpenAsync($"?saydigim={office.Places[1].BinId}");
        Assert.Single(office.Screen.Buttons("Sıradaki raf: AA05"));

        // Not begun, it is passed by, and comes again after the others.
        await office.Screen.ClickAsync("Sıradaki raf: AA05");
        await office.Screen.ClickAsync("Sıradaki raf: Gelenler");
        Assert.Single(office.Screen.Buttons("Sıradaki raf: AA05"));

        await using var other = new Office(Counter) { Places = [At("AA01"), At("CC01", CountRoundPlaceState.Pending), At("CC02")] };
        await other.OpenAsync($"?saydigim={other.Places[1].BinId}");
        Assert.Single(other.Screen.Buttons("Sıradaki raf: CC02"));
        other.Places = other.Places[..2];
        await other.OpenAsync($"?saydigim={other.Places[1].BinId}");
        Assert.Single(other.Screen.Buttons("Sıradaki raf: AA01"));
    }

    [Fact]
    public async Task The_list_is_drawn_as_far_as_the_place_looked_at_since_the_users_own_count()
    {
        await using var office = new Office(Counter) { Places = [.. Enumerable.Range(1, 210).Select(i => At($"R{i:D3}"))] };
        var html = await office.OpenAsync($"?durum=sayilmadi&son={office.Places[119].BinId}&saydigim={office.Places[0].BinId}");
        Assert.Contains("<b>R121</b>", html, StringComparison.Ordinal);
        Assert.Single(office.Screen.Buttons("Sıradaki raf: R002"));
    }

    /// <summary>A place only looked at is where the list is drawn to again; the user still counts on from their own last one.</summary>
    [Fact]
    public async Task A_place_looked_at_does_not_move_where_the_user_counts()
    {
        await using var office = new Office(Counter) { Places = [At("AA01"), At("AA02", CountRoundPlaceState.Counted), At("AA03"), At("AA04", CountRoundPlaceState.Pending), At("AA05")] };
        await office.OpenAsync($"?durum=tumu&saydigim={office.Places[1].BinId}");

        await office.TapAsync("AA04");

        Assert.Equal(($"/sayim/tam/{office.Id}?durum=tumu&son={office.Places[3].BinId}&saydigim={office.Places[1].BinId}", true), office.Navigation.Went[0]);
        Assert.Equal($"/sayim/{office.Places[3].CountId}?tam={office.Id}&durum=tumu", office.Navigation.At);

        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo(office.Navigation.Went[0].To); return Task.CompletedTask; }); // back
        Assert.Single(office.Screen.Buttons("Sıradaki raf: AA03"));

        // Counted next, that is the last place in every sense.
        await office.Screen.ClickAsync("Sıradaki raf: AA03");
        Assert.Equal(($"/sayim/tam/{office.Id}?durum=tumu&saydigim={office.Places[2].BinId}", true), office.Navigation.Went[^2]);
    }

    /// <summary>Blazor keeps the page for another full count: what was put off in the one before is offered there.</summary>
    [Fact]
    public async Task A_place_put_off_in_one_full_count_is_offered_in_another()
    {
        await using var office = new Office(Counter) { Places = Each(), Answer = false };
        await office.OpenAsync();
        await office.Screen.ClickAsync("Sıradaki raf: AA05");
        Assert.Single(office.Screen.Buttons("Sıradaki raf: Gelenler"));

        await office.Screen.RunAsync(() => office.Screen.Root<CountRoundDetailPage>().SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(CountRoundDetailPage.Id)] = Guid.NewGuid() })));

        Assert.Single(office.Screen.Buttons("Sıradaki raf: AA05"));
    }

    /// <summary>A few hundred names would push the list off the screen; the rest stands under the filter "Sayılmadı".</summary>
    [Theory]
    [InlineData(30, "R029, R030</div>")]
    [InlineData(31, "R029, R030 ve 1 yer daha</div>")]
    [InlineData(264, "R029, R030 ve 234 yer daha</div>")]
    public async Task An_ended_one_names_the_first_places_not_counted(int left, string said)
    {
        await using var office = new Office(Counter) { Places = [.. Enumerable.Range(1, left).Select(i => At($"R{i:D3}"))], Open = false };
        var html = await office.OpenAsync();
        Assert.Contains($"Sayılmayan yerler ({left})", html, StringComparison.Ordinal);
        Assert.Contains(said, html, StringComparison.Ordinal);
        Assert.Contains($"Sayılmadı ({left})", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_first_read_that_failed_is_made_again(bool live)
    {
        await using var office = new Office(Counter) { Places = Each(), ReadFails = true };
        Assert.Contains("Sunucuya ulaşılamadı.", await office.OpenAsync("?durum=sayildi"), StringComparison.Ordinal);
        office.ReadFails = false;

        if (live)
        {
            office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        }
        else
        {
            await office.Screen.ClickAsync("Yenile");
        }

        await office.UntilAsync("2 / 6 yer");
        var html = await office.HtmlAsync();
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
        Assert.Contains("<b>AA01</b>", html, StringComparison.Ordinal);
        Assert.Empty(office.Screen.Buttons("Yenile"));
        Assert.False(office.Screen.Button("Sıradaki raf: AA05").Disabled);
    }

    [Fact]
    public async Task With_nothing_left_the_counter_is_told_so_and_the_lock_only_of_shelves()
    {
        await using var office = new Office(Counter) { Places = [At("AA01", CountRoundPlaceState.Counted), At(BinAreas.IncomingCode, CountRoundPlaceState.Pending, BinKind.Incoming)] };
        var html = await office.OpenAsync();
        Assert.Contains(CountRoundScreen.NoneLeft, html, StringComparison.Ordinal);
        Assert.DoesNotContain("Bu süzgece uyan yer yok.", html, StringComparison.Ordinal);
        Assert.DoesNotContain(CountRoundScreen.PendingLocked, html, StringComparison.Ordinal); // an area that waits is not locked
        Assert.Contains("aria-label=\"Tam sayım ilerlemesi\"", html, StringComparison.Ordinal);
        Assert.Equal($"roundId={office.Id}", office.Screen.Parts<ExcelExportButton>().Single().Query!()?.TrimStart('?'));

        await office.FilterAsync(CountRoundFilter.Counting);
        Assert.Contains("Bu süzgece uyan yer yok.", await office.HtmlAsync(), StringComparison.Ordinal);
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
        Assert.DoesNotContain(CountRoundScreen.NoneLeft, await office.HtmlAsync(), StringComparison.Ordinal);

        await office.FilterAsync(CountRoundFilter.NotCounted);
        Assert.Contains("<b>AA05</b>", await office.HtmlAsync(), StringComparison.Ordinal);

        // A tap on the chip already chosen changes nothing, so the search has a way out of its own; a passive shelf can be looked for.
        Assert.True(box.AllowInactive);
        Assert.Empty(office.Screen.Buttons("Aramayı temizle"));
        await office.Screen.RunAsync(() => box.ValueChanged.InvokeAsync(Bin(office.Places[0].BinId, "AA01")));
        await office.Screen.ClickAsync("Aramayı temizle");
        Assert.Contains("<b>AA05</b>", await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Equal($"/sayim/tam/{office.Id}?durum=sayilmadi", office.Navigation.At);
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

        await office.FilterAsync(CountRoundFilter.All);
        Assert.DoesNotContain("<b>R051</b>", await office.HtmlAsync(), StringComparison.Ordinal);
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
        await using var office = new Office([.. Approver, InventoryPermissions.ReservationsView], windows: true) { Open = false, PutBacks = 3, Summary = new(3, 1, 0) };
        var (html, dialog) = await office.OpenWindowAsync();

        Assert.All([
            "Rafa geri alınacak 3 belge var", "2 yer şu an sayılıyor;", "1 sayım onay bekliyor;", "Kontrolü bitmemiş mal ve teslim alınmamış koliler sayılmaz.",
        ], text => Assert.Contains(text, html, StringComparison.Ordinal));
        Assert.Equal([(Guid?)Depo], office.PutBacksAsked);
        Assert.Equal([(Guid?)Depo], office.SummariesAsked);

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

    /// <summary>Review of 10b, 4: what waits for approval is open too, and is not said twice.</summary>
    [Fact]
    public void Counts_that_wait_for_approval_are_not_said_to_go_on()
    {
        Assert.Equal(["3 sayım onay bekliyor; o yerler onaydan sonra yeniden sayılır.", CountRoundScreen.NotCountedGoods], CountRoundScreen.Warnings(0, new(3, 3, 0)));
        Assert.Equal(["2 yer şu an sayılıyor; tam sayım başladıktan sonra biterse sayılmış olur.", CountRoundScreen.NotCountedGoods], CountRoundScreen.Warnings(0, new(2, 0, 0)));
    }

    /// <summary>What to know first is there before it can be begun.</summary>
    [Fact]
    public async Task It_is_not_begun_before_the_warnings_are_there()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var office = new Office([.. Approver, InventoryPermissions.ReservationsView], windows: true) { Open = false, PutBacks = 3, SummaryHeld = gate.Task };
        await office.OpenWindowAsync();
        Assert.True(office.Screen.Button("Başlat").Disabled);

        gate.SetResult();
        await office.UntilAsync("Rafa geri alınacak 3 belge var");
        Assert.False(office.Screen.Button("Başlat").Disabled);
    }

    /// <summary>
    /// The answer was lost and the window closed: opened again it sends the same form, so the server answers with the full count that
    /// the user's own first press began, in place of "önce onu bitirin".
    /// </summary>
    [Fact]
    public async Task A_window_opened_again_after_a_lost_answer_sends_the_same_form()
    {
        await using var office = new Office(Approver, windows: true) { Open = false, BeginRefused = "Sunucuya ulaşılamadı.", BeginLost = true };
        await office.OpenTabWithWindowsAsync();
        var first = office.Screen.ClickAsync(CountRoundScreen.Start);
        await office.UntilAsync("Başlat");
        await office.Screen.TypeAsync("Not (isteğe bağlı)", "yıl sonu");
        await office.Screen.ClickAsync("Başlat");
        await office.Screen.ClickAsync("Vazgeç");
        await first;

        // The window of another location is another form.
        Task AtAsync(Guid branch) => office.Screen.RunAsync(() => office.Screen.Root<CountRounds>().SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object?>
        {
            [nameof(CountRounds.BranchId)] = branch, [nameof(CountRounds.CanApprove)] = true, [nameof(CountRounds.StartAt)] = new BinBranchSummary(branch, "MGZ", "Mağaza", true, 9, 9),
        })));
        await AtAsync(Magaza);
        var other = office.Screen.ClickAsync(CountRoundScreen.Start);
        await office.UntilAsync("Başlat");
        Assert.DoesNotContain("yıl sonu", await office.HtmlAsync(), StringComparison.Ordinal);
        await office.Screen.ClickAsync("Vazgeç");
        await other;
        await AtAsync(Depo);

        office.BeginRefused = null;
        var second = office.Screen.ClickAsync(CountRoundScreen.Start);
        await office.UntilAsync("Başlat");
        await office.Screen.ClickAsync("Başlat");
        await second;

        Assert.Equal(["yıl sonu", "yıl sonu"], office.Begun.Select(b => b.Note));
        Assert.Equal(office.Begun[0].IdempotencyKey, office.Begun[1].IdempotencyKey);
        Assert.Equal($"/sayim/tam/{office.Id}", office.Navigation.At);
    }

    [Fact]
    public async Task A_window_opened_again_after_a_refusal_is_a_new_form()
    {
        await using var office = new Office(Approver, windows: true) { Open = false, BeginRefused = "Not en çok 200 karakter olabilir." };
        await office.OpenTabWithWindowsAsync();
        for (var i = 0; i < 2; i++)
        {
            var pressed = office.Screen.ClickAsync(CountRoundScreen.Start);
            await office.UntilAsync("Başlat");
            if (i == 0)
            {
                await office.Screen.TypeAsync("Not (isteğe bağlı)", "yıl sonu");
            }

            await office.Screen.ClickAsync("Başlat");
            await office.Screen.ClickAsync("Vazgeç");
            await pressed;
        }

        Assert.Equal(["yıl sonu", null], office.Begun.Select(b => b.Note));
    }

    /// <summary>A location chosen that cannot be read must not show the full count of the one before (P-6), and the tab moves with the other devices.</summary>
    [Fact]
    public async Task The_tab_is_of_the_chosen_location_and_moves_with_other_devices()
    {
        await using var office = new Office(Counter) { Places = Each() };
        Assert.Contains("aria-label=\"Tam sayım ilerlemesi\"", await office.OpenTabAsync(Depo), StringComparison.Ordinal);
        office.Places = [.. office.Places.Select((p, i) => i == 1 ? p with { State = CountRoundPlaceState.Counted } : p)];
        office.Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        await office.UntilAsync("3 / 6 yer");

        office.RoundListFails = true;
        await office.Screen.RunAsync(() => office.Screen.Root<CountRounds>().SetParametersAsync(
            ParameterView.FromDictionary(new Dictionary<string, object?> { [nameof(CountRounds.BranchId)] = Magaza })));
        var html = await office.HtmlAsync();
        Assert.Contains("Sunucuya ulaşılamadı.", html, StringComparison.Ordinal);
        Assert.DoesNotContain("TS-000004", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_cannot_be_read_first_is_not_said_and_stops_nobody()
    {
        await using var blind = new Office(Approver, windows: true) { Open = false, PutBacks = 3 };
        var (html, _) = await blind.OpenWindowAsync();
        Assert.Empty(blind.PutBacksAsked);
        Assert.DoesNotContain("Rafa geri alınacak", html, StringComparison.Ordinal);
        Assert.DoesNotContain("sayılıyor", html, StringComparison.Ordinal);
        Assert.Contains("Kontrolü bitmemiş mal", html, StringComparison.Ordinal);

        await using var failing = new Office([.. Approver, InventoryPermissions.ReservationsView], windows: true) { Open = false, PutBacks = null };
        await failing.OpenWindowAsync();
        await failing.Screen.ClickAsync("Başlat");
        Assert.Single(failing.Begun);
    }

    /// <summary>Review of 10b, 1: a count opened on the way through a full count goes back to it, under the filter it had; it is read once.</summary>
    [Fact]
    public async Task A_count_opened_from_a_full_count_goes_back_to_it()
    {
        await using var office = new Office(Counter) { Places = Each(), Mine = true };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting, $"?tam={office.Id}&durum=sayilmadi");

        var back = office.Screen.Button(CountRoundScreen.Back).Href!;
        Assert.Equal($"/sayim/tam/{office.Id}?durum=sayilmadi&saydigim={office.Places[1].BinId}", back);
        Assert.Empty(office.Screen.Buttons("Raf Sayımı"));
        Assert.Empty(office.Screen.Buttons("Sonraki raf")); // still being counted
        Assert.Equal((1, 0), (office.RoundLists, office.Reads));

        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Equal([back, back], office.Screen.Buttons(CountRoundScreen.Back).Select(b => b.Href));
        Assert.Empty(office.Screen.Buttons("Sayımlarıma dön"));
        Assert.Equal((1, 0), (office.RoundLists, office.Reads));

        // Another's count is where this user was too, but did not count.
        await using var other = new Office(Counter) { Places = Each() };
        await other.OpenCountAsync(other.Places[1].BinId, CountStatus.Counting, $"?tam={other.Id}&durum=olmayan");
        Assert.Equal($"/sayim/tam/{other.Id}?son={other.Places[1].BinId}", other.Screen.Button(CountRoundScreen.Back).Href);
    }

    public enum Named
    {
        Nothing,
        NoId,
        Unknown,
        OfAnotherLocation,
        EndedHere,
        NotAnswered,
    }

    [Theory]
    [InlineData(Named.Nothing, false)]
    [InlineData(Named.NoId, false)]
    [InlineData(Named.Unknown, false)]
    [InlineData(Named.OfAnotherLocation, false)]
    [InlineData(Named.EndedHere, true)]
    [InlineData(Named.NotAnswered, true)] // believed: the page it names says itself what is wrong
    public async Task Only_a_full_count_of_the_location_is_gone_back_to(Named named, bool back)
    {
        await using var office = new Office(Counter) { Places = Each() };
        var id = Guid.NewGuid();
        office.OtherRounds[id] = named switch
        {
            Named.OfAnotherLocation => office.RoundOf(id, Magaza),
            Named.EndedHere => office.RoundOf(id, Depo),
            Named.NotAnswered => ApiResult<CountRoundDetail>.Failed(new ApiResult { Errors = ["Sunucuya ulaşılamadı."], NoAnswer = true }),
            _ => ApiResult<CountRoundDetail>.Failed(["Tam sayım bulunamadı."]),
        };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved, named == Named.Nothing ? string.Empty : named == Named.NoId ? "?tam=olmayan" : $"?tam={id}");

        Assert.Equal(back ? $"/sayim/tam/{id}?son={office.Places[1].BinId}" : "/sayim", office.Screen.Button(back ? CountRoundScreen.Back : "Raf Sayımı").Href);
        Assert.Single(office.Screen.Buttons("Sonraki raf")); // the open one goes on whichever the address names
    }

    /// <summary>Review of 10b, 2: whatever became of a count, who counts there goes on to the next place.</summary>
    [Theory]
    [InlineData(CountStatus.PendingApproval, true, true, true, true)] // a reload, or an answer that was lost
    [InlineData(CountStatus.Approved, true, true, true, true)]
    [InlineData(CountStatus.Cancelled, true, true, true, true)]
    [InlineData(CountStatus.Counting, true, true, true, false)]
    [InlineData(CountStatus.Approved, false, true, true, false)]
    [InlineData(CountStatus.Approved, true, false, true, false)]
    [InlineData(CountStatus.Approved, true, true, false, false)]
    public async Task While_a_full_count_goes_on_every_count_leads_to_the_next_place(CountStatus status, bool counts, bool operates, bool open, bool offered)
    {
        await using var office = new Office(counts ? Counter : [InventoryPermissions.CountsView]) { Places = Each(), Operates = operates, Open = open };
        await office.OpenCountAsync(office.Places[0].BinId, status, counts ? string.Empty : $"?tam={office.Id}");

        Assert.Equal(offered ? 1 : 0, office.Screen.Buttons("Sonraki raf").Count);
        Assert.Empty(office.Screen.Buttons("Sonraki onay"));
    }

    /// <summary>A finish whose answer was lost, or a count closed on another device: the live read brings the way on.</summary>
    [Fact]
    public async Task A_count_closed_elsewhere_offers_the_next_place_too()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting);
        Assert.Equal(0, office.RoundLists);

        office.Becomes(CountStatus.Approved);
        await office.UntilAsync("Sonraki raf");
        Assert.Equal(1, office.RoundLists);
    }

    [Fact]
    public async Task After_giving_up_a_count_the_next_place_is_offered()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting);

        await office.Screen.ClickAsync("İptal et");

        Assert.Single(office.Screen.Buttons("Sonraki raf"));
    }

    /// <summary>Ended on another device since: what is left then is a shelf with stock, as without a full count.</summary>
    [Fact]
    public async Task A_full_count_ended_meanwhile_is_not_gone_on_with()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        office.Open = false;

        await office.Screen.ClickAsync("Sonraki raf");

        Assert.StartsWith("ZZ01 rafı", Assert.Single(office.Questions), StringComparison.Ordinal);
        Assert.Equal($"/sayim/{office.NewCount}", office.Navigation.At);
    }

    [Fact]
    public async Task A_failed_look_for_the_full_count_is_made_again_with_the_next_answer()
    {
        await using var office = new Office(Counter) { Places = Each(), RoundListFails = true };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        Assert.Empty(office.Screen.Buttons("Sonraki raf"));

        office.RoundListFails = false;
        office.Becomes(CountStatus.Approved);
        await office.UntilAsync("Sonraki raf");
    }

    /// <summary>Who counts and approves goes on either way; on a phone the two stand beside each other, and the way back at the top alone.</summary>
    [Fact]
    public async Task Who_counts_and_approves_goes_on_either_way_after_an_approval()
    {
        await using var office = new Office(Approver) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting, $"?tam={office.Id}");
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Single(office.Screen.Buttons(CountRoundScreen.Back));

        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.Equal((1, 1), (office.Screen.Buttons("Sonraki raf").Count, office.Screen.Buttons("Sonraki onay").Count));

        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Equal(office.Places[4].BinId, Assert.Single(office.Started).BinId);
        Assert.Equal($"/sayim/{office.NewCount}?tam={office.Id}", office.Navigation.At);
    }

    /// <summary>"Vazgeç" to one shelf is no reason to be offered it for ever.</summary>
    [Fact]
    public async Task After_a_shelf_not_begun_the_next_one_is_offered()
    {
        await using var office = new Office(Counter) { Places = Each(), Answer = false };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);

        for (var i = 0; i < 3; i++)
        {
            await office.Screen.ClickAsync("Sonraki raf");
        }

        Assert.Equal(["AA05 rafı", "Gelenler sayıma", "AA05 rafı"], office.Questions.Select(q => string.Join(' ', q.Split(' ').Take(2))));
        Assert.Empty(office.Said);

        // The only one left is asked about again.
        var all = office.Places;
        office.Places = all[..5];
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.StartsWith("AA05 rafı", office.Questions[^1], StringComparison.Ordinal);
        Assert.Equal(4, office.Questions.Count);

        // It is of the count left behind: from another one the way goes on after that one's own shelf.
        office.Places = all;
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Approved, all[2].BinId);
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.StartsWith("AA05 rafı", office.Questions[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_full_count_a_shelf_not_begun_is_passed_over_too()
    {
        await using var office = new Office(Counter) { Open = false, Answer = false, Uncounted = ["ZZ01", "ZZ02"] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        for (var i = 0; i < 3; i++)
        {
            await office.Screen.ClickAsync("Sonraki raf");
        }

        office.Uncounted = ["ZZ01"];
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Equal(["ZZ01", "ZZ02", "ZZ01", "ZZ01"], office.Questions.Select(q => q.Split(' ')[0]));
    }

    /// <summary>Without a full count: a list of shelves with none left is said as such, and one that could not be read is not.</summary>
    [Fact]
    public async Task With_no_uncounted_shelf_left_it_says_so_and_not_when_they_could_not_be_read()
    {
        await using var office = new Office(Counter) { Open = false, Uncounted = [] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Equal(("Sayılmamış stoklu raf kalmadı.", Severity.Info), Last(office));

        office.UncountedFails = true;
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Equal(("Sunucuya ulaşılamadı.", Severity.Error), Last(office));
        Assert.Empty(office.Questions);

        static (string?, Severity) Last(Office office) => office.Screen.Service<ISnackbar>().ShownSnackbars.Last() is var said ? (said.Message, said.Severity) : default;
    }

    /// <summary>The full count known here ended and another was begun since: the way goes on in that one, and one that cannot be read is no end.</summary>
    [Theory]
    [InlineData("Sonraki raf", true)]
    [InlineData("Sonraki raf", false)]
    [InlineData("Sonraki onay", true)]
    [InlineData("Sonraki onay", false)]
    public async Task A_full_count_begun_since_the_known_one_ended_is_gone_on_with(string button, bool read)
    {
        await using var office = new Office(Approver) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        var since = Guid.NewGuid();
        office.OtherRounds[office.Id] = office.RoundOf(office.Id, Depo);
        office.OtherRounds[since] = read ? ApiResult<CountRoundDetail>.Success(office.Detail with { Header = office.Detail.Header with { Id = since } })
            : ApiResult<CountRoundDetail>.Failed(["Sunucuya ulaşılamadı."]);
        office.Since = since;

        await office.Screen.ClickAsync(button);

        // The page's own list; then the known one, the list again and the new one. The address gone to names a full count, which the page asks for.
        Assert.Equal((read ? 3 : 2, 2), (office.RoundLists, office.Reads));
        if (read)
        {
            Assert.Equal($"/sayim/{(button == "Sonraki raf" ? office.NewCount : office.Places[2].CountId)}?tam={since}", office.Navigation.At);
        }
        else
        {
            Assert.Equal(["Sunucuya ulaşılamadı."], office.Said);
            Assert.Empty(office.Navigation.Went);
        }

        Assert.DoesNotContain(office.Lists, l => l.State == CountState.Pending); // what waits is of the full count
    }

    /// <summary>The way back is the one known when the next place was found, not when it was asked for: the address turned out to name none of here meanwhile.</summary>
    [Theory]
    [InlineData("Sonraki raf")]
    [InlineData("Sonraki onay")]
    public async Task The_way_back_is_the_one_known_when_the_next_place_was_found(string button)
    {
        await using var office = new Office(Approver) { Open = false, Waiting = [Guid.NewGuid()] };
        office.OtherRounds[office.Id] = office.RoundOf(office.Id, Depo);
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting, $"?tam={office.Id}");
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        var strange = Guid.NewGuid();
        office.OtherRounds[strange] = ApiResult<CountRoundDetail>.Failed(["Tam sayım bulunamadı."]);
        TaskCompletionSource judging = new(TaskCreationOptions.RunContinuationsAsynchronously), finding = new(TaskCreationOptions.RunContinuationsAsynchronously);
        office.ReadHeld = judging.Task;
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/{office.Counted}?tam={strange}"); return Task.CompletedTask; });
        Assert.NotEmpty(office.Screen.Buttons(CountRoundScreen.Back));

        (office.Held, office.UncountedHeld) = (finding.Task, finding.Task);
        var pressed = office.Screen.ClickAsync(button);
        judging.SetResult();
        for (var i = 0; i < 100 && office.Screen.Buttons(CountRoundScreen.Back).Count > 0; i++)
        {
            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Back));
        finding.SetResult();
        await pressed;

        Assert.Equal($"/sayim/{(button == "Sonraki raf" ? office.NewCount : office.Waiting[0])}", office.Navigation.At);
    }

    [Fact]
    public async Task A_full_count_that_cannot_be_read_is_not_said_to_be_through()
    {
        await using var office = new Office(Approver) { Places = Each() };
        await office.OpenCountAsync(office.Places[0].BinId, CountStatus.Approved);
        office.ReadFails = true;

        await office.Screen.ClickAsync("Sonraki raf");
        await office.Screen.ClickAsync("Sonraki onay");

        Assert.All(office.Said, s => Assert.Equal("Sunucuya ulaşılamadı.", s));
        Assert.NotEmpty(office.Said);
        Assert.Empty(office.Questions);
        Assert.Empty(office.Navigation.Went);

        // A failed list of what waits is no empty one either.
        await using var approver = new Office(Approver) { Open = false, CountListFails = true };
        await approver.OpenCountAsync(Guid.NewGuid(), CountStatus.Approved);
        await approver.Screen.ClickAsync("Sonraki onay");
        Assert.Equal(["Sunucuya ulaşılamadı."], approver.Said);

        // Nor when it is not known whether one goes on at all.
        await using var other = new Office(Counter) { Open = false, RoundListFails = true };
        await other.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await other.Screen.ClickAsync("Sayımı bitir (0)");
        await other.Screen.ClickAsync("Sonraki raf");
        Assert.Equal("Sunucuya ulaşılamadı.", other.Said[^1]);
        Assert.Empty(other.Questions);
    }

    /// <summary>Review of 10b: a product chosen or typed that no line has would be counted as not there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_count_is_not_finished_with_a_product_not_added(bool chosen)
    {
        await using var office = new Office(Counter) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await (chosen ? office.ChooseProductAsync(Bearing) : office.TypeProductAsync("6204"));

        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Equal([CountTexts.NotAdded], office.Said);
        Assert.Contains(CountTexts.NotAdded, await office.HtmlAsync(), StringComparison.Ordinal);
        Assert.Contains("Sayımı bitir", await office.HtmlAsync(), StringComparison.Ordinal);

        await (chosen ? office.ChooseProductAsync(null) : office.TypeProductAsync(" "));
        Assert.DoesNotContain(CountTexts.NotAdded, await office.HtmlAsync(), StringComparison.Ordinal);
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Contains("Sayım gönderildi", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    private static readonly ProductStockForm Bearing = new(Guid.NewGuid(), "RLM000001", "6204", true, Guid.NewGuid(), "Adet", false, [], false, false);

    /// <summary>What was typed to find a product is gone once it is chosen, and once it is on the list.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task After_a_product_was_found_and_added_the_count_is_finished(bool added)
    {
        await using var office = new Office(Counter) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await office.TypeProductAsync("6204");
        Assert.Equal("6204", office.Screen.Parts<ProductPicker>().Single().Typed);
        await office.ChooseProductAsync(Bearing);
        Assert.Empty(office.Screen.Parts<ProductPicker>().Single().Typed);
        if (added)
        {
            await office.Screen.TypeAsync("Sayılan miktar", "3");
            await office.Screen.ClickAsync("Ekle");
        }
        else
        {
            await office.ChooseProductAsync(null);
        }

        await office.Screen.ClickAsync(added ? "Sayımı bitir (1)" : "Sayımı bitir (0)");
        Assert.Empty(office.Said);
        Assert.Contains("Sayım gönderildi", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>The search waits a moment after the last key; "Sayımı bitir" does not.</summary>
    [Fact]
    public async Task What_was_typed_just_now_is_not_missed()
    {
        await using var office = new Office(Counter) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        var typing = office.TypeProductAsync("6204");

        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Equal([CountTexts.NotAdded], office.Said);

        await typing;
        Assert.Contains(CountTexts.NotAdded, await office.HtmlAsync(), StringComparison.Ordinal); // the search done, it still stands there
    }

    /// <summary>Finished by a colleague and sent back, the box is an empty one: nothing typed or chosen before counts, nor is spoken of.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_was_typed_before_a_count_was_sent_back_does_not_stop_it(bool chosen)
    {
        await using var office = new Office(Counter) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await (chosen ? office.ChooseProductAsync(Bearing) : office.TypeProductAsync("6204"));
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Single(office.Said);

        office.Becomes(CountStatus.PendingApproval);
        await office.UntilAsync(CountTexts.ReadOnlyNote(CountStatus.PendingApproval, BinKind.Shelf));
        office.Becomes(CountStatus.Counting);
        await office.UntilAsync("Sayımı bitir (0)");
        Assert.DoesNotContain(CountTexts.NotAdded, await office.HtmlAsync(), StringComparison.Ordinal);

        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Single(office.Said);
        Assert.Contains("Sayım gönderildi", await office.HtmlAsync(), StringComparison.Ordinal);
    }

    /// <summary>A reader's code that came in while the window was open is as good as typed before it.</summary>
    [Fact]
    public async Task What_was_typed_under_the_window_stops_it_too()
    {
        await using var office = new Office(Counter, windows: true) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        await office.OpenWindowsAsync();
        for (var i = 0; i < 2; i++)
        {
            await office.TypeProductAsync(string.Empty);
            var pressed = office.Screen.ClickAsync("Sayımı bitir (0)");
            await office.UntilAsync("Gönder");
            await office.Screen.RunAsync(() => office.Screen.Parts<MudCheckBox<bool>>().Single().ValueChanged.InvokeAsync(true));
            await office.TypeProductAsync(i == 0 ? "6204" : string.Empty);
            await office.Screen.ClickAsync("Gönder");
            await pressed;
            Assert.Equal(i, office.Submitted);
            Assert.Equal([CountTexts.NotAdded], office.Said);
        }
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
        await using var office = new Office(Approver) { Open = false, Waiting = [Guid.NewGuid()] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);

        await office.Screen.ClickAsync("Onayla ve düzelt");
        await office.Screen.ClickAsync("Sonraki onay");

        Assert.Equal($"/sayim/{office.Waiting[0]}", office.Navigation.At);
        Assert.Equal((CountState.Pending, (Guid?)Depo), office.Lists[^1] is var asked ? (asked.State, asked.BranchId) : default);
    }

    /// <summary>In a full count the next one is the next place that waits, so one left undecided is passed by (review of 10b, 3).</summary>
    [Fact]
    public async Task A_count_left_undecided_is_passed_by()
    {
        await using var office = new Office(Approver) { Places = Each() };
        await office.OpenCountAsync(office.Places[2].BinId, CountStatus.PendingApproval, $"?tam={office.Id}&durum=onay", office.Places[2].CountId);
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Equal($"/sayim/{office.Places[3].CountId}?tam={office.Id}&durum=onay", office.Navigation.At);

        await office.GoOnAsync(office.Places[3].CountId!.Value, CountStatus.PendingApproval, office.Places[3].BinId);
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Equal($"/sayim/{office.Places[2].CountId}?tam={office.Id}&durum=onay", office.Navigation.At); // round again

        office.Places = office.Places[..3];
        await office.GoOnAsync(office.Places[2].CountId!.Value, CountStatus.PendingApproval, office.Places[2].BinId);
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Equal("Onay bekleyen başka sayım yok.", office.Said[^1]);

        // Cancelled, counted again and waiting: from the cancelled one the way on is the other count of the same shelf.
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Cancelled, office.Places[2].BinId);
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Equal($"/sayim/{office.Places[2].CountId}?tam={office.Id}&durum=onay", office.Navigation.At);
        Assert.Single(office.Said);
    }

    /// <summary>
    /// Review of 10b, I1: a decision that is not answered yet keeps the user at its count; one left by the browser's back button is
    /// answered later, and then says which count it is of and changes nothing on the page of another.
    /// </summary>
    [Theory]
    [InlineData("İptal et", null)]
    [InlineData("Onayla ve düzelt", null)]
    [InlineData("İptal et", "Sunucuya ulaşılamadı.")]
    [InlineData("Onayla ve düzelt", "Sunucuya ulaşılamadı.")]
    public async Task A_late_answer_to_a_decision_stays_with_its_count(string button, string? refused)
    {
        await using var office = new Office(Approver) { Places = Each(), DecisionRefused = refused };
        await office.OpenCountAsync(office.Places[2].BinId, CountStatus.PendingApproval);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.DecisionHeld = gate.Task;
        var pressed = office.Screen.ClickAsync(button);
        Assert.True(office.Screen.Button("Sonraki raf").Disabled);
        Assert.True(office.Screen.Button("Sonraki onay").Disabled);

        await office.GoOnAsync(Guid.NewGuid(), CountStatus.PendingApproval, office.Places[3].BinId);
        Assert.False(office.Screen.Button("Sonraki onay").Disabled); // nothing is being decided here
        var panel = office.Screen.Parts<CountReviewPanel>().Single();
        gate.SetResult();
        await pressed;

        Assert.Same(panel, office.Screen.Parts<CountReviewPanel>().Single());
        Assert.False(office.Screen.Button("Onayla ve düzelt").Disabled);
        Assert.StartsWith("SAY-000013: ", Assert.Single(office.Said), StringComparison.Ordinal);
        Assert.Equal(refused is not null, office.Said[0].Contains(refused ?? "ulaşılamadı", StringComparison.Ordinal));
        Assert.Empty(office.Navigation.Went);
    }

    /// <summary>
    /// At its own count a refusal stands in the bar that is always in view, whichever box it is about, until the next try; and the way
    /// on is open again. Under the table it was behind the bar (browser check of 10b).
    /// </summary>
    [Theory]
    [InlineData("İptal et", null)]
    [InlineData("İptal et", "note")]
    [InlineData("Onayla ve düzelt", null)]
    [InlineData("Onayla ve düzelt", "note")]
    [InlineData("Onayla ve düzelt", "reasonId")]
    public async Task A_refused_decision_says_so_where_it_was_pressed(string button, string? field)
    {
        const string Why = "Bu maldan sayımdan sonra MK-000001 ile giriş yapılmış.";
        await using var office = new Office(Approver) { Places = Each(), DecisionRefused = Why, DecisionField = field };
        await office.OpenCountAsync(office.Places[2].BinId, CountStatus.PendingApproval);
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);

        await office.Screen.ClickAsync(button);

        Assert.Contains(Why, await office.BarAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("bar-silent", await office.BarAsync(), StringComparison.Ordinal);
        Assert.Equal(field is null ? 1 : 2, (await office.HtmlAsync()).Split(Why).Length - 1); // at its box, too
        Assert.Empty(office.Said);
        Assert.False(office.Screen.Button("Sonraki raf").Disabled);
        Assert.False(office.Screen.Button("Sonraki onay").Disabled);

        // Sent again it is gone, so that the same words coming back are seen to be new.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.DecisionHeld = gate.Task;
        var pressed = office.Screen.ClickAsync(button);
        Assert.DoesNotContain(Why, await office.HtmlAsync(), StringComparison.Ordinal);
        gate.SetResult();
        await pressed;
        Assert.Contains(Why, await office.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>The counter's bar says it as well: the list above it may be long, and a snackbar is gone after a moment.</summary>
    [Fact]
    public async Task What_kept_a_count_from_being_finished_or_cancelled_stands_in_the_bar()
    {
        await using var office = new Office(Counter) { Open = false, DecisionRefused = "Sunucuya ulaşılamadı." };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.Counting);
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);
        await office.Screen.ClickAsync("İptal et");
        Assert.Contains("Sunucuya ulaşılamadı.", await office.BarAsync(), StringComparison.Ordinal);

        await office.TypeProductAsync("6204");
        await office.Screen.ClickAsync("Sayımı bitir (0)");
        Assert.Contains(CountTexts.NotAdded, await office.BarAsync(), StringComparison.Ordinal);
        Assert.DoesNotContain("Sunucuya ulaşılamadı.", await office.BarAsync(), StringComparison.Ordinal); // the next try

        await office.TypeProductAsync(string.Empty);
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);

        // It is said of this count only, and of this counting of it.
        await office.Screen.ClickAsync("İptal et");
        office.Becomes(CountStatus.PendingApproval);
        await office.UntilAsync(CountTexts.ReadOnlyNote(CountStatus.PendingApproval, BinKind.Shelf));
        office.Becomes(CountStatus.Counting);
        await office.UntilAsync("Sayımı bitir (0)");
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);
        await office.Screen.ClickAsync("İptal et");
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Counting);
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);

        // Nor of the next one when it comes late.
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.DecisionHeld = gate.Task;
        var pressed = office.Screen.ClickAsync("İptal et");
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Counting);
        gate.SetResult();
        await pressed;
        Assert.Contains("bar-silent", await office.BarAsync(), StringComparison.Ordinal);
    }

    /// <summary>What there is to decide comes first; decided, the way on does.</summary>
    [Fact]
    public async Task The_way_on_stands_back_while_there_is_something_to_decide()
    {
        await using var office = new Office(Approver) { Places = Each() };
        await office.OpenCountAsync(office.Places[2].BinId, CountStatus.PendingApproval);
        Assert.All(["Sonraki raf", "Sonraki onay"], b => Assert.Equal(Variant.Outlined, office.Screen.Button(b).Variant));

        await office.Screen.ClickAsync("Onayla ve düzelt");
        Assert.All(["Sonraki raf", "Sonraki onay"], b => Assert.Equal(Variant.Filled, office.Screen.Button(b).Variant));
        Assert.DoesNotContain("SAY-", Assert.Single(office.Said), StringComparison.Ordinal); // it is the count shown
    }

    /// <summary>The full count come through and its filter go along, whether it is the open one or an ended one.</summary>
    [Theory]
    [InlineData("Sonraki raf", true)]
    [InlineData("Sonraki raf", false)]
    [InlineData("Sonraki onay", true)]
    [InlineData("Sonraki onay", false)]
    public async Task The_way_on_keeps_the_way_back(string button, bool open)
    {
        await using var office = new Office(Approver) { Places = Each(), Open = open, Waiting = [Guid.NewGuid()] };
        office.OtherRounds[office.Id] = open ? ApiResult<CountRoundDetail>.Success(office.Detail) : office.RoundOf(office.Id, Depo);
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting, $"?tam={office.Id}&durum=onay");
        await office.Screen.ClickAsync("Sayımı bitir (0)");

        await office.Screen.ClickAsync(button);

        var next = button == "Sonraki raf" ? office.NewCount : open ? office.Places[2].CountId : office.Waiting[0];
        Assert.Equal($"/sayim/{next}?tam={office.Id}&durum=onay", office.Navigation.At);
    }

    [Fact]
    public async Task A_next_shelf_that_cannot_be_begun_says_why()
    {
        await using var office = new Office(Counter) { Places = Each(), StartRefused = "Bu raf SAY-000007 sayımında." };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        await office.Screen.ClickAsync("Sonraki raf");
        Assert.Equal([office.StartRefused], office.Said);
        Assert.Empty(office.Navigation.Went);
    }

    [Fact]
    public async Task The_next_count_to_approve_is_looked_for_once_by_a_double_press()
    {
        await using var office = new Office(Approver) { Open = false, Waiting = [Guid.NewGuid()] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = gate.Task;
        var button = office.Screen.Button("Sonraki onay");
        var pressed = office.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(new()), button.OnClick.InvokeAsync(new())));
        Assert.True(office.Screen.Button("Sonraki onay").Disabled);
        gate.SetResult();
        await pressed;

        Assert.Single(office.Lists);
        Assert.Single(office.Navigation.Went);
        Assert.False(office.Screen.Button("Sonraki onay").Disabled);
    }

    [Fact]
    public async Task The_next_shelf_is_begun_once_by_a_double_press()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.ReadHeld = gate.Task;
        var button = office.Screen.Button("Sonraki raf");
        var pressed = office.Screen.RunAsync(() => Task.WhenAll(button.OnClick.InvokeAsync(new()), button.OnClick.InvokeAsync(new())));
        gate.SetResult();
        await pressed;

        Assert.Single(office.Questions);
        Assert.Single(office.Started);
    }

    /// <summary>Blazor keeps the page for another count: which full count goes on is asked again there.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Whether_a_full_count_goes_on_is_asked_for_every_count(bool open)
    {
        await using var office = new Office(Counter) { Places = Each(), Open = open };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Approved);
        Assert.Equal(open ? 1 : 0, office.Screen.Buttons("Sonraki raf").Count);

        office.Open = !open;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.RoundListHeld = gate.Task;
        var going = office.GoOnAsync(Guid.NewGuid(), CountStatus.Approved);
        Assert.Empty(office.Screen.Buttons("Sonraki raf")); // not known yet
        gate.SetResult();
        await going;

        Assert.Equal(open ? 0 : 1, office.Screen.Buttons("Sonraki raf").Count);
    }

    /// <summary>An answer about the full count of a count left behind says nothing of the next one.</summary>
    [Fact]
    public async Task A_late_answer_about_the_full_count_stays_with_its_count()
    {
        await using var office = new Office(Counter) { Places = Each() };
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.RoundListHeld = gate.Task;
        office.Becomes(CountStatus.Approved);
        for (var i = 0; i < 100 && office.RoundLists == 0; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        (office.RoundListHeld, office.Open) = (Task.CompletedTask, false);
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Approved);
        Assert.Equal(2, office.RoundLists);
        gate.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);

        Assert.Empty(office.Screen.Buttons("Sonraki raf"));
    }

    /// <summary>So it is with the full count the address names; and another one named at the same count is followed.</summary>
    [Fact]
    public async Task The_full_count_of_the_address_is_judged_for_the_count_shown()
    {
        await using var office = new Office(Counter) { Places = Each() };
        var other = Guid.NewGuid();
        var unknown = ApiResult<CountRoundDetail>.Failed(["Tam sayım bulunamadı."]);
        office.OtherRounds[other] = unknown;
        await office.OpenCountAsync(office.Places[1].BinId, CountStatus.Counting, $"?tam={other}");
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Back));

        // The same count with another full count.
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/{office.Counted}?tam={office.Id}"); return Task.CompletedTask; });
        Assert.Single(office.Screen.Buttons(CountRoundScreen.Back));
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/{office.Counted}?tam={other}"); return Task.CompletedTask; });
        Assert.Empty(office.Screen.Buttons(CountRoundScreen.Back));

        // Another count: what was found out about the one before does not hold.
        office.OtherRounds[other] = office.RoundOf(other, Depo);
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Counting);
        Assert.Single(office.Screen.Buttons(CountRoundScreen.Back));

        // Nor does an answer about it that comes late.
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/{office.Counted}?tam={office.Id}"); return Task.CompletedTask; });
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        (office.OtherRounds[other], office.ReadHeld) = (unknown, gate.Task);
        await office.Screen.RunAsync(() => { office.Navigation.NavigateTo($"/sayim/{office.Counted}?tam={other}"); return Task.CompletedTask; });
        (office.OtherRounds[other], office.ReadHeld) = (office.RoundOf(other, Depo), Task.CompletedTask);
        await office.GoOnAsync(Guid.NewGuid(), CountStatus.Counting);
        gate.SetResult();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Assert.Single(office.Screen.Buttons(CountRoundScreen.Back));
    }

    [Theory]
    [InlineData(CountStatus.PendingApproval, true, true, true)]
    [InlineData(CountStatus.Approved, true, true, true)]
    [InlineData(CountStatus.Cancelled, true, true, true)]
    [InlineData(CountStatus.Counting, true, true, false)]
    [InlineData(CountStatus.PendingApproval, false, true, false)]
    [InlineData(CountStatus.PendingApproval, true, false, false)] // nothing to decide where the user may not
    public async Task An_approver_goes_on_from_every_count_that_waits_or_is_closed(CountStatus status, bool approves, bool operates, bool offered)
    {
        await using var office = new Office(approves ? Approver : Counter) { Open = false, Operates = operates };
        await office.OpenCountAsync(Guid.NewGuid(), status);
        Assert.Equal(offered ? 1 : 0, office.Screen.Buttons("Sonraki onay").Count);
    }

    /// <summary>K13's advice is to cancel: the way on is there then too, and after "Yeniden say".</summary>
    [Theory]
    [InlineData("İptal et")]
    [InlineData("Yeniden say")]
    public async Task After_a_count_was_cancelled_or_sent_back_the_next_one_is_offered(string button)
    {
        await using var office = new Office(Approver) { Open = false, Waiting = [Guid.NewGuid()] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);

        await office.Screen.ClickAsync(button);
        await office.Screen.ClickAsync("Sonraki onay");

        Assert.Equal($"/sayim/{office.Waiting[0]}", office.Navigation.At);

        // What was decided there says nothing of the next one.
        await office.GoOnAsync(office.Waiting[0], CountStatus.Counting);
        Assert.Empty(office.Screen.Buttons("Sonraki onay"));
    }

    [Fact]
    public async Task A_count_cancelled_elsewhere_offers_the_next_one_too()
    {
        await using var office = new Office(Approver) { Open = false, Waiting = [Guid.NewGuid()], CancelledElsewhere = true };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);

        await office.Screen.ClickAsync("Onayla ve düzelt");

        Assert.Empty(office.Screen.Buttons("Onayla ve düzelt"));
        Assert.Single(office.Screen.Buttons("Sonraki onay"));
    }

    /// <summary>The page was left while the next one was looked for (T2-06, P-4).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_next_waiting_count_moves_nobody_who_left(bool one)
    {
        await using var office = new Office(Approver) { Open = false, Waiting = one ? [Guid.NewGuid()] : [] };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await office.Screen.ClickAsync("Onayla ve düzelt");
        var said = office.Said.Count;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        office.Held = gate.Task;

        var pressed = office.Screen.ClickAsync("Sonraki onay");
        await office.Screen.LeaveAsync<CountPage>();
        gate.SetResult();
        await pressed;

        Assert.Empty(office.Navigation.Went);
        Assert.Equal(said, office.Said.Count);
    }

    [Fact]
    public async Task With_nothing_left_to_approve_it_says_so()
    {
        await using var office = new Office(Approver) { Open = false };
        await office.OpenCountAsync(Guid.NewGuid(), CountStatus.PendingApproval);
        await office.Screen.ClickAsync("Onayla ve düzelt");
        await office.Screen.ClickAsync("Sonraki onay");
        Assert.Contains("Onay bekleyen sayım kalmadı.", office.Said);
        Assert.Empty(office.Navigation.Went);
    }

    private sealed class Office : IAsyncDisposable
    {
        private readonly string[] rights;
        private HtmlRootComponent root;
        private CountStatus status;
        private Guid counted;
        private static readonly Guid me = Guid.NewGuid();
        private readonly Dictionary<string, Guid> shelves = [];
        private readonly List<CountLineInfo> lines = [];

        /// <summary>With <paramref name="windows"/> a dialog is drawn; else it is answered here.</summary>
        public Office(string[] permissions, bool windows = false) => (rights, Screen) = (permissions, ComponentRenderer.CreateFor(permissions, services =>
        {
            if (!windows)
            {
                AddDialogs(services);
            }

            services.AddSingleton<ILiveTransport>(Live);
            services.AddSingleton<NavigationManager>(Navigation);
            services.AddSupplyValueFromQueryProvider();
            services.AddSingleton(Fake.Of<IFileDownloader>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IExcelClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<ISearchClient>((name, _) => Task.FromResult<object>(name == nameof(ISearchClient.SearchAsync)
                ? ApiResult<SearchResponse>.Failed(["Bulunamadı."])
                : name == nameof(ISearchClient.ResolveAsync) ? ApiResult<SearchResolveResult>.Success(new(SearchResolveKind.Product, null, [Bearing.ProductId], null, null))
                : ApiResult<CurrentDeviceResponse>.Failed(["Aygıt yok."]))));
            services.AddSingleton(Fake.Of<ICountRoundsClient>(async (name, args) =>
            {
                await (name == nameof(ICountRoundsClient.CloseAsync) ? Held : Task.CompletedTask);
                if (name == nameof(ICountRoundsClient.ListAsync))
                {
                    var list = List((CountRoundQuery)args[0]!); // as they stood when they were asked for
                    await RoundListHeld;
                    return list;
                }

                if (name == nameof(ICountRoundsClient.GetAsync))
                {
                    var answer = Get((Guid)args[0]!); // as it stood when it was asked
                    await ReadHeld;
                    return answer;
                }

                return name switch
                {
                    nameof(ICountRoundsClient.StartAsync) => Begin((StartCountRoundRequest)args[0]!),
                    nameof(ICountRoundsClient.CloseAsync) => End((CloseCountRoundRequest)args[1]!),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<ICountsClient>(async (name, args) =>
            {
                if (name is nameof(ICountsClient.ApproveAsync) or nameof(ICountsClient.CancelAsync))
                {
                    var answer = Decide(name); // of the count it was asked for
                    await DecisionHeld;
                    return answer;
                }

                await (name == nameof(ICountsClient.ListAsync) ? Held : name == nameof(ICountsClient.GetUncountedAsync) ? UncountedHeld : name == nameof(ICountsClient.GetSummaryAsync) ? SummaryHeld : Task.CompletedTask);
                return name switch
                {
                    nameof(ICountsClient.GetSummaryAsync) => Summarize((Guid?)args[0]),
                    nameof(ICountsClient.ListAsync) => Counts((CountListQuery)args[0]!),
                    nameof(ICountsClient.StartAsync) => Start((StartCountRequest)args[0]!),
                    nameof(ICountsClient.GetAsync) => ApiResult<CountDetail>.Success(Count(counted, status, Mine ? me : null) with { Lines = [.. lines] }),
                    nameof(ICountsClient.GetUncountedAsync) => UncountedFails ? ApiResult<UncountedBinList>.Failed(["Sunucuya ulaşılamadı."]) : ApiResult<UncountedBinList>.Success(new(
                        Uncounted.Count, 0, [.. Uncounted.Select(c => new UncountedBin(shelves.TryGetValue(c, out var id) ? id : shelves[c] = Guid.NewGuid(), c, true, null, null, null))])),
                    nameof(ICountsClient.GetReviewAsync) => ApiResult<CountReview>.Success(new(Count(counted, status).Header, [], [], "stamp", [])),
                    nameof(ICountsClient.AddLinesAsync) => ApiResult<CountDetail>.Success(Added((AddCountLinesRequest)args[1]!)),
                    nameof(ICountsClient.SubmitAsync) => Submit(),
                    _ => throw new NotSupportedException(name),
                };
            }));
            services.AddSingleton(Fake.Of<IJobsClient>((name, _) => throw new NotSupportedException(name)));
            services.AddSingleton(Fake.Of<IPutBackClient>((_, args) =>
            {
                PutBacksAsked.Add((Guid?)args[0]);
                return Task.FromResult<object>(PutBacks is { } documents ? ApiResult<PutBackSummary>.Success(new(documents)) : ApiResult<PutBackSummary>.Failed(["Okunamadı."]));
            }));
            services.AddSingleton(Fake.Of<IStockOperationsClient>((name, _) => Task.FromResult<object>(
                name == nameof(IStockOperationsClient.GetFormAsync) ? ApiResult<ProductStockForm>.Success(Bearing) : ApiResult<IReadOnlyList<StockReasonInfo>>.Success([new(Guid.NewGuid(), "Sayım farkı", StockReasonScope.CountDifference, false, 1, true)]))));
            services.AddSingleton(Fake.Of<IInventoryClient>((name, _) => Task.FromResult<object>(name == nameof(IInventoryClient.GetBinBranchesAsync)
                ? ApiResult<IReadOnlyList<BinBranchSummary>>.Success([new(Depo, "DEPO", "Depo", Operates, 9, 9)])
                : ApiResult<IReadOnlyList<StorageConditionInfo>>.Success([]))));
        }, me));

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

        /// <summary>An approval or a cancelling is refused, about <see cref="DecisionField"/>.</summary>
        public string? DecisionRefused { get; init; }

        public string? DecisionField { get; init; }

        /// <summary>An approval or a cancelling is answered after this.</summary>
        public Task DecisionHeld { get; set; } = Task.CompletedTask;

        /// <summary>The list of full counts is answered after this, as it stood when it was asked for.</summary>
        public Task RoundListHeld { get; set; } = Task.CompletedTask;

        /// <summary>How often a window sent the count.</summary>
        public int Submitted { get; private set; }

        /// <summary>The list of counts and the end of a full count are answered after this.</summary>
        public Task Held { get; set; } = Task.CompletedTask;

        public IReadOnlyList<Guid> Waiting { get; init; } = [];

        /// <summary>What the window "Tam sayımı başlat" is closed with.</summary>
        public TaskCompletionSource<object> Window { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Shelves with stock that nobody counted lately.</summary>
        public IReadOnlyList<string> Uncounted { get; set; } = ["ZZ01"];

        public bool UncountedFails { get; set; }

        /// <summary>The list of those shelves is answered after this.</summary>
        public Task UncountedHeld { get; set; } = Task.CompletedTask;

        /// <summary>A full count begun on another device after the one of the page; it is read from <see cref="OtherRounds"/>.</summary>
        public Guid? Since { get; set; }

        /// <summary>The user began the count shown.</summary>
        public bool Mine { get; init; }

        /// <summary>The id of the count shown.</summary>
        public Guid Counted { get; private set; }

        /// <summary>What reading any other full count comes to.</summary>
        public Dictionary<Guid, ApiResult<CountRoundDetail>> OtherRounds { get; } = [];

        public bool RoundListFails { get; set; }

        public bool CountListFails { get; init; }

        /// <summary>The refusal of the start is no answer at all.</summary>
        public bool BeginLost { get; init; }

        /// <summary>The refusal of the end is a lost answer: it ended.</summary>
        public bool CloseLost { get; init; }

        /// <summary>A full count is answered after this, as it stood when it was asked.</summary>
        public Task ReadHeld { get; set; } = Task.CompletedTask;

        public Task SummaryHeld { get; init; } = Task.CompletedTask;

        public List<Guid?> SummariesAsked { get; } = [];

        public int RoundLists { get; private set; }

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

        /// <summary>An ended one of a location.</summary>
        public ApiResult<CountRoundDetail> RoundOf(Guid id, Guid branch) =>
            ApiResult<CountRoundDetail>.Success(new(Item(id, "TS-000001", false) with { BranchId = branch }, "Depo", Places));

        private ApiResult<CountRoundPage> List(CountRoundQuery query)
        {
            RoundLists++;
            if (RoundListFails)
            {
                return ApiResult<CountRoundPage>.Failed(["Sunucuya ulaşılamadı."]);
            }

            CountRoundItem[] items = [.. Open ? [Detail.Header with { Id = Since ?? Id }] : Array.Empty<CountRoundItem>(), .. Enumerable.Range(1, Ended).Reverse().Select(i => Item(Guid.NewGuid(), $"TS-{i:D6}", false))];
            return ApiResult<CountRoundPage>.Success(new(items.Length, [.. items.Skip(query.Skip).Take(query.Take)]));
        }

        private ApiResult<CountRoundDetail> Get(Guid id)
        {
            Reads++;
            return OtherRounds.TryGetValue(id, out var other) ? other : ReadFails ? ApiResult<CountRoundDetail>.Failed(["Sunucuya ulaşılamadı."]) : ApiResult<CountRoundDetail>.Success(Detail);
        }

        private ApiResult<CountRoundDetail> Begin(StartCountRoundRequest request)
        {
            Begun.Add(request);
            return BeginRefused is { } why ? ApiResult<CountRoundDetail>.Failed(new ApiResult { Errors = [why], NoAnswer = BeginLost }) : ApiResult<CountRoundDetail>.Success(Detail);
        }

        private ApiResult<CountRoundDetail> End(CloseCountRoundRequest request)
        {
            Closed.Add(request);
            if (CloseRefused is { } why)
            {
                Open = Open && !CloseLost;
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

        private ApiResult<CountSummary> Summarize(Guid? branch)
        {
            SummariesAsked.Add(branch);
            return ApiResult<CountSummary>.Success(Summary);
        }

        private ApiResult<CountList> Counts(CountListQuery query)
        {
            Lists.Add(query);
            if (CountListFails)
            {
                return ApiResult<CountList>.Failed(["Sunucuya ulaşılamadı."]);
            }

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

        private object Decide(string name) => name == nameof(ICountsClient.ApproveAsync)
            ? DecisionRefused is { } not ? ApiResult<ApproveCountResult>.Failed(Refusal(not)) : Approve()
            : DecisionRefused is { } why ? ApiResult<CountDetail>.Failed(Refusal(why)) : ApiResult<CountDetail>.Success(Count(counted, status = CountStatus.Cancelled));

        private ApiResult Refusal(string why) => new()
        {
            Errors = [why],
            Fields = DecisionField is { } field ? new Dictionary<string, IReadOnlyList<string>> { [field] = [why] } : [],
        };

        private CountDetail Added(AddCountLinesRequest request)
        {
            lines.AddRange(request.Lines.Select(l => new CountLineInfo(l.LineId, l.ProductId, "RLM000001", "6204", Guid.NewGuid(), string.Empty, l.Quantity, Guid.NewGuid(), "Adet", null, null)));
            return Count(counted, status) with { Lines = [.. lines] };
        }

        private ApiResult<SubmitCountResult> Submit()
        {
            Submitted++;
            return ApiResult<SubmitCountResult>.Success(new(status = CountStatus.PendingApproval));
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

        private static CountDetail Count(Guid bin, CountStatus status, Guid? by = null) => new(
            new CountListItem(Guid.NewGuid(), "SAY-000013", Depo, "DEPO", bin, "AA02", status, default, by, null, 0, false, null), null, []);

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

            if ((string)args[0]! == "Yeniden say")
            {
                status = CountStatus.Counting;
                return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(Count(counted, status)))));
            }

            status = CountStatus.PendingApproval;
            return Task.FromResult<object>(Fake.Of<IDialogReference>((_, _) => Task.FromResult<object>(DialogResult.Ok(new SubmitCountResult(CountStatus.PendingApproval)))));
        }));

        public async Task<string> OpenAsync(string query = "")
        {
            Navigation.Start($"/sayim/tam/{Id}{query}");
            root = await Screen.ShowAsync<CountRoundDetailPage>(new() { [nameof(CountRoundDetailPage.Id)] = Id });
            return await HtmlAsync();
        }

        /// <summary>The text in the product box, as after its keys; done once the search for it is.</summary>
        public Task TypeProductAsync(string text) => Screen.RunAsync(() => Screen.Parts<MudTextField<string>>().Single(b => b.Placeholder?.StartsWith("Ürün:", StringComparison.Ordinal) == true).ValueChanged.InvokeAsync(text));

        /// <summary>Read by a barcode reader, or taken out of the box again.</summary>
        public Task ChooseProductAsync(ProductStockForm? form) => Screen.RunAsync(() => form is null
            ? Screen.Parts<MudIconButton>().Single(b => b.UserAttributes.TryGetValue("aria-label", out var said) && said is "Ürünü değiştir").OnClick.InvokeAsync(new())
            : Screen.Parts<ProductSearchBox>().Single().OnEnter.InvokeAsync(form.Designation));

        /// <summary>The page's windows open for real; the drawing is of them from now on.</summary>
        public async Task OpenWindowsAsync() => root = await Screen.ShowAsync<MudDialogProvider>([]);

        public async Task OpenCountAsync(Guid bin, CountStatus now, string query = "", Guid? id = null)
        {
            (counted, status, Counted) = (bin, now, id ?? Guid.NewGuid());
            Navigation.Start($"/sayim/{Counted}{query}");
            root = await Screen.ShowAsync<CountPage>(new() { [nameof(CountPage.Id)] = Counted });
        }

        /// <summary>Another device moved the count on.</summary>
        public void Becomes(CountStatus now)
        {
            status = now;
            Live.Send(new LiveSignal(LiveTopic.Counts, [], [], [Depo]));
        }

        /// <summary>The same page, for another count.</summary>
        public Task GoOnAsync(Guid id, CountStatus now, Guid? bin = null)
        {
            (status, counted) = (now, bin ?? counted);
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

        /// <summary>The tab, where its window opens for real.</summary>
        public async Task OpenTabWithWindowsAsync()
        {
            await OpenTabAsync(Depo);
            root = await Screen.ShowAsync<MudDialogProvider>([]);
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

        /// <summary>The bar that stays at the bottom of the screen, the last of the page, with all that stands in it.</summary>
        public async Task<string> BarAsync()
        {
            var html = await HtmlAsync();
            return html[html.IndexOf("class=\"count-bar", StringComparison.Ordinal)..];
        }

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

        /// <summary>Where the page took the user, and whether in the place of where they were.</summary>
        public List<(string To, bool Replace)> Went { get; } = [];

        /// <summary>The address without the host.</summary>
        public string At => new Uri(Uri).PathAndQuery;

        /// <summary>The address a page is opened at.</summary>
        public void Start(string uri) => Uri = ToAbsoluteUri(uri).AbsoluteUri;

        protected override void NavigateToCore(string uri, NavigationOptions options)
        {
            Uri = ToAbsoluteUri(uri).AbsoluteUri;
            Went.Add((At, options.ReplaceHistoryEntry));
            NotifyLocationChanged(false);
        }
    }
}
