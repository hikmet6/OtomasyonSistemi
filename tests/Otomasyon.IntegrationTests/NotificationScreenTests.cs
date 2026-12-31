using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Rendering;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Components.Web.HtmlRendering;
using Microsoft.Extensions.DependencyInjection;
using MudBlazor;
using MudBlazor.Extensions;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Equivalence;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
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

        Assert.Contains(NotificationTexts.Loading, html, StringComparison.Ordinal);
        Assert.DoesNotContain(NotificationTexts.Nothing, html, StringComparison.Ordinal);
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

        public Place(params NotificationItem[] items)
        {
            Desk.Items = [.. items];
            Screen = ComponentRenderer.CreateFor([], services =>
            {
                services.AddSingleton<INotificationsClient>(Desk);
                services.AddSingleton<ILiveTransport>(transport);
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton(Fake.Of<ICountsClient>((_, _) => Task.FromResult<object>(ApiResult<CountSummary>.Success(new(4, 4, 0)))));
                services.AddSingleton(NotAsked<IOrdersClient>());
                services.AddSingleton(NotAsked<IIdentityAdminClient>());
                services.AddSingleton(NotAsked<IEquivalenceClient>());
                services.AddSingleton(NotAsked<IReceiptsClient>());
                services.AddSingleton(NotAsked<IPutawayClient>());
                services.AddSingleton(NotAsked<ITransfersClient>());
                services.AddSingleton(NotAsked<IPutBackClient>());
            });
        }

        public NotificationDesk Desk { get; } = new();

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

        private async Task StartAsync()
        {
            await Screen.Service<PendingWork>().UseAsync(
                k => k is InventoryPermissions.CountsView or InventoryPermissions.BinsView or InventoryPermissions.StockView or InventoryPermissions.CountsApprove, null);
            await Feed.UseAsync();
        }

        private static T NotAsked<T>() where T : class => Fake.Of<T>((name, _) => throw new NotSupportedException(name));

        public ValueTask DisposeAsync() => Screen.DisposeAsync();
    }
}
