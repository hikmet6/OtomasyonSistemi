using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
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
