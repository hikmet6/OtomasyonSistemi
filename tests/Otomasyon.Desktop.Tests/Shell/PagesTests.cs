using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>The places of the tabs below the strip: whose page is seen, and what stands there when a page cannot be.</summary>
public sealed class PagesTests
{
    [Fact]
    public Task Only_the_page_of_the_tab_in_front_is_seen_and_the_others_go_on() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var orders = tabs.OpenNew("/siparisler")!;
        var behind = tabs.OpenNew("/hareketler", behind: true)!;
        stage.Settle();
        Assert.Equal([false, true, false], Seen());
        // A page that is opened behind takes its size from the place it stands in.
        Assert.All(tabs.All, tab => Assert.Equal(new Size(1366 - 64, 736 - 36 - 24), ((UIElement)stage.PageOf(tab).Parent).RenderSize));

        tabs.Activate(behind);
        Assert.Equal([false, false, true], Seen());
        Assert.All(tabs.All, tab => Assert.False(stage.PageOf(tab).Closed));

        await tabs.CloseAsync(orders);
        Assert.True(stage.PageOf(orders).Closed);
        Assert.DoesNotContain(stage.PageOf(orders), Themed.Parts<StandInPage>(view));

        List<bool> Seen() => [.. tabs.All.Select(tab => stage.PageOf(tab).IsVisible)];
    });

    [Fact]
    public Task What_a_page_says_reaches_its_tab() => ShellStage.RunAsync(async stage =>
    {
        await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        stage.PageOf(tabs.Home).Arrive();

        stage.PageOf(tabs.Home).Ask("/hareketler?urun=5", behind: true);
        Assert.Equal(("/hareketler?urun=5", tabs.Home), (tabs.All[1].Address, tabs.Active));
        stage.PageOf(tabs.Home).Ask("/siparisler", behind: false);
        Assert.Equal(("/siparisler", tabs.All[2]), (tabs.All[2].Address, tabs.Active));

        stage.PageOf(tabs.Active).Arrive();
        stage.PageOf(tabs.Active).Call("Sipariş MS-000007");
        Assert.Equal("Sipariş MS-000007", tabs.Active.Title);
    });

    [Fact]
    public Task A_tab_shows_that_its_page_is_on_the_way_and_then_that_it_is_there() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        Assert.Equal(TabMark.Starting, MarkOf(view, tabs.Home));
        stage.PageOf(tabs.Home).Arrive();
        Assert.Equal(TabMark.None, MarkOf(view, tabs.Home));

        var behind = tabs.OpenNew("/hareketler", behind: true)!;
        Assert.Equal(TabMark.Starting, MarkOf(view, behind));
        stage.PageOf(behind).Arrive();
        Assert.Equal(TabMark.None, MarkOf(view, behind));
    });

    public static TheoryData<TabProblem> Dead { get; } =
        [TabProblem.RuntimeMissing, TabProblem.RuntimeTooOld, TabProblem.FolderNotWritable, TabProblem.NotStartedInTime, TabProblem.NotStarted, TabProblem.ProcessEnded];

    [Theory]
    [MemberData(nameof(Dead))]
    public Task In_place_of_a_page_that_cannot_live_stands_a_card_that_says_why_and_opens_it_again(TabProblem problem) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var tab = tabs.OpenNew("/hareketler")!;
        var page = stage.PageOf(tab);
        page.Arrive();
        page.Stand(problem);
        stage.Settle();

        var place = PlaceOf(page);
        Assert.Equal((false, true, false), (page.IsVisible, place.Problem.IsVisible, place.Waiting.IsVisible));
        Assert.Equal(FrameTexts.Card(problem), (place.Problem.Title, place.Problem.Text));
        Assert.DoesNotMatch("[.]$", place.Problem.Title); // As the title of every other card.
        Assert.Equal((true, TabMark.Broken), (tab.IsBroken, MarkOf(view, tab)));

        // In another tab nothing of it is seen, and back again it is still there.
        tabs.Activate(tabs.Home);
        Assert.False(place.Problem.IsVisible);
        tabs.Activate(tab);
        Assert.True(place.Problem.IsVisible);

        // The keyboard is where there is something to do.
        var before = page.Focused;
        stage.Settle();
        Assert.Same(place.Reopen, stage.Asked());
        Assert.Equal(before, page.Focused);
        Hand.Click(place.Reopen);
        Assert.Equal((1, true, false, TabMark.Starting), (page.Reloads, page.IsVisible, place.Problem.IsVisible, MarkOf(view, tab)));
        Assert.Equal(before + 1, page.Focused);

        // It fails for the same reason, and then it comes.
        page.Stand(problem);
        Assert.Equal((false, true, TabMark.Broken), (page.IsVisible, place.Problem.IsVisible, MarkOf(view, tab)));
        Hand.Click(place.Reopen);
        page.Arrive();
        Assert.Equal((true, false, TabMark.None), (page.IsVisible, place.Problem.IsVisible, MarkOf(view, tab)));
    });

    public static MatrixTheoryData<TabProblem, double> DeadAndScales => new(Dead.Select(row => row.Data), [1, 1.25, 1.5, 1.75, 2]);

    /// <summary>On a screen of 1366 x 768 at 150 %, and beside the open menu.</summary>
    [Theory]
    [MemberData(nameof(DeadAndScales))]
    public Task The_card_has_room_on_a_small_screen_at_any_scale(TabProblem problem, double scale) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew("/hareketler")!);
        page.Stand(problem);
        view.ToggleMenu(fromKeyboard: false);

        Themed.Lay((Control)view.Parent, new Size(910, 432), scale);

        Assert.Empty(Themed.CutOff(PlaceOf(page)));
    });

    /// <summary>Without its runtime the browser says so at once.</summary>
    [Fact]
    public Task A_page_that_cannot_live_from_its_first_moment_has_a_card_and_a_mark_like_any_other() => ShellStage.RunAsync(async stage =>
    {
        stage.Made = page => page.Stand(TabProblem.RuntimeMissing);
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        tabs.OpenNew("/hareketler", behind: true);

        Assert.True(PlaceOf(stage.PageOf(tabs.Home)).Problem.IsVisible);
        Assert.All(tabs.All, tab => Assert.Equal((true, TabMark.Broken), (tab.IsBroken, MarkOf(view, tab))));
    });

    /// <summary>The keyboard was in the page that is gone. What there is to do now has it, and only in the tab the person sees.</summary>
    [Fact]
    public Task When_a_page_dies_under_the_hands_of_the_person_the_keyboard_goes_to_the_card() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var front = tabs.OpenNew("/hareketler")!;
        stage.PageOf(front).Arrive();
        stage.Settle();
        stage.Asked();

        stage.PageOf(tabs.Home).Stand(TabProblem.ProcessEnded);
        stage.Settle();
        Assert.Null(stage.Asked());
        stage.PageOf(front).Stand(TabProblem.ProcessEnded);
        stage.Settle();
        Assert.Same(PlaceOf(stage.PageOf(front)).Reopen, stage.Asked());
    });

    [Fact]
    public Task A_tab_without_a_page_can_be_closed_there_and_the_first_one_only_opened_again() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var tab = tabs.OpenNew("/hareketler")!;
        stage.PageOf(tab).Stand(TabProblem.ProcessEnded);
        stage.Settle();
        Hand.Click(PlaceOf(stage.PageOf(tab)).CloseTab);
        Assert.Equal([tabs.Home], tabs.All);

        stage.PageOf(tabs.Home).Stand(TabProblem.ProcessEnded);
        stage.Settle();
        var place = PlaceOf(stage.PageOf(tabs.Home));
        Assert.Equal((false, true), (place.CloseTab.IsVisible, place.Reopen.IsVisible));
        Assert.Equal(TabMark.Broken, MarkOf(view, tabs.Home));
    });

    [Fact]
    public Task A_page_that_threw_says_so_itself_and_only_its_tab_is_marked() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var home = stage.Core.Workspaces.Front!.Tabs.Home;
        var page = stage.PageOf(home);
        page.Arrive();
        page.Stand(TabProblem.PageFailed);

        var place = PlaceOf(page);
        Assert.Equal((true, false, false), (page.IsVisible, place.Problem.IsVisible, place.Waiting.IsVisible));
        Assert.Equal((true, TabMark.Broken), (home.IsBroken, MarkOf(view, home)));
    });

    [Fact]
    public Task A_page_that_does_not_respond_keeps_its_place_and_its_changes_under_a_line() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var tab = tabs.OpenNew("/hareketler")!;
        var page = stage.PageOf(tab);
        var inside = page.Arrive();
        inside.Unsaved = new TaskCompletionSource<bool>();
        page.Stand(TabProblem.NotResponding);
        stage.Settle();

        var place = PlaceOf(page);
        Assert.Equal((true, false, true), (page.IsVisible, place.Problem.IsVisible, place.Waiting.IsVisible));
        Assert.Equal((false, TabMark.None), (tab.IsBroken, MarkOf(view, tab)));
        // It may come back with all that was typed: closing still asks.
        _ = tabs.CloseAsync(tab);
        Assert.Equal((1, true), (inside.Questions, tabs.All.Contains(tab)));

        page.Stand(null);
        Assert.Equal((true, false), (page.IsVisible, place.Waiting.IsVisible));
        inside.Unsaved.SetResult(false);
        stage.Settle();

        page.Stand(TabProblem.NotResponding);
        Hand.Click(Themed.Parts<Button>(place.Waiting).Single());
        Assert.Equal((1, true, false), (page.Reloads, page.IsVisible, place.Waiting.IsVisible));
    });

    [Fact]
    public Task A_page_from_before_other_permissions_says_so_and_stays_until_the_person_wants_it_anew() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        stage.PageOf(tabs.Home).Arrive();
        var tab = tabs.OpenNew("/hareketler")!;
        var page = stage.PageOf(tab);
        page.Arrive();
        await ComeBackWithOthersAsync(stage);

        var place = PlaceOf(page);
        Assert.Equal((true, false, true), (page.IsVisible, place.Waiting.IsVisible, place.OldPermissions.IsVisible));
        Assert.Equal(("Yetkileriniz değişti. Bu sayfa eskisini gösteriyor.", "Sayfayı yenile"), (place.OldPermissions.Text, place.OldPermissions.Way));
        Assert.Equal((0, TabMark.None), (page.Reloads, MarkOf(view, tab)));
        // Every tab says it, when it is in front.
        Assert.False(PlaceOf(stage.PageOf(tabs.Home)).OldPermissions.IsVisible);
        tabs.Activate(tabs.Home);
        Assert.Equal((true, false), (PlaceOf(stage.PageOf(tabs.Home)).OldPermissions.IsVisible, place.OldPermissions.IsVisible));
        tabs.Activate(tab);

        // While it does not respond that is what counts: it could not be asked about its changes.
        page.Stand(TabProblem.NotResponding);
        Assert.Equal((true, false), (place.Waiting.IsVisible, place.OldPermissions.IsVisible));
        page.Stand(null);

        stage.Settle();
        var focused = page.Focused;
        Hand.Click(place.OldPermissions.Button);
        Assert.Equal((1, false, true), (page.Reloads, place.OldPermissions.IsVisible, page.Focused > focused));
        page.Arrive();
        Assert.False(place.OldPermissions.IsVisible);
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task A_page_with_old_permissions_is_loaded_anew_only_after_its_own_question_about_unsaved_changes(bool mayLeave) => ShellStage.RunAsync(async stage =>
    {
        await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew("/hareketler")!);
        var inside = page.Arrive();
        inside.Unsaved = new TaskCompletionSource<bool>();
        await ComeBackWithOthersAsync(stage);
        var line = PlaceOf(page).OldPermissions;
        var focused = page.Focused;

        Hand.Click(line.Button);
        Hand.Click(line.Button);
        Assert.Equal((1, 0, true), (inside.Questions, page.Reloads, page.Focused > focused));

        inside.Unsaved.SetResult(mayLeave);
        stage.Settle();
        Assert.Equal((mayLeave ? 1 : 0, !mayLeave), (page.Reloads, line.IsVisible));
    });

    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    [InlineData(1.75)]
    [InlineData(2)]
    public Task The_line_over_a_page_has_room_on_a_small_screen_at_any_scale(double scale) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew("/hareketler")!);
        page.Arrive();
        await ComeBackWithOthersAsync(stage);
        view.ToggleMenu(fromKeyboard: false);

        Themed.Lay((Control)view.Parent, new Size(910, 432), scale);

        var line = PlaceOf(page).OldPermissions;
        Assert.InRange(line.ActualHeight, 28, 60);
        Assert.Empty(Themed.CutOff(line));
    });

    [Fact]
    public Task The_end_of_a_workspace_ends_all_its_pages_and_waits_for_them() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var workspace = stage.Core.Workspaces.Front!;
        var tab = workspace.Tabs.OpenNew("/hareketler")!;
        var (home, other) = (stage.PageOf(workspace.Tabs.Home), stage.PageOf(tab));
        other.Ending = new TaskCompletionSource();

        Assert.True(await stage.Core.Workspaces.SignOutAsync());
        // What a click began is over only now.
        view.TakeFocus();
        var ended = view.CloseAsync();
        Assert.Equal((true, true, false), (home.Closed, other.Closed, ended.IsCompleted));
        other.Ending.SetResult();
        await ended;
    });

    /// <summary>The frame closes its pages also when the program ends while they are still open in the workspace.</summary>
    [Fact]
    public Task Pages_of_a_workspace_that_is_open_still_end_too() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var home = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.Home);
        await view.CloseAsync();
        Assert.True(home.Closed);
    });

    /// <summary>The person has locked the computer, and an administrator has given them other permissions meanwhile.</summary>
    private static async Task ComeBackWithOthersAsync(ShellStage stage)
    {
        var user = stage.Core.Workspaces.Front!.User.UserName;
        stage.Core.Workspaces.SwitchUser();
        stage.Server.People[user] = stage.Server.People[user] with { Permissions = ["baska.gor"] };
        await stage.SignInAsync(user);
        await stage.SettleAsync();
    }

    private static TabPlace PlaceOf(StandInPage page) => (TabPlace)((FrameworkElement)((FrameworkElement)page.Parent).Parent).Parent;

    private static TabMark MarkOf(WorkspaceView view, WorkspaceTab tab) =>
        view.Strip.Row.Children.OfType<TabHeader>().Single(header => header.CommandParameter == tab).Mark;
}
