using System.Collections.Specialized;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Live;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.IntegrationTests;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Tests.Core;

public sealed class WorkspaceTabsTests : IDisposable
{
    private readonly UiPump ui = new();
    private readonly TestLogs logs = new();
    private readonly FakeLine line = new();
    private readonly WorkspaceLive live;
    private readonly ServiceProvider services;
    private readonly WorkspaceTabs tabs;
    private readonly List<string> refused = [];

    public WorkspaceTabsTests()
    {
        live = new WorkspaceLive(() => line, ui);
        services = new ServiceCollection()
            .AddSingleton<TimeProvider>(new ManualTimeProvider())
            .AddSingleton(live)
            .AddScoped<TabLiveTransport>()
            .AddScoped<ILiveTransport>(scope => scope.GetRequiredService<TabLiveTransport>())
            .AddScoped<LiveUpdates>()
            .BuildServiceProvider(validateScopes: true);
        tabs = new WorkspaceTabs(ui, logs.CreateLogger<WorkspaceTabs>());
        tabs.Refused += refused.Add;
    }

    public void Dispose()
    {
        services.Dispose();
        ui.Dispose();
        logs.Dispose();
    }

    [Fact]
    public Task The_first_tab_is_the_home_view_and_stays() => ui.RunAsync(async () =>
    {
        Assert.Equal([tabs.Home], tabs.All);
        Assert.Equal((true, "/", "Ana Sayfa"), (tabs.Home.IsPinned, tabs.Home.Address, tabs.Home.Title));
        Assert.Same(tabs.Home, tabs.Active);
        Assert.False(await tabs.CloseAsync(tabs.Home));
        Assert.Equal([tabs.Home], tabs.All);
    });

