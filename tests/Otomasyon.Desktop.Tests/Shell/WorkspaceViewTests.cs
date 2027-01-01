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
