using System.Windows.Controls;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class StripTests
{
    [Fact]
    public Task Each_tab_has_its_header_in_the_order_of_the_tabs_and_the_plus_stands_behind_the_last() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var orders = tabs.ShowScreen("/siparisler")!;
        tabs.OpenNew("/hareketler", behind: true);

        Assert.Equal(["Ana Sayfa", "Siparişler ve Ayırmalar", "Hareket Geçmişi"], Headers(view).Select(header => header.Title));
        Assert.Equal(tabs.All.Select(tab => tab.Icon), Headers(view).Select(header => header.Icon));
        Assert.Equal([false, true, false], Headers(view).Select(header => header.IsSelected));
        // "Ana Sayfa" is always open.
        Assert.Equal([false, true, true], Headers(view).Select(header => header.CanClose));
        Assert.Same(view.Strip.Plus, view.Strip.Row.Children[^1]);

        var page = stage.PageOf(orders).Arrive();
        stage.PageOf(orders).Call("Sipariş MS-000007");
        page.Go("/siparisler/7");
        Assert.Equal("Sipariş MS-000007", Headers(view)[1].Title);

        await tabs.CloseAsync(orders);
        Assert.Equal(["Ana Sayfa", "Hareket Geçmişi"], Headers(view).Select(header => header.Title));
        Assert.Equal([false, true], Headers(view).Select(header => header.IsSelected));
    });

    [Fact]
    public Task A_click_on_a_tab_brings_it_to_the_front_and_the_keyboard_into_its_page() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var behind = tabs.OpenNew("/hareketler", behind: true)!;
        stage.Settle();
        Assert.Equal(0, stage.PageOf(behind).Focused);

        Hand.Click(HeaderOf(view, behind));
        Assert.Same(behind, tabs.Active);
        Assert.NotEqual(0, stage.PageOf(behind).Focused);

        // Also on the one that is in front already: the keyboard was in the strip.
        var before = stage.PageOf(behind).Focused;
        Hand.Click(HeaderOf(view, behind));
        Assert.Equal(before + 1, stage.PageOf(behind).Focused);
    });

    [Fact]
    public Task The_cross_and_the_middle_button_close_a_tab_but_never_the_first() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var (first, second) = (tabs.OpenNew("/hareketler")!, tabs.OpenNew("/siparisler")!);
        Themed.Lay((Control)view.Parent, new(1366, 736));

        Hand.Click(Themed.Parts<Button>(HeaderOf(view, second)).Single());
        Assert.Equal([tabs.Home, first], tabs.All);
        Assert.NotEqual(0, stage.PageOf(first).Focused);
        Assert.True(stage.PageOf(second).Closed);

        Hand.MiddleClick(HeaderOf(view, first));
        Assert.Equal([tabs.Home], tabs.All);
        Hand.MiddleClick(HeaderOf(view, tabs.Home));
        Assert.Equal([tabs.Home], tabs.All);
    });

    [Fact]
    public Task The_right_button_offers_the_same_again_and_to_close_it_or_the_others() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        // Alone, "Ana Sayfa" can only be opened again.
        Assert.Equal([("Aynısını yeni sekmede aç", true), ("Kapat", false), ("Diğerlerini kapat", false)], Offered(tabs.Home));

        var (orders, history, stock) = (tabs.OpenNew("/siparisler?durum=toplanacak")!, tabs.OpenNew("/hareketler")!, tabs.OpenNew("/stok-durumu")!);
        stage.Settle();
        Assert.Equal([true, false, true], Offered(tabs.Home).Select(row => row.Enabled));
        Assert.Equal([true, true, true], Offered(orders).Select(row => row.Enabled));

        Hand.Choose(MenuOf(orders).OpenAgain);
        stage.Settle();
        Assert.Equal(("/siparisler?durum=toplanacak", tabs.All[4]), (tabs.Active.Address, tabs.Active));
        Assert.NotEqual(0, stage.PageOf(tabs.Active).Focused);

        Hand.Choose(MenuOf(orders).Close);
        stage.Settle();
        Assert.DoesNotContain(orders, tabs.All);

        var before = stage.PageOf(history).Focused;
        Hand.Choose(MenuOf(history).CloseOthers);
        stage.Settle();
        Assert.Equal([tabs.Home, history], tabs.All);
        Assert.True(stage.PageOf(stock).Closed);
        Assert.Same(history, tabs.Active);
        Assert.NotEqual(before, stage.PageOf(history).Focused);
        // With nothing but "Ana Sayfa" beside it there are no others.
        Assert.Equal([true, true, false], Offered(history).Select(row => row.Enabled));

        TabMenu MenuOf(WorkspaceTab tab) => Hand.RightClick<TabMenu>(HeaderOf(view, tab));

        List<(object Words, bool Enabled)> Offered(WorkspaceTab tab) => [.. MenuOf(tab).Items.Cast<MenuItem>().Select(row => (row.Header, row.IsEnabled))];
    });

    [Fact]
    public Task While_a_page_asks_about_what_was_not_saved_the_keyboard_is_in_it() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var asking = tabs.OpenNew("/hareketler")!;
        var page = stage.PageOf(asking).Arrive();
        page.Unsaved = new TaskCompletionSource<bool>();
        tabs.Activate(tabs.Home);
        stage.Settle();
        var before = stage.PageOf(asking).Focused;

        Hand.MiddleClick(HeaderOf(view, asking));
        Assert.Same(asking, tabs.Active);
        Assert.NotEqual(before, stage.PageOf(asking).Focused);

        page.Unsaved.SetResult(false);
        await Task.Yield();
        stage.Settle();
        Assert.Contains(asking, tabs.All);
        Assert.False(stage.PageOf(asking).Closed);
    });

    [Fact]
    public Task The_plus_opens_an_empty_tab_and_one_too_many_is_refused_in_the_status_bar() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        for (var count = 2; count <= WorkspaceTabs.Most; count++)
        {
            Hand.Click(view.Strip.Plus);
            Assert.Equal((count, tabs.All[^1], "/"), (tabs.All.Count, tabs.Active, tabs.Active.Address));
        }

        Assert.Equal("", view.Bottom.Message.Text);
        Hand.Click(view.Strip.Plus);
        Assert.Equal(WorkspaceTabs.Most, tabs.All.Count);
        Assert.Equal((DesktopTexts.TooManyTabs, true), (view.Bottom.Message.Text, view.Bottom.Warning.IsVisible));
    });

    private static List<TabHeader> Headers(WorkspaceView view) => [.. view.Strip.Row.Children.OfType<TabHeader>()];

    private static TabHeader HeaderOf(WorkspaceView view, WorkspaceTab tab) => Headers(view).Single(header => header.CommandParameter == tab);
}
