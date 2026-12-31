using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Pages;
using Otomasyon.Web.Ui.Pending;
using static Otomasyon.IntegrationTests.NotificationDesk;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The bell and Bildirimler (T2-13, R9, R12, R16): the bell's number stays the waiting work and unread notifications add a dot;
/// looking marks nothing, opening one marks it on the way to its document; a failure is said where it was asked for and is never a zero.
/// </summary>
public sealed partial class NotificationScreenTests
{
    private static string Order(long id) => $"/siparisler/{Document(id)}";

    [Fact]
    public async Task The_badge_is_the_pending_total_and_unread_only_adds_a_dot()
    {
        await using var place = new Place(Item(3), Item(2), Item(1, done: "Tamamlandı"));
        var root = await place.OpenBellAsync(open: false);

        Assert.Equal(4, place.Badge);
        var html = await place.HtmlAsync(root);
        Assert.Contains("bell-dot", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Bekleyen İşler: 4; okunmamış bildirim: 2\"", html, StringComparison.Ordinal);

        place.Desk.Items = [Item(3, read: true), Item(1, done: "Tamamlandı")];
        await place.Feed.RefreshAsync();
        html = await place.HtmlAsync(root);

        Assert.Equal(4, place.Badge);
        Assert.DoesNotContain("bell-dot", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Bekleyen İşler: 4\"", html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Opening_the_panel_marks_nothing_and_shows_the_latest_five()
    {
        await using var place = new Place([.. Enumerable.Range(1, 6).Reverse().Select(id => Item(id, done: id == 5 ? "İptal edildi" : null, read: id == 4))]);
        var html = await place.HtmlAsync(await place.OpenBellAsync());

        Assert.DoesNotContain(place.Desk.Calls, c => c.StartsWith("read", StringComparison.Ordinal));
        Assert.All(Enumerable.Range(2, 5), id => Assert.Contains($"href=\"{Order(id)}\"", html, StringComparison.Ordinal));
        Assert.DoesNotContain(Order(1), html, StringComparison.Ordinal);
        Assert.Contains("href=\"/bildirimler\"", html, StringComparison.Ordinal);
        Assert.Contains("İptal edildi", html, StringComparison.Ordinal);

        // Bold for the eye, a word for the screen reader: 6, 3 and 2, not the finished 5 nor the read 4.
        Assert.Equal(3, UnreadLines().Count(html));
        Assert.Equal(3, Regex.Count(html, NotificationTexts.UnreadMark));

        // The work is below them, as before.
        Assert.True(html.IndexOf(NotificationTexts.Title, StringComparison.Ordinal) < html.LastIndexOf(PendingTexts.Title, StringComparison.Ordinal));
        Assert.Contains("Onay bekleyen sayım", html, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Opening_a_notification_marks_it_and_goes_to_the_document_even_when_it_cannot_be_marked(bool fails)
    {
        await using var place = new Place(Item(2), Item(1));
        var gate = place.Desk.Gates["read"] = new TaskCompletionSource();
        if (fails)
        {
            place.Desk.Fails.Add("read");
        }

        var root = await place.OpenBellAsync();
        await place.Screen.FollowAsync(Order(2));

        // The link is the browser's own, so nothing holds it, and the panel is gone before the answer is there.
        Assert.Equal(1, place.Desk.Asked("read 2"));
        Assert.False(place.MenuOpen);
        gate.SetResult();
        await place.Feed.Idle();
        await place.Screen.RunAsync(() => place.Menu.OpenMenuAsync(new MouseEventArgs()));

        Assert.Equal(fails ? 2 : 1, UnreadLines().Count(await place.HtmlAsync(root)));
    }

    [Fact]
    public async Task A_failed_read_shows_okunamadi_and_no_zero()
    {
        await using var place = new Place(Item(1));
        place.Desk.Fails.Add("summary");
        var root = await place.OpenBellAsync();
        var html = await place.HtmlAsync(root);

        Assert.Contains(NotificationTexts.Unreadable, html, StringComparison.Ordinal);
        Assert.DoesNotContain(NotificationTexts.Nothing, html, StringComparison.Ordinal);
        Assert.DoesNotContain("bell-dot", html, StringComparison.Ordinal);
        Assert.Contains("aria-label=\"Bekleyen İşler: 4; bildirimler okunamadı\"", html, StringComparison.Ordinal);

        place.Desk.Fails.Clear();
        await place.PressAsync("Yeniden dene");
        html = await place.HtmlAsync(root);
        Assert.DoesNotContain(NotificationTexts.Unreadable, html, StringComparison.Ordinal);
        Assert.Contains(Order(1), html, StringComparison.Ordinal);
        Assert.True(place.MenuOpen);
    }

    [Fact]
    public async Task Before_the_first_answer_the_panel_says_that_it_reads_and_not_that_there_is_nothing()
    {
        await using var place = new Place(Item(1));
        var root = await place.OpenBellAsync(start: false);

        var html = await place.HtmlAsync(root);

        Assert.Equal(2, Regex.Count(html, NotificationTexts.Loading));
        Assert.DoesNotContain(NotificationTexts.Nothing, html, StringComparison.Ordinal);
        Assert.DoesNotContain(PendingTexts.Nothing, html, StringComparison.Ordinal);
    }

    /// <summary>The chosen location refuses the work, or it cannot be read: that is not "nothing waits". Only an answer without any says that.</summary>
    [Theory]
    [InlineData("refused", PendingTexts.Refused)]
    [InlineData("failed", PendingTexts.Unreadable)]
    [InlineData("none", PendingTexts.Nothing)]
    public async Task The_panel_says_that_nothing_waits_only_when_it_knows(string answer, string said)
    {
        await using var place = new Place(Item(1));
        place.Counts = answer switch
        {
            "refused" => new ApiResult<CountSummary> { Errors = ["Yetkiniz yok."], Forbidden = true },
            "failed" => ApiResult<CountSummary>.Failed([Lost]),
            _ => ApiResult<CountSummary>.Success(new(0, 0, 0)),
        };

        var html = await place.HtmlAsync(await place.OpenBellAsync());

        Assert.Contains(said, html, StringComparison.Ordinal);
        Assert.Equal(answer == "none", html.Contains(PendingTexts.Nothing, StringComparison.Ordinal));
    }

    /// <summary>"Onay bekleyen sayım" and "rafı kilitli tutar" are two lines, not one word.</summary>
    [Fact]
    public async Task The_note_of_a_row_of_work_stands_on_a_line_of_its_own()
    {
        await using var place = new Place { Counts = ApiResult<CountSummary>.Success(new(4, 4, 0, LocksEntry: true)) };

        var html = await place.HtmlAsync(await place.OpenBellAsync());

        Assert.Matches($"<[a-z]+ class=\"[^\"]*d-block[^\"]*\"[^>]*>{PendingTexts.LocksShelves}<", html);
    }

    /// <summary>The arrow keys go through the panel from top to bottom, also after a reading that brought a notification and took others away.</summary>
    [Fact]
    public async Task The_arrow_keys_go_through_the_panel_as_it_is_shown()
    {
        await using var place = new Place(Item(3), Item(2), Item(1));
        var root = await place.OpenBellAsync();
        string[] below = [NotificationTexts.ReadAll, NotificationTexts.Path, PendingRoutes.CountApproval, "Yenile", PendingRoutes.Tasks];
        await WalksAsync(Order(3), Order(2), Order(1));

        place.Desk.Items = [Item(4), .. place.Desk.Items];
        await place.Feed.RefreshAsync();
        await WalksAsync(Order(4), Order(3), Order(2), Order(1));

        place.Desk.Items = [Item(5), Item(3)];
        await place.Feed.RefreshAsync();
        await WalksAsync(Order(5), Order(3));

        async Task WalksAsync(params string[] notifications)
        {
            string[] shown = [.. notifications, .. below];
            var html = await place.HtmlAsync(root);
            var places = shown.Select(name => html.IndexOf(name.StartsWith('/') ? $"href=\"{name}\"" : $">{name}<", StringComparison.Ordinal)).ToList();
            Assert.DoesNotContain(-1, places);
            Assert.Equal(places.Order(), places);

            await place.FocusAsync(shown[^1]);
            var walked = new List<string?>();
            for (var i = 0; i < shown.Length; i++)
            {
                await place.KeyAsync("ArrowDown");
                walked.Add(place.Focused);
            }

            Assert.Equal(shown, walked);
            await place.KeyAsync("ArrowUp");
            Assert.Equal(shown[^2], place.Focused);
        }
    }

    /// <summary>Opened before the first answer, the panel is walked as it stands once the answer is there.</summary>
    [Fact]
    public async Task What_comes_into_an_open_panel_is_walked_where_it_is_shown()
    {
        await using var place = new Place(Item(2), Item(1));
        await place.OpenBellAsync(start: false);
        await place.KeyAsync("ArrowDown");
        Assert.Equal(NotificationTexts.Path, place.Focused);

        await place.StartAsync();
        Assert.Equal(NotificationTexts.Path, place.Focused);
        await place.KeyAsync("ArrowUp");
        Assert.Equal(NotificationTexts.ReadAll, place.Focused);
        await place.KeyAsync("ArrowUp");
        Assert.Equal(Order(1), place.Focused);
        await place.KeyAsync("ArrowUp");
        await place.KeyAsync("ArrowUp");
        Assert.Equal(PendingRoutes.Tasks, place.Focused);
    }

    /// <summary>The focus stays with its notification while others come, and goes to what takes its place when it is gone, so the keys go on.</summary>
    [Fact]
    public async Task The_focus_stays_with_its_row_and_moves_on_when_the_row_is_gone()
    {
        await using var place = new Place(Item(3), Item(2), Item(1));
        await place.OpenBellAsync();
        await place.KeyAsync("ArrowDown");
        await place.KeyAsync("ArrowDown");
        Assert.Equal(Order(2), place.Focused);

        place.Desk.Items = [Item(4), .. place.Desk.Items];
        await place.Feed.RefreshAsync();
        await place.KeyAsync("ArrowDown");
        Assert.Equal(Order(1), place.Focused);

        place.Desk.Items = [Item(4)];
        await place.Feed.RefreshAsync();
        Assert.NotNull(place.Focused);
        await place.KeyAsync("Enter");
        Assert.DoesNotContain(place.Desk.Calls, c => c.StartsWith("read ", StringComparison.Ordinal));
        Assert.NotEqual(Order(1), place.Focused);
    }

    /// <summary>"Yeniden dene" goes when it worked; whoever pressed it goes on with the keys from its place.</summary>
    [Fact]
    public async Task After_trying_again_by_key_the_focus_is_on_the_first_notification()
    {
        await using var place = new Place(Item(2), Item(1));
        place.Desk.Fails.Add("list");
        await place.OpenBellAsync();
        await place.KeyAsync("ArrowDown");
        Assert.Equal("Yeniden dene", place.Focused);

        place.Desk.Fails.Clear();
        await place.KeyAsync("Enter");
        Assert.Equal(Order(2), place.Focused);
        await place.KeyAsync("ArrowDown");
        Assert.Equal(Order(1), place.Focused);
    }

    /// <summary>
    /// The library runs an item's click on the right arrow and on the space bar as well, and goes nowhere. Enter follows the link as a
    /// click does: the browser clicks a link on Enter by itself.
    /// </summary>
    [Fact]
    public async Task Only_opening_a_notification_marks_it_read()
    {
        await using var place = new Place(Item(2), Item(1));
        await place.OpenBellAsync();
        await place.KeyAsync("ArrowDown");
        foreach (var key in new[] { "ArrowRight", "ArrowDown", "ArrowUp" })
        {
            await place.KeyAsync(key);
        }

        await place.FocusAsync(NotificationTexts.ReadAll);
        await place.KeyAsync("ArrowRight");
        await place.FocusAsync(Order(2));
        await place.KeyAsync(" ");
        Assert.DoesNotContain(place.Desk.Calls, c => c.StartsWith("read", StringComparison.Ordinal));

        await place.Screen.RunAsync(() => place.Menu.OpenMenuAsync(new MouseEventArgs()));
        await place.FocusAsync(Order(2));
        await place.Screen.RunAsync(async () =>
        {
            var followed = place.Screen.FollowAsync(Order(2));
            await place.KeyAsync("Enter");
            await followed;
        });
        Assert.Equal(["read 2"], place.Desk.Calls.Where(c => c.StartsWith("read", StringComparison.Ordinal)));
        Assert.False(place.MenuOpen);
    }

    [Fact]
    public async Task Escape_closes_the_panel_and_marks_nothing()
    {
        await using var place = new Place(Item(1));
        await place.OpenBellAsync();
        await place.KeyAsync("ArrowDown");

        await place.KeyAsync("Escape");

        Assert.False(place.MenuOpen);
        Assert.DoesNotContain(place.Desk.Calls, c => c.StartsWith("read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Without_notifications_the_panel_says_so()
    {
        await using var place = new Place();
        Assert.Contains(NotificationTexts.Nothing, await place.HtmlAsync(await place.OpenBellAsync()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_failed_mark_all_says_so_where_it_was_pressed()
    {
        await using var place = new Place(Item(2), Item(1));
        place.Desk.Fails.Add("read-all");
        var root = await place.OpenBellAsync();

        await place.PressAsync(NotificationTexts.ReadAll);
        var html = await place.HtmlAsync(root);

        Assert.True(place.MenuOpen);
        var said = html.IndexOf(NotificationTexts.ReadAllFailed, StringComparison.Ordinal);
        Assert.InRange(said, html.IndexOf(NotificationTexts.ReadAll, StringComparison.Ordinal), html.LastIndexOf(PendingTexts.Title, StringComparison.Ordinal));
        Assert.Contains("role=\"alert\"", html, StringComparison.Ordinal);
        Assert.Contains(Lost, html, StringComparison.Ordinal);
        Assert.Equal(2, UnreadLines().Count(html));

        place.Desk.Fails.Clear();
        await place.PressAsync(NotificationTexts.ReadAll);
        html = await place.HtmlAsync(root);
        Assert.Equal(2, place.Desk.Asked("read-all 2"));
        Assert.DoesNotContain(NotificationTexts.ReadAllFailed, html, StringComparison.Ordinal);
        Assert.Equal(0, UnreadLines().Count(html));
        Assert.True(place.Item(NotificationTexts.ReadAll).Disabled);
    }

    [Fact]
    public async Task Yenile_reads_the_work_and_the_notifications()
    {
        await using var place = new Place(Item(1));
        var root = await place.OpenBellAsync();
        place.Desk.Items = [Item(2), Item(1)];

        await place.PressAsync("Yenile");

        Assert.Contains(Order(2), await place.HtmlAsync(root), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_page_shows_all_page_by_page_and_marks_nothing()
    {
        await using var place = new Place(Many(45));
        var root = await place.ShowPageAsync();
        Assert.Equal(20, Lines(await place.HtmlAsync(root)));

        await place.Screen.ClickAsync("Daha fazla göster");
        await place.Screen.ClickAsync("Daha fazla göster");
        var html = await place.HtmlAsync(root);

        Assert.Equal(["list before 26", "list before 6"], place.Desk.Calls.Where(c => c.StartsWith("list before", StringComparison.Ordinal)));
        Assert.Equal(45, Lines(html));
        Assert.Contains(Order(1), html, StringComparison.Ordinal);
        Assert.Empty(place.Screen.Buttons("Daha fazla göster"));
        Assert.DoesNotContain(place.Desk.Calls, c => c.StartsWith("read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_failed_second_page_is_said_beside_its_button_and_the_list_stays()
    {
        await using var place = new Place(Many(25));
        var root = await place.ShowPageAsync();
        place.Desk.Fails.Add("list");

        await place.Screen.ClickAsync("Daha fazla göster");
        var html = await place.HtmlAsync(root);

        Assert.Equal(20, Lines(html));
        Assert.True(html.IndexOf(Lost, StringComparison.Ordinal) > html.IndexOf(Order(6), StringComparison.Ordinal));

        place.Desk.Fails.Clear();
        await place.Screen.ClickAsync("Daha fazla göster");
        html = await place.HtmlAsync(root);
        Assert.Equal(25, Lines(html));
        Assert.DoesNotContain(Lost, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_that_could_not_be_read_says_so_and_can_be_asked_again()
    {
        await using var place = new Place(Item(1));
        place.Desk.Fails.Add("list");
        var root = await place.ShowPageAsync();
        var html = await place.HtmlAsync(root);

        Assert.Contains(NotificationTexts.Unreadable, html, StringComparison.Ordinal);
        Assert.Contains(Lost, html, StringComparison.Ordinal);
        Assert.DoesNotContain(NotificationTexts.Nothing, html, StringComparison.Ordinal);

        place.Desk.Fails.Clear();
        await place.Screen.ClickAsync("Yeniden dene");
        html = await place.HtmlAsync(root);
        Assert.Equal(1, Lines(html));
        Assert.DoesNotContain(NotificationTexts.Unreadable, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_page_says_that_there_is_nothing()
    {
        await using var place = new Place();
        Assert.Contains(NotificationTexts.Nothing, await place.HtmlAsync(await place.ShowPageAsync()), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task On_the_page_a_link_marks_too(bool fails)
    {
        await using var place = new Place(Item(2), Item(1));
        if (fails)
        {
            place.Desk.Fails.Add("read");
        }

        var root = await place.ShowPageAsync();
        await place.Screen.FollowAsync(Order(2));
        await place.Feed.Idle();

        Assert.Equal(1, place.Desk.Asked("read 2"));
        Assert.Equal(fails ? 2 : 1, UnreadLines().Count(await place.HtmlAsync(root)));
    }

    [Fact]
    public async Task Mark_all_on_the_page_reads_what_is_shown_and_keeps_the_place_in_the_list()
    {
        await using var place = new Place(Many(25));
        var root = await place.ShowPageAsync();
        await place.Screen.ClickAsync("Daha fazla göster");
        place.Desk.Items = [Item(26), .. place.Desk.Items];

        place.Desk.Fails.Add("read-all");
        await place.Screen.ClickAsync(NotificationTexts.ReadAll);
        Assert.Contains(NotificationTexts.ReadAllFailed, await place.HtmlAsync(root), StringComparison.Ordinal);

        place.Desk.Fails.Clear();
        await place.Screen.ClickAsync(NotificationTexts.ReadAll);
        var html = await place.HtmlAsync(root);

        Assert.DoesNotContain(NotificationTexts.ReadAllFailed, html, StringComparison.Ordinal);
        Assert.Equal(2, place.Desk.Asked("read-all 25"));
        Assert.Equal((25, 0), (Lines(html), UnreadLines().Count(html)));
        Assert.Equal(1, place.Feed.Unread);
    }

    [Fact]
    public async Task A_signal_reads_the_first_page_again_in_place()
    {
        await using var place = new Place(Item(1));
        var root = await place.ShowPageAsync();
        place.Desk.Items = [Item(2), Item(1, done: "Tamamlandı")];

        await place.SignalAsync(LiveTopic.Notifications);
        var html = await place.HtmlAsync(root);

        Assert.Equal((2, 1), (Lines(html), UnreadLines().Count(html)));
        Assert.DoesNotContain(LiveTexts.ListChanged, html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Past_the_first_page_the_bar_shows_only_when_the_list_did_change()
    {
        await using var place = new Place(Many(45));
        var root = await place.ShowPageAsync();
        await place.Screen.ClickAsync("Daha fazla göster");

        await place.SignalAsync(LiveTopic.Stock);
        Assert.DoesNotContain(LiveTexts.ListChanged, await place.HtmlAsync(root), StringComparison.Ordinal);

        place.Desk.Items = [Item(46), .. place.Desk.Items];
        await place.SignalAsync(LiveTopic.Notifications);
        var html = await place.HtmlAsync(root);
        Assert.Contains(LiveTexts.ListChanged, html, StringComparison.Ordinal);
        Assert.Equal(40, Lines(html));

        await place.Screen.ClickAsync(LiveTexts.Refresh);
        html = await place.HtmlAsync(root);
        Assert.DoesNotContain(LiveTexts.ListChanged, html, StringComparison.Ordinal);
        Assert.Contains(Order(46), html, StringComparison.Ordinal);
    }

    /// <summary>Two quiet readings on their way: the one asked for last is what stays, whichever is answered last.</summary>
    [Fact]
    public async Task An_older_quiet_reading_does_not_replace_a_newer_one()
    {
        await using var place = new Place(Item(1));
        await place.StartAsync();
        var load = place.Desk.Gates["list"] = new TaskCompletionSource();
        var root = await place.Screen.BeginAsync<NotificationsPage>();
        await place.SignalAsync(LiveTopic.Notifications);
        var quiet = new TaskCompletionSource();
        place.Desk.Gates["list"] = quiet;
        load.SetResult();
        await root.QuiescenceTask;
        await place.Screen.RunAsync(() => Task.CompletedTask);
        Assert.DoesNotContain("list", place.Desk.Gates.Keys);

        place.Desk.Items = [Item(1, done: "Tamamlandı")];
        await place.SignalAsync(LiveTopic.Notifications);
        Assert.Contains("Tamamlandı", await place.HtmlAsync(root), StringComparison.Ordinal);
        quiet.SetResult();
        await Task.Delay(50, TestContext.Current.CancellationToken);

        Assert.Contains("Tamamlandı", await place.HtmlAsync(root), StringComparison.Ordinal);
    }

    /// <summary>A list asked for before "Tümünü okundu say" and answered after it still calls them unread: here they stay read.</summary>
    [Fact]
    public async Task A_reading_from_before_the_marking_does_not_make_the_rows_unread_again()
    {
        await using var place = new Place(Item(2), Item(1));
        var root = await place.ShowPageAsync();
        var quiet = place.Desk.Gates["list"] = new TaskCompletionSource();
        await place.SignalAsync(LiveTopic.Reservations);
        Assert.Empty(place.Desk.Gates);

        await place.Feed.MarkAllAsync(2);
        quiet.SetResult();
        await Task.Delay(50, TestContext.Current.CancellationToken);

        Assert.Equal((2, 0), (Lines(await place.HtmlAsync(root)), UnreadLines().Count(await place.HtmlAsync(root))));
    }

    /// <summary>Once left, the page neither reads on signals nor draws.</summary>
    [Fact]
    public async Task A_page_that_was_left_reads_nothing_more()
    {
        await using var place = new Place(Item(1));
        await place.ShowPageAsync();
        var page = place.Screen.Root<NotificationsPage>();
        Assert.True(place.Listens(page));
        await place.Screen.LeaveAsync<NotificationsPage>();
        var asked = place.Desk.Calls.Count;

        await place.SignalAsync(LiveTopic.Notifications);

        Assert.Equal(asked, place.Desk.Calls.Count);
        Assert.False(place.Listens(page));
    }

    /// <summary>What one signal costs with the bell and the page both there: the number once, the panel's rows and the page's, and the work once or not at all.</summary>
    [Theory]
    [InlineData(LiveTopic.Notifications, 0)]
    [InlineData(LiveTopic.Stock, 1)]
    public async Task One_signal_asks_each_thing_once(LiveTopic topic, int work)
    {
        await using var place = new Place(Item(1));
        await place.ShowPageAsync();
        place.Screen.Service<PendingLive>().Attach();
        var asked = place.CountsAsked;
        place.Desk.Calls.Clear();

        await place.SignalAsync(topic);
        await place.Feed.Idle();

        Assert.Equal(["list", "list", "summary"], place.Desk.Calls.Order());
        Assert.Equal(work, place.CountsAsked - asked);
    }

    [Fact]
    public async Task A_signal_during_daha_fazla_waits_for_it()
    {
        await using var place = new Place(Many(25));
        var root = await place.ShowPageAsync();
        var gate = place.Desk.Gates["list"] = new TaskCompletionSource();
        var more = place.Screen.ClickAsync("Daha fazla göster");
        place.Desk.Items = [Item(26), .. place.Desk.Items];

        await place.SignalAsync(LiveTopic.Notifications);
        gate.SetResult();
        await more;
        await place.Screen.RunAsync(() => Task.CompletedTask);

        var html = await place.HtmlAsync(root);
        Assert.Equal(25, Lines(html));
        Assert.Contains(LiveTexts.ListChanged, html, StringComparison.Ordinal);
    }

    private static NotificationItem[] Many(int count) => [.. Enumerable.Range(1, count).Reverse().Select(id => Item(id))];

    private static int Lines(string html) => Regex.Count(html, "class=\"notification-line[ \"]");

    [GeneratedRegex("class=\"notification-line notification-unread\"")]
    private static partial Regex UnreadLines();

    /// <summary>The bell beside the place its panel is drawn in, as the layout has them.</summary>
    private sealed class BellHost : ComponentBase
    {
        protected override void BuildRenderTree(RenderTreeBuilder builder)
        {
            builder.OpenComponent<MudPopoverProvider>(0);
            builder.CloseComponent();
            builder.OpenComponent<NotificationBell>(1);
            builder.CloseComponent();
        }
    }

    /// <summary>A signed-in person with four counts to approve and these notifications.</summary>
    private sealed class Place : IAsyncDisposable
    {
        private readonly FakeLiveTransport transport = new();
        private readonly ManualTimeProvider clock = new();
        private readonly FocusScript focus = new();

        public Place(params NotificationItem[] items)
        {
            Desk.Items = [.. items];
            Screen = ComponentRenderer.CreateFor([], services =>
            {
                services.AddSingleton<INotificationsClient>(Desk);
                services.AddSingleton<ILiveTransport>(transport);
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IJSRuntime>(focus);
                services.AddSingleton(Fake.Of<ICountsClient>((_, _) =>
                {
                    CountsAsked++;
                    return Task.FromResult<object>(Counts);
                }));
                services.AddSingleton(NotAsked<IOrdersClient>());
                services.AddSingleton(NotAsked<IIdentityAdminClient>());
                services.AddSingleton(NotAsked<IEquivalenceClient>());
                services.AddSingleton(NotAsked<IReceiptsClient>());
                services.AddSingleton(NotAsked<IPutawayClient>());
                services.AddSingleton(NotAsked<ITransfersClient>());
                services.AddSingleton(NotAsked<IPutBackClient>());
                services.AddSingleton(NotAsked<IJobsClient>());
            });
        }

        public NotificationDesk Desk { get; } = new();

        public ApiResult<CountSummary> Counts { get; set; } = ApiResult<CountSummary>.Success(new(4, 4, 0));

        public int CountsAsked { get; private set; }

        /// <summary>The item of the panel that has the focus, by its address or its words; null when it is not drawn any more.</summary>
        public string? Focused => Screen.Parts<MudMenuItem>().SingleOrDefault(i => i.ElementReference.Id == focus.On) is { } item ? NameOf(item) : null;

        public ComponentRenderer Screen { get; }

        public NotificationFeed Feed => Screen.Service<NotificationFeed>();

        public MudMenu Menu => Screen.Parts<MudMenu>().Single();

        public bool MenuOpen => Menu.GetState(x => x.Open);

        public object? Badge => Screen.Parts<MudBadge>().Single() is { Visible: true } badge ? badge.Content : null;

        public Task<string> HtmlAsync(HtmlRootComponent root) => Screen.HtmlAsync(root);

        public async Task<HtmlRootComponent> OpenBellAsync(bool open = true, bool start = true)
        {
            if (start)
            {
                await StartAsync();
            }

            var root = await Screen.ShowAsync<BellHost>([]);
            if (open)
            {
                await Screen.RunAsync(() => Menu.OpenMenuAsync(new MouseEventArgs()));
            }

            return root;
        }

        public async Task<HtmlRootComponent> ShowPageAsync()
        {
            await StartAsync();
            return await Screen.ShowAsync<NotificationsPage>([]);
        }

        public MudMenuItem Item(string text) => Screen.Parts<MudMenuItem>().Single(i => i.Label == text);

        public Task PressAsync(string text) => Item(text) is { Disabled: false } item
            ? Screen.RunAsync(() => item.OnClick.InvokeAsync(new MouseEventArgs()))
            : throw new InvalidOperationException($"\"{text}\" is disabled.");

        public async Task SignalAsync(LiveTopic topic)
        {
            transport.Send(LiveSignal.Everything(topic));
            clock.Advance(TimeSpan.FromSeconds(1));
            await Screen.RunAsync(() => Task.CompletedTask);
        }

        /// <summary>A key in the open panel, as the library hears it.</summary>
        public Task KeyAsync(string key) => Screen.RunAsync(() =>
            (Task)typeof(MudMenu).GetMethod("HandleKeyDownAsync", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(Menu, [new KeyboardEventArgs { Key = key, Type = "keydown" }])!);

        /// <summary>Goes down to an item of the panel.</summary>
        public async Task FocusAsync(string name)
        {
            for (var i = 0; i < 20; i++)
            {
                await KeyAsync("ArrowDown");
                if (Focused == name)
                {
                    return;
                }
            }

            throw new InvalidOperationException($"The keys do not reach \"{name}\".");
        }

        /// <summary>Whether a component still hears of the notifications.</summary>
        public bool Listens(object component) =>
            ((Delegate?)typeof(NotificationFeed).GetField(nameof(NotificationFeed.Changed), BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Feed))
                ?.GetInvocationList().Any(d => ReferenceEquals(d.Target, component)) == true;

        private static string? NameOf(MudMenuItem item) => item.Href ?? item.Label;

        public async Task StartAsync()
        {
            await Screen.Service<PendingWork>().UseAsync(
                k => k is InventoryPermissions.CountsView or InventoryPermissions.BinsView or InventoryPermissions.StockView or InventoryPermissions.CountsApprove, null);
            await Feed.UseAsync();
        }

        private static T NotAsked<T>() where T : class => Fake.Of<T>((name, _) => throw new NotSupportedException(name));

        public ValueTask DisposeAsync() => Screen.DisposeAsync();

        /// <summary>Keeps which element was given the focus last; every other script answers nothing.</summary>
        private sealed class FocusScript : IJSRuntime
        {
            public string? On { get; private set; }

            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args)
            {
                if (identifier.EndsWith(".focus", StringComparison.Ordinal) && args is [ElementReference element, ..])
                {
                    On = element.Id;
                }

                return ValueTask.FromResult<TValue>(default!);
            }

            public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => InvokeAsync<TValue>(identifier, args);
        }
    }
}
