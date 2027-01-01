using System.Windows;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>
/// From one page to the next. A page is drawn only a moment after it is shown, and the one before stands over it so long: the bare ground is not to flash in
/// between. How long that takes in a real browser no test can say that shows no window.
/// </summary>
public sealed class PageChangeTests
{
    [Fact]
    public Task The_page_before_stays_over_the_next_one_until_that_is_drawn() => RunAsync(async (stage, _, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));

        tabs.Activate(orders.Tab);
        Assert.Equal((true, 1), (home.IsVisible, home.Raised));
        // Hidden it would never be drawn.
        Assert.True(orders.IsVisible);

        orders.Drawing!.SetResult();
        stage.Settle();
        Assert.Equal((false, true), (home.IsVisible, orders.IsVisible));
    });

    [Fact]
    public Task A_page_that_is_not_drawn_keeps_nobody_waiting() => RunAsync(async (stage, _, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        orders.Stand(TabProblem.NotResponding);

        tabs.Activate(orders.Tab);
        stage.Clock.Advance(PageStack.DrawLimit - TimeSpan.FromMilliseconds(1));
        stage.Settle();
        Assert.True(home.IsVisible);

        stage.Clock.Advance(TimeSpan.FromMilliseconds(1));
        stage.Settle();
        Assert.Equal((false, true), (home.IsVisible, orders.IsVisible));
    });

    [Fact]
    public Task Who_goes_on_before_a_page_is_drawn_does_not_see_it_any_more() => RunAsync(async (stage, _, tabs) =>
    {
        var (home, orders, stock) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"), await OpenBehindAsync(stage, "/stok-durumu"));

        tabs.Activate(orders.Tab);
        tabs.Activate(stock.Tab);
        Assert.Equal((true, false, true), (home.IsVisible, orders.IsVisible, stock.IsVisible));
        orders.Drawing!.SetResult();
        stage.Settle();
        Assert.Equal((true, false, true), (home.IsVisible, orders.IsVisible, stock.IsVisible));

        stock.Drawing!.SetResult();
        stage.Settle();
        Assert.Equal((false, false, true), (home.IsVisible, orders.IsVisible, stock.IsVisible));
    });

    [Fact]
    public Task Who_goes_back_has_the_page_that_never_went() => RunAsync(async (stage, _, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        home.Drawing = new TaskCompletionSource();

        tabs.Activate(orders.Tab);
        tabs.Activate(tabs.Home);
        Assert.Equal((true, false), (home.IsVisible, orders.IsVisible));
        orders.Drawing!.SetResult();
        stage.Clock.Advance(PageStack.DrawLimit);
        stage.Settle();
        Assert.Equal((true, false), (home.IsVisible, orders.IsVisible));
    });

    /// <summary>A card is drawn with the window. And a page that is only loaded now takes longer: the one before would stand there under its name.</summary>
    [Fact]
    public Task Nothing_stays_for_a_card_or_for_a_page_that_is_still_on_its_way() => RunAsync(async (stage, _, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        orders.Stand(TabProblem.ProcessEnded);

        tabs.Activate(orders.Tab);
        Assert.Equal((false, false), (home.IsVisible, orders.IsVisible));

        tabs.Activate(tabs.Home);
        stage.Made = page => page.Drawing = new TaskCompletionSource();
        var starting = stage.PageOf(tabs.OpenNew("/hareketler")!);
        Assert.False(home.IsVisible);
        stage.Settle();
        Assert.True(starting.IsVisible);
    });

    [Fact]
    public Task A_tab_that_is_closed_ends_when_the_next_page_is_drawn() => RunAsync(async (stage, view, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        orders.Drawing = null;
        tabs.Activate(orders.Tab);
        home.Drawing = new TaskCompletionSource();

        await tabs.CloseAsync(orders.Tab);
        Assert.Equal((true, false, true), (orders.IsVisible, orders.Closed, home.IsVisible));
        // Its place in the strip is gone. What still happens to it finds nobody, and harms nobody.
        orders.Stand(TabProblem.ProcessEnded);

        home.Drawing.SetResult();
        stage.Settle();
        Assert.Equal((true, true), (orders.Closed, home.IsVisible));
        Assert.DoesNotContain(orders, Themed.Parts<StandInPage>(view));
    });

    [Fact]
    public Task A_page_that_waits_for_the_next_one_ends_with_the_workspace() => RunAsync(async (stage, view, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        orders.Drawing = null;
        tabs.Activate(orders.Tab);
        home.Drawing = new TaskCompletionSource();
        await tabs.CloseAsync(orders.Tab);

        await view.CloseAsync();
        Assert.Equal((true, true), (home.Closed, orders.Closed));
    });

    /// <summary>The next person may be there already: of this one nothing waits for anything.</summary>
    [Fact]
    public Task Locked_in_the_middle_of_a_change_no_page_is_seen_any_more() => RunAsync(async (stage, view, tabs) =>
    {
        var (home, orders) = (stage.PageOf(tabs.Home), await OpenBehindAsync(stage, "/siparisler"));
        tabs.Activate(orders.Tab);

        stage.Core.Workspaces.SwitchUser();
        // Not only because all that is around them is hidden.
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (home.Visibility, orders.Visibility));

        stage.Clock.Advance(PageStack.DrawLimit);
        stage.Settle();
        Assert.Equal((Visibility.Collapsed, Visibility.Collapsed), (home.Visibility, orders.Visibility));
        await stage.SignInAsync("ayse");
        Assert.Equal((false, true), (home.IsVisible, orders.IsVisible));
    });

    private static Task RunAsync(Func<ShellStage, WorkspaceView, WorkspaceTabs, Task> test) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        stage.PageOf(tabs.Home).Arrive();
        await test(stage, view, tabs);
    });

    /// <summary>A page that is there, and takes its time to be drawn when it is shown.</summary>
    private static async Task<StandInPage> OpenBehindAsync(ShellStage stage, string address)
    {
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew(address, behind: true)!);
        page.Arrive();
        page.Drawing = new TaskCompletionSource();
        await stage.SettleAsync();
        return page;
    }
}
