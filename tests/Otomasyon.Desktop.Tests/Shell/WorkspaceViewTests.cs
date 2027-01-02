using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Look;

namespace Otomasyon.Desktop.Tests.Shell;

public sealed class WorkspaceViewTests
{
    [Fact]
    public Task Nothing_of_a_locked_workspace_is_seen_or_can_be_reached() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var workspace = stage.Core.Workspaces.Front!;
        workspace.Tabs.OpenNew("/hareketler");
        Assert.NotEmpty(Seen(view));

        stage.Core.Workspaces.SwitchUser();
        stage.Settle();
        Assert.Empty(Seen(view));
        Assert.All(workspace.Tabs.All, tab => Assert.False(stage.PageOf(tab).Closed));

        await stage.SignInAsync("ayse");
        stage.Settle();
        Assert.NotEmpty(Seen(view));
        Assert.True(stage.PageOf(workspace.Tabs.Active).IsVisible);
    });

    /// <summary>Open, each of them is a window of its own and would stay over the sign-in. No test opens one: what is asked is whether it was told to close.</summary>
    [Fact]
    public Task Locked_its_menus_close() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        ContextMenu[] menus = [view.Person.Menu, view.Strip.Menu];
        Assert.All(menus, menu => menu.ClearValue(ContextMenu.IsOpenProperty));

        stage.Core.Workspaces.SwitchUser();
        stage.Settle();
        Assert.All(menus, menu => Assert.Equal(false, menu.ReadLocalValue(ContextMenu.IsOpenProperty)));
    });

    [Fact]
    public Task The_end_of_the_session_hides_it_as_well() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        stage.Server.End(1);
        await stage.Core.Workspaces.Front!.Notifications.RefreshAsync();
        stage.Settle();
        Assert.Empty(Seen(view));
    });

    [Fact]
    public Task The_keyboard_goes_through_it_as_one_reads_it_and_then_into_the_page() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var tab = tabs.OpenNew("/hareketler")!;
        tabs.OpenNew("/siparisler", behind: true);
        stage.PageOf(tab).Arrive();
        stage.Settle();
        var header = view.Strip.Row.Children.OfType<TabHeader>().Single(header => header.IsSelected);
        var cross = Themed.Parts<Button>(header).Single();
        // To the other tabs one comes from the chosen one with the arrows.
        List<UIElement> rail = [view.Rail.Menu, view.Rail.Notifications, view.Rail.Tasks];
        List<UIElement> strip = [header, cross, view.Strip.Plus, view.Person.Opener];
        Assert.Equal([.. rail, .. strip, stage.PageOf(tab)], TabOrder.In(view));

        view.ToggleMenu(fromKeyboard: true);
        stage.Settle();
        Assert.Equal([.. rail, view.Menu.Search, view.Menu.Tree, .. strip, stage.PageOf(tab)], TabOrder.In(view));

        // In place of a page that is gone one comes to what there is to do.
        view.ToggleMenu(fromKeyboard: true);
        stage.PageOf(tab).Stand(TabProblem.ProcessEnded);
        stage.Settle();
        var stops = TabOrder.In(view);
        Assert.Equal(["Sekmeyi kapat", "Yeniden aç"], stops.Except([.. rail, .. strip]).Select(NameOf));
        Assert.All(stops, stop => Assert.NotEmpty(NameOf(stop)));

        // Of a locked one there is nothing to come to.
        stage.Core.Workspaces.SwitchUser();
        stage.Settle();
        Assert.Empty(TabOrder.In(view));

        static string NameOf(UIElement stop) => UIElementAutomationPeer.CreatePeerForElement(stop).GetName();
    });

    /// <summary>Pressed, the button takes the keyboard with it when it goes.</summary>
    [Theory]
    [InlineData("Sonra")]
    [InlineData("Yeniden başlat")]
    public Task After_the_answer_to_a_new_version_the_keyboard_is_in_the_page_again(string answer) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var page = stage.PageOf(stage.Core.Workspaces.Front!.Tabs.OpenNew("/hareketler")!);
        page.Arrive();
        view.LaterRequested += () => view.OfferUpdate(null);
        view.OfferUpdate("Yeni sürüm hazır");
        stage.Settle();
        var before = page.Focused;

        Hand.Click(Themed.Parts<Button>(view.Update).Single(button => (string)button.Content == answer));

        Assert.Equal(before + 1, page.Focused);
    });

    /// <summary>As the program makes it: with the real tabs, whose way to a page ends here before a browser is started.</summary>
    /// <summary>The list of the screens gives the keyboard on to one of its rows. On the way back it has to let go of it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task Backwards_it_comes_through_the_open_menu_to_the_rail(bool isMarked) => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        view.ToggleMenu(fromKeyboard: true);
        stage.Settle();
        ((TreeViewItem)((TreeViewItem)view.Menu.Tree.Items[0]).Items[0]).IsSelected = isMarked;

        stage.Asked();
        List<UIElement> way = [TabOrder.In(view.Strip)[0]];
        while (way[^1] != view.Rail.Menu && way.Count < 20)
        {
            var next = TabOrder.Before(way[^1])!;
            Hand.Give(next, from: way[^1]);
            way.Add(stage.Asked() as UIElement ?? next);
        }

        Assert.IsType<TreeViewItem>(way[1]);
        Assert.Equal([view.Menu.Search, view.Rail.Menu], [way[2], way[^1]]);
    });

    [Fact]
    public Task With_the_tabs_of_the_program_it_says_why_there_is_no_page_and_ends_them() => ShellStage.RunAsync(async stage =>
    {
        var workspace = await stage.SignInAsync("ayse");
        var home = workspace.Tabs.Home;
        var broken = new TaskCompletionSource();
        home.PropertyChanged += (_, _) =>
        {
            if (home.IsBroken)
            {
                broken.TrySetResult();
            }
        };

        var view = stage.Show(new WorkspaceView(stage.Core, workspace, stage.MakeNoBrowser(), ShellStage.Version));
        var header = Assert.Single(view.Strip.Row.Children.OfType<TabHeader>());
        Assert.Equal(TabMark.Starting, header.Mark);
        Assert.DoesNotContain(Themed.Parts<Card>(view), card => card.IsVisible);

        await broken.Task.WaitAsync(TimeSpan.FromSeconds(30));
        stage.Settle();
        var card = Assert.Single(Themed.Parts<Card>(view), card => card.IsVisible);
        Assert.Equal(FrameTexts.Card(TabProblem.FolderNotWritable), (card.Title, card.Text));
        Assert.Equal(TabMark.Broken, header.Mark);

        Assert.True(await stage.Core.Workspaces.SignOutAsync());
        await view.CloseAsync().WaitAsync(TimeSpan.FromSeconds(30));
    });

    /// <summary>In the smallest window there is, and with as much open as there can be.</summary>
    [Theory]
    [InlineData(1)]
    [InlineData(1.25)]
    [InlineData(1.5)]
    public Task Nothing_is_cut_off(double scale) => ShellStage.RunAsync(async stage =>
    {
        var view = stage.Show(await stage.SignInAsync("ayse"));
        await stage.SettleAsync();
        while (stage.Core.Workspaces.Front!.Tabs.All.Count < 12)
        {
            stage.Core.Workspaces.Front.Tabs.OpenEmpty();
        }

        Themed.Lay((Control)view.Parent, new Size(1024, 640), scale);
        // So many tabs do not fit there: their names end in three dots, and the last one that is seen fades away.
        Assert.Empty(Themed.CutOff(view).Except(["TextBlock Name", "TabHeader "]));
        Assert.All(Themed.Parts<RailButton>(view.Rail), button => Assert.Equal(64, button.ActualWidth));
    });

    /// <summary>All but the two empty frames every control of this kind has around its content.</summary>
    private static List<FrameworkElement> Seen(WorkspaceView view) =>
        [.. Themed.Parts<FrameworkElement>(view).Where(part => part.IsVisible && part.TemplatedParent != view)];
}