    [Fact]
    public Task What_is_chosen_on_the_home_view_opens_beside_it() => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);

        Assert.False(home.Move("/urun-kartlari?ara=6204"));

        Assert.Equal(["/", "/urun-kartlari?ara=6204"], Addresses());
        Assert.Same(tabs.All[1], tabs.Active);
        Assert.Equal("/", home.Address);
        // A link of the home view to itself opens nothing.
        Assert.True(home.Move("/"));
        Assert.Equal(2, tabs.All.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_home_view_comes_back_when_its_page_went_elsewhere_without_asking() => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);

        home.Go("/stok-durumu");

        Assert.Equal(["/"], home.SentTo);
        Assert.Equal(["/", "/stok-durumu"], Addresses());
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("/siparisler")]
    [InlineData("/siparisler?durum=toplanacak")]
    [InlineData("/Siparisler/")]
    public Task A_screen_of_the_menu_goes_to_the_tab_that_shows_it_whatever_it_is_filtered_by(string address) => ui.RunAsync(() =>
    {
        var there = tabs.OpenNew(address);
        tabs.Activate(tabs.Home);

        Assert.Same(there, tabs.ShowScreen(Screen("/siparisler")));

        Assert.Same(there, tabs.Active);
        Assert.Equal(2, tabs.All.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_tab_that_went_on_to_a_page_under_the_screen_does_not_count() => ui.RunAsync(() =>
    {
        var page = Load(tabs.ShowScreen(Screen("/siparisler"))!);
        Assert.True(page.Move("/siparisler/0193a5d2"));

        var list = tabs.ShowScreen(Screen("/siparisler"));

        Assert.Equal(["/", "/siparisler/0193a5d2", "/siparisler"], Addresses());
        Assert.Same(list, tabs.Active);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_file_has_a_tab_of_its_own_in_front_that_is_called_as_the_file() => ui.RunAsync(() =>
    {
        tabs.Show(true);
        var file = new ExcelFile("TK-000002-R1.pdf", [1, 2, 3]);

        var tab = tabs.OpenDocument(file)!;

        Assert.Same(tab, tabs.Active);
        Assert.Equal((true, true, false), (tab.IsDocument, tab.IsShown, tab.IsPinned));
        Assert.Equal(("TK-000002-R1.pdf", TabLabel.DocumentIcon), (tab.Title, tab.Icon));
        Assert.Same(file, tab.Document);
        Assert.False(tabs.Home.IsDocument);
        // The same quote opened twice is two files: a draft may have changed in between.
        Assert.NotSame(tab, tabs.OpenDocument(file));
        return Task.CompletedTask;
    });

    /// <summary>Its bytes are in no file, so what is in the tab is all there is of it.</summary>
    [Fact]
    public Task A_file_goes_with_its_tab_which_asks_nobody() => ui.RunAsync(async () =>
    {
        var first = tabs.OpenDocument(new ExcelFile("bir.pdf", [1]))!;
        var second = tabs.OpenDocument(new ExcelFile("iki.pdf", [2]))!;

        Assert.True(first.MayLeaveAsync().IsCompletedSuccessfully);
        Assert.True(await tabs.CloseAsync(first));
        Assert.Null(first.Document);
        Assert.Equal("bir.pdf", first.Title);

        tabs.CloseAll();
        Assert.Null(second.Document);
    });

    [Fact]
    public Task Nobody_comes_to_a_file_by_an_address() => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);
        var file = tabs.OpenDocument(new ExcelFile("teklif.pdf", [1]))!;

        Assert.Same(tabs.Home, tabs.ShowScreen("/"));
        Assert.Null(tabs.OpenNew(file.Address));
        tabs.Activate(file);
        Assert.False(home.Move("/gorevler"));
        Assert.Equal("/gorevler", tabs.Active.Address);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_file_counts_among_the_twelve_and_has_no_room_in_a_closed_workspace() => ui.RunAsync(() =>
    {
        while (tabs.All.Count < WorkspaceTabs.Most)
        {
            Assert.NotNull(tabs.OpenDocument(new ExcelFile("teklif.pdf", [1])));
        }

        Assert.Null(tabs.OpenDocument(new ExcelFile("teklif.pdf", [1])));
        Assert.Null(tabs.OpenEmpty());
        Assert.Equal([DesktopTexts.TooManyTabs, DesktopTexts.TooManyTabs], refused);

        tabs.CloseAll();
        Assert.Null(tabs.OpenDocument(new ExcelFile("teklif.pdf", [1])));
        Assert.Empty(tabs.All);
        Assert.Equal(2, refused.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_file_that_is_shown_anew_is_not_broken_any_more() => ui.RunAsync(() =>
    {
        var tab = tabs.OpenDocument(new ExcelFile("teklif.pdf", [1]))!;
        tab.Titled("about:blank");
        tabs.PermissionsChanged();
        tab.Broke();
        Assert.Equal((true, false, "teklif.pdf"), (tab.IsBroken, tab.HasOldPermissions, tab.Title));

        tab.StartsAnew();

        Assert.False(tab.IsBroken);
        Assert.NotNull(tab.Document);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Of_several_tabs_with_a_screen_the_one_in_front_stays_there() => ui.RunAsync(() =>
    {
        tabs.OpenNew("/stok-durumu");
        var second = tabs.OpenNew("/stok-durumu");

        tabs.ShowScreen("/stok-durumu");

        Assert.Same(second, tabs.Active);
        return Task.CompletedTask;
    });

    [Fact]
    public Task Another_tab_is_always_another_and_one_behind_leaves_the_front_alone() => ui.RunAsync(() =>
    {
        var first = tabs.OpenNew("/stok-durumu");
        var second = tabs.OpenNew("/stok-durumu", behind: true);

        Assert.NotSame(first, second);
        Assert.Same(first, tabs.Active);
        Assert.Equal(3, tabs.All.Count);
        return Task.CompletedTask;
    });

    [Fact]
    public Task An_empty_tab_shows_the_home_view_and_is_a_tab_like_any_other() => ui.RunAsync(async () =>
    {
        var empty = tabs.OpenEmpty()!;
        var page = Load(empty);
        Assert.Equal((false, "/", "Ana Sayfa"), (empty.IsPinned, empty.Address, empty.Title));

        Assert.True(page.Move("/stok-durumu"));

        Assert.Equal(["/", "/stok-durumu"], Addresses());
        Assert.Empty(page.SentTo);
        Assert.True(await tabs.CloseAsync(empty));
    });

    [Fact]
    public Task A_link_in_a_tab_stays_in_it() => ui.RunAsync(() =>
    {
        tabs.OpenNew("/hareketler", behind: true);
        var page = Load(tabs.OpenNew("/stok-durumu")!);

        Assert.True(page.Move("/hareketler"));

        Assert.Equal(["/", "/hareketler", "/hareketler"], Addresses());
        Assert.Same(tabs.All[2], tabs.Active);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_link_of_the_home_view_with_a_query_sends_the_tab_of_that_screen_there() => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);
        var orders = Load(tabs.OpenNew("/siparisler")!);

        home.Move("/siparisler?durum=toplanacak");
        home.Move("/siparisler?durum=toplanacak");
        home.Move("/siparisler");

        Assert.Equal(["/siparisler?durum=toplanacak"], orders.SentTo);
        Assert.Equal(["/", "/siparisler?durum=toplanacak"], Addresses());
        Assert.Same(tabs.All[1], tabs.Active);

        // A tab without a page cannot be sent anywhere.
        tabs.All[1].Broke();
        home.Move("/siparisler?durum=mal-geldi");
        Assert.Equal(["/", "/siparisler?durum=toplanacak", "/siparisler?durum=mal-geldi"], Addresses());
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_thirteenth_tab_is_refused_with_the_reason_whoever_asks_for_it() => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);
        for (var another = 2; another <= 12; another++)
        {
            Assert.NotNull(tabs.OpenNew("/stok-durumu"));
        }

        tabs.Activate(tabs.Home);
        Assert.Null(tabs.OpenNew("/hareketler"));
        Assert.Null(tabs.OpenEmpty());
        Assert.Null(tabs.ShowScreen(Screen("/siparisler")));
        Assert.False(home.Move("/hareketler"));

        Assert.Equal(12, tabs.All.Count);
        Assert.Same(tabs.Home, tabs.Active);
        Assert.Equal(Enumerable.Repeat("En çok 12 sekme açılabilir. Birini kapatıp yeniden deneyin.", 4), refused);
        // What is open can still be gone to.
        Assert.NotNull(tabs.ShowScreen("/stok-durumu"));
        return Task.CompletedTask;
    });

    [Theory]
    [InlineData("https://baska.ornek/")]
    [InlineData("//baska.ornek/")]
    [InlineData("javascript:alert(1)")]
    public Task What_is_not_inside_the_app_is_refused_everywhere(string address) => ui.RunAsync(() =>
    {
        var home = Load(tabs.Home);
        var page = Load(tabs.OpenNew("/stok-durumu")!);

        Assert.Null(tabs.OpenNew(address));
        Assert.Null(tabs.ShowScreen(address));
        Assert.False(home.Move(address));
        Assert.False(page.Move(address));
        page.Go(address);
        home.Go(address);

        Assert.Equal(["/", "/stok-durumu"], Addresses());
        return Task.CompletedTask;
    });

    [Fact]
    public Task The_neighbour_on_the_right_comes_to_the_front_else_the_one_on_the_left() => ui.RunAsync(async () =>
    {
        var (a, b, c) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!, tabs.OpenNew("/c")!);
        tabs.Activate(b);

        Assert.True(await tabs.CloseAsync(b));
        Assert.Same(c, tabs.Active);
        Assert.True(await tabs.CloseAsync(c));
        Assert.Same(a, tabs.Active);
        Assert.True(await tabs.CloseAsync(a));
        Assert.Same(tabs.Home, tabs.Active);
    });

    [Fact]
    public Task Closing_a_tab_behind_leaves_the_front_alone() => ui.RunAsync(async () =>
    {
        var (behind, between, front) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!, tabs.OpenNew("/c")!);
        var page = Load(behind);

        Assert.True(await tabs.CloseAsync(behind));

        Assert.Equal(1, page.Questions);
        Assert.Equal([tabs.Home, between, front], tabs.All);
        Assert.Same(front, tabs.Active);
    });

    [Fact]
    public Task A_page_with_unsaved_changes_asks_where_it_is_seen_and_the_answer_counts() => ui.RunAsync(async () =>
    {
        var (tab, front) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!);
        var page = Load(tab);
        page.Unsaved = new();

        var closing = tabs.CloseAsync(tab);
        Assert.Same(tab, tabs.Active);
        page.Unsaved.SetResult(false);
        Assert.False(await closing);
        Assert.Equal([tabs.Home, tab, front], tabs.All);

        page.Unsaved = new();
        closing = tabs.CloseAsync(tab);
        page.Unsaved.SetResult(true);
        Assert.True(await closing);
        Assert.Equal([tabs.Home, front], tabs.All);
    });

    [Fact]
    public Task All_others_close_behind_the_one_that_stays_and_the_home_view_stays_too() => ui.RunAsync(async () =>
    {
        var (a, staying, c) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!, tabs.OpenNew("/c")!);
        tabs.Show(true);
        List<WorkspaceTab> shown = [];
        foreach (var tab in tabs.All)
        {
            tab.PropertyChanged += (_, _) => shown.AddRange(tab.IsShown ? [tab] : []);
        }

        await tabs.CloseOthersAsync(staying);

        Assert.Equal([tabs.Home, staying], tabs.All);
        Assert.Same(staying, tabs.Active);
        Assert.Equal([staying], shown);

        await tabs.CloseOthersAsync(tabs.Home);
        Assert.Equal([tabs.Home], tabs.All);
        Assert.Same(tabs.Home, tabs.Active);
    });

    [Fact]
    public Task Each_of_the_others_asks_its_own_question_and_the_first_stay_ends_it() => ui.RunAsync(async () =>
    {
        var (staying, first, second, third) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!, tabs.OpenNew("/c")!, tabs.OpenNew("/d")!);
        var (mine, leaves, stays, never) = (Load(staying), Load(first), Load(second), Load(third));
        mine.Unsaved = new();
        leaves.Unsaved = new();
        stays.Unsaved = new();

        var closing = tabs.CloseOthersAsync(staying);
        Assert.Same(first, tabs.Active);
        leaves.Unsaved.SetResult(true);
        await ui.IdleAsync();
        Assert.Same(second, tabs.Active);
        stays.Unsaved.SetResult(false);
        await closing;

        Assert.Equal([tabs.Home, staying, second, third], tabs.All);
        Assert.Same(second, tabs.Active);
        Assert.Equal((0, 1, 1, 0), (mine.Questions, leaves.Questions, stays.Questions, never.Questions));
    });

    /// <summary>While one of the others asks, the person closes the very tab that was to stay.</summary>
    [Fact]
    public Task The_others_go_on_closing_when_the_one_that_was_to_stay_is_gone() => ui.RunAsync(async () =>
    {
        var (staying, asking) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!);
        var page = Load(asking);
        page.Unsaved = new();

        var closing = tabs.CloseOthersAsync(staying);
        Assert.True(await tabs.CloseAsync(staying));
        page.Unsaved.SetResult(true);
        await closing;

        Assert.Equal([tabs.Home], tabs.All);
        Assert.Same(tabs.Home, tabs.Active);
    });

    [Fact]
    public Task A_question_that_is_open_is_not_asked_a_second_time() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/a")!;
        var page = Load(tab);
        page.Unsaved = new();

        var (first, second) = (tabs.CloseAsync(tab), tabs.CloseAsync(tab));
        page.Unsaved.SetResult(true);

        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal(1, page.Questions);
        Assert.Equal([tabs.Home], tabs.All);
    });

    /// <summary>The person went to another tab without answering, and presses the same button again.</summary>
    [Fact]
    public Task A_question_left_open_comes_to_the_front_again_for_whoever_presses_the_button_once_more() => ui.RunAsync(async () =>
    {
        var (tab, other) = (tabs.OpenNew("/a")!, tabs.OpenNew("/b")!);
        var page = Load(tab);
        page.Unsaved = new();
        var closing = tabs.CloseAsync(tab);
        tabs.Activate(other);

        var again = tabs.CloseAsync(tab);
        Assert.Same(tab, tabs.Active);
        tabs.Activate(other);
        var leaving = tabs.MayLeaveAsync();
        Assert.Same(tab, tabs.Active);

        page.Unsaved.SetResult(false);
        Assert.Equal((false, false, false), (await closing, await again, await leaving));
        Assert.Equal(1, page.Questions);
    });

    [Fact]
    public Task A_broken_tab_is_closed_without_a_question() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/a")!;
        var page = Load(tab);
        page.Unsaved = new();
        tab.Broke();

        Assert.True(tab.IsBroken);
        Assert.True(await tabs.CloseAsync(tab));
        Assert.Equal(0, page.Questions);
    });

    [Fact]
    public Task One_that_breaks_while_its_question_is_open_closes_too() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/a")!;
        Load(tab).Unsaved = new();

        var closing = tabs.CloseAsync(tab);
        tab.Broke();

        Assert.True(await closing);
    });

    /// <summary>A link the router does not know, or "Yeniden aç" over a page that does not respond: nobody has said that what was typed may go.</summary>
    [Fact]
    public Task One_that_is_loaded_anew_while_its_question_is_open_stays() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/a")!;
        Load(tab).Unsaved = new();

        var (closing, leaving) = (tabs.CloseAsync(tab), tabs.MayLeaveAsync());
        tab.StartsAnew();

        Assert.Equal((false, false), (await closing, await leaving));
        Assert.Contains(tab, tabs.All);
        // The new page is asked itself.
        Load(tab);
        Assert.True(await tabs.CloseAsync(tab));
    });

    /// <summary>The cross is pressed again while a later tab asks: the one that has answered is not asked a second time.</summary>
    [Fact]
    public Task Wanted_twice_all_tabs_are_asked_in_one_round() => ui.RunAsync(async () =>
    {
        var (first, second) = (Load(tabs.OpenNew("/a")!), Load(tabs.OpenNew("/b")!));
        (first.Unsaved, second.Unsaved) = (new(), new());
        var leaving = tabs.MayLeaveAsync();
        first.Unsaved.SetResult(true);
        await ui.IdleAsync();
        tabs.Activate(tabs.Home);

        var again = tabs.MayLeaveAsync();

        Assert.Equal("/b", tabs.Active.Address);
        second.Unsaved.SetResult(true);
        Assert.Equal((true, true), (await leaving, await again));
        Assert.Equal((1, 1), (first.Questions, second.Questions));
    });

    /// <summary>Without a pause after the lock: the round before it has not heard of it yet, and its "stay" is no answer to who asks now.</summary>
    [Fact]
    public Task Wanted_again_after_a_lock_it_is_another_round_at_once() => ui.RunAsync(async () =>
    {
        tabs.Show(true);
        var page = Load(tabs.OpenNew("/a")!);
        page.Unsaved = new();
        var before = tabs.MayLeaveAsync();
        tabs.Show(false);
        tabs.Show(true);

        var after = tabs.MayLeaveAsync();
        Assert.False(await before);
        tabs.Activate(tabs.Home);
        _ = tabs.MayLeaveAsync();

        Assert.Equal("/a", tabs.Active.Address);
        page.Unsaved.SetResult(true);
        Assert.True(await after);
        Assert.Equal(1, page.Questions);
    });

    [Fact]
    public Task A_page_that_fails_to_ask_does_not_keep_its_tab_open_for_ever() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/a")!;
        var page = Load(tab);
        page.Unsaved = new();

        var closing = tabs.CloseAsync(tab);
        page.Unsaved.SetException(new InvalidOperationException("soru açılamadı"));

        Assert.True(await closing);
        Assert.Contains("soru açılamadı", Assert.Single(logs.Lines), StringComparison.Ordinal);
    });

    [Fact]
    public Task A_page_that_is_loaded_anew_takes_the_place_of_the_old_one() => ui.RunAsync(async () =>
    {
        tabs.Show(true);
        await live.StartAsync();
        var tab = tabs.OpenNew("/a")!;
        var old = Load(tab);
        old.Unsaved = new();
        old.Move("/siparisler/0193a5d2");
        tab.Titled("Sipariş S-27-00012");
        tab.Broke();

        var page = Load(tab);
        line.Send(new LiveSignal(LiveTopic.Stock, [Guid.NewGuid()], [], []));
        await ui.IdleAsync();

        Assert.Equal(("/siparisler/0193a5d2", "Sipariş S-27-00012", false), (tab.Address, tab.Title, tab.IsBroken));
        Assert.Equal("/siparisler/0193a5d2", page.Address);
        Assert.Equal((0, 1), (old.Signals, page.Signals));
        Assert.True(await tabs.CloseAsync(tab));
        Assert.Equal((0, 1), (old.Questions, page.Questions));
    });

    /// <summary>A link the router does not know loads the page anew, and so may the person: nothing is broken then, and the old page is gone all the same.</summary>
    [Fact]
    public Task While_its_page_is_loaded_anew_a_tab_keeps_its_title_and_asks_nobody() => ui.RunAsync(async () =>
    {
        var tab = tabs.OpenNew("/siparisler/0193a5d2")!;
        var old = Load(tab);
        old.Unsaved = new();
        tab.Titled("Sipariş S-27-00012");

        tab.StartsAnew();
        tab.Titled("0.0.0.1/siparisler/0193a5d2");
        tab.Titled("Otomasyon");

        Assert.Equal(("Sipariş S-27-00012", false), (tab.Title, tab.IsBroken));
        Assert.True(await tabs.CloseAsync(tab));
        Assert.Equal(0, old.Questions);
    });

    [Fact]
    public Task A_broken_tab_is_that_until_its_new_page_is_there() => ui.RunAsync(() =>
    {
        var tab = tabs.OpenNew("/a")!;
        Load(tab);
        tab.Broke();

        tab.StartsAnew();
        Assert.True(tab.IsBroken);
        Load(tab);
        Assert.False(tab.IsBroken);
        return Task.CompletedTask;
    });

    [Fact]
    public Task A_page_that_starts_after_its_tab_was_closed_is_nobodys() => ui.RunAsync(async () =>
    {
        tabs.Show(true);
        var tab = tabs.OpenNew("/a")!;
        await tabs.CloseAsync(tab);

        var page = Load(tab);

        Assert.False(page.Move("/b"));
        Assert.Equal((false, "/a"), (tab.IsShown, tab.Address));
    });

    [Fact]
    public Task A_title_counts_from_the_moment_the_page_is_there() => ui.RunAsync(() =>
    {
        var tab = tabs.OpenNew("/siparisler")!;
        List<string?> changed = [];
        tab.PropertyChanged += (_, change) => changed.Add(change.PropertyName);
        tab.Titled("0.0.0.1/index.html");
        tab.Titled("Yükleniyor");
        Assert.Equal(Screen("/siparisler").Title, tab.Title);
        Assert.Empty(changed);

        var page = Load(tab);
        tab.Titled("Sipariş S-27-00012");
        Assert.Equal("Sipariş S-27-00012", tab.Title);
        Assert.Equal([nameof(tab.Title)], changed);

        changed.Clear();
        page.Move("/stok-durumu");
        Assert.Equal([nameof(tab.Address), nameof(tab.Title), nameof(tab.Icon)], changed);
        tab.Titled("Otomasyon");
        Assert.Equal("Stok Durumu", tab.Title);
        Assert.Equal(DesktopIcons.For(Screen("/stok-durumu")), tab.Icon);
        return Task.CompletedTask;
    });

    [Fact]
    public Task One_tab_at_most_is_shown_and_none_while_the_workspace_is_not() => ui.RunAsync(async () =>
    {
        List<WorkspaceTab> seen = [tabs.Home];
        var most = 0;
        tabs.Home.PropertyChanged += Count;
        tabs.All.CollectionChangedOn(change =>
        {
            foreach (WorkspaceTab tab in change.NewItems ?? Array.Empty<WorkspaceTab>())
            {
                seen.Add(tab);
                tab.PropertyChanged += Count;
            }
        });

        var first = tabs.OpenNew("/a")!;
        Assert.DoesNotContain(seen, tab => tab.IsShown);

        tabs.Show(true);
        Assert.Equal([first], seen.Where(tab => tab.IsShown));
        var second = tabs.OpenNew("/b")!;
        tabs.OpenNew("/c", behind: true);
        Assert.Equal([second], seen.Where(tab => tab.IsShown));
        tabs.Activate(tabs.Home);
        Assert.Equal([tabs.Home], seen.Where(tab => tab.IsShown));
        tabs.Activate(second);
        await tabs.CloseAsync(second);
        Assert.Equal(["/c"], seen.Where(tab => tab.IsShown).Select(tab => tab.Address));

        tabs.Show(false);
        Assert.DoesNotContain(seen, tab => tab.IsShown);
        Assert.Equal(1, most);

        void Count(object? sender, System.ComponentModel.PropertyChangedEventArgs change) => most = Math.Max(most, seen.Count(tab => tab.IsShown));
    });

    [Fact]
    public Task All_are_closed_one_by_one_and_without_a_question() => ui.RunAsync(() =>
    {
        tabs.Show(true);
        var page = Load(tabs.OpenNew("/a")!);
        page.Unsaved = new();
        var last = tabs.OpenNew("/b")!;
        List<(NotifyCollectionChangedAction, string?)> changes = [];
        tabs.All.CollectionChangedOn(change => changes.Add((change.Action, (change.OldItems?[0] as WorkspaceTab)?.Address)));

        tabs.CloseAll();

        Assert.Equal([(NotifyCollectionChangedAction.Remove, "/b"), (NotifyCollectionChangedAction.Remove, "/a"), (NotifyCollectionChangedAction.Remove, "/")], changes);
        Assert.Equal((0, false), (page.Questions, last.IsShown));
        return Task.CompletedTask;
    });

    [Fact]
    public async Task Another_thread_is_refused()
    {
        Assert.Throws<InvalidOperationException>(() => tabs.OpenNew("/a"));
        Assert.Throws<InvalidOperationException>(() => tabs.Activate(tabs.Home));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.CloseAsync(tabs.Home));
        await Assert.ThrowsAsync<InvalidOperationException>(() => tabs.CloseOthersAsync(tabs.Home));
    }

    private static ScreenEntry Screen(string route) => ScreenCatalog.All.Single(screen => screen.Route == route);

    private FakePage Load(WorkspaceTab tab) => FakePage.Load(tab, services);

    private IEnumerable<string> Addresses() => tabs.All.Select(tab => tab.Address);
}

internal static class CollectionExtensions
{
    /// <summary>The event of a read-only collection is there for bindings and hidden from everybody else.</summary>
    public static void CollectionChangedOn(this INotifyCollectionChanged collection, Action<NotifyCollectionChangedEventArgs> heard) =>
        collection.CollectionChanged += (_, change) => heard(change);
}
