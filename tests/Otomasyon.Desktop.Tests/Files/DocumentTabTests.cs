using System.Windows;
using System.Windows.Controls.Primitives;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Shell;
using Otomasyon.Web.Ui.Excel;

namespace Otomasyon.Desktop.Tests.Files;

/// <summary>A tab with a file as it stands in the frame, without a browser. What the browser shows in it is in <c>Tabs/DocumentViewTests</c>.</summary>
public sealed class DocumentTabTests
{
    private static readonly ExcelFile Quote = new("TK-000002-R1.pdf", [1, 2, 3]);

    [Fact]
    public Task Its_right_button_does_not_open_it_again() => ShellStage.RunAsync(async stage =>
    {
        var view = await stage.OpenAsync();
        var tabs = stage.Core.Workspaces.Front!.Tabs;
        var file = tabs.OpenDocument(Quote)!;
        stage.Settle();

        var header = Themed.Parts<TabHeader>(view.Strip).Last();
        Assert.Equal(("TK-000002-R1.pdf", file.Icon, true), (header.Title, header.Icon, header.CanClose));
        var menu = Hand.RightClick<TabMenu>(header);
        Assert.Equal((false, true, false), (menu.OpenAgain.IsEnabled, menu.Close.IsEnabled, menu.CloseOthers.IsEnabled));
        Assert.True(Hand.RightClick<TabMenu>(Themed.Parts<TabHeader>(view.Strip).First()).OpenAgain.IsEnabled);
    });

    /// <summary>A page comes from the services of the workspace; a file is shown by something else, which needs its own two buttons.</summary>
    [Fact]
    public Task Without_a_browser_the_card_stands_there_and_the_file_comes_back_with_it() => ShellStage.RunAsync(async stage =>
    {
        var workspace = await stage.SignInAsync("ayse");
        var view = stage.Show(new WorkspaceView(stage.Core, workspace, stage.MakeNoBrowser(), ShellStage.Version));
        var tab = workspace.Tabs.OpenDocument(Quote)!;
        await ProgramStage.UntilAsync(() => tab.IsBroken, "the browser that cannot start");
        stage.Settle();

        var file = (DocumentView)Themed.Parts<TabPlace>(view.Pages).Last().Page.Child;
        Assert.Equal((TabProblem.FolderNotWritable, false, Visibility.Collapsed), (file.Problem, file.IsStarting, file.Visibility));
        Assert.False(file.Print.IsEnabled);

        // "Yeniden aç": the same bytes again.
        var anew = file.ReloadAsync();
        Assert.Equal((false, true), (tab.IsBroken, file.IsStarting));
        await anew;
        Assert.True(tab.IsBroken);
        Assert.Same(Quote, tab.Document);

        await workspace.Tabs.CloseAsync(tab);
        Assert.Null(tab.Document);
        // Somebody presses in the last moment.
        await file.ReloadAsync();
        Assert.Null(tab.Document);
    });

    /// <summary>So it is not on its way in the strip either, for nobody knows how long.</summary>
    [Fact]
    public Task Opened_behind_it_starts_only_when_it_is_seen() => ShellStage.RunAsync(async stage =>
    {
        var workspace = await stage.SignInAsync("ayse");
        var view = stage.Show(new WorkspaceView(stage.Core, workspace, stage.MakeNoBrowser(), ShellStage.Version));
        var home = Themed.Parts<TabHeader>(view.Strip).First();
        var tab = workspace.Tabs.OpenDocument(Quote, behind: true)!;
        stage.Settle();
        await Task.Delay(200);

        var place = Themed.Parts<TabPlace>(view.Pages).Last();
        var file = (DocumentView)place.Page.Child;
        Assert.Equal((false, null, TabMark.None, false), (file.IsStarting, file.Problem, place.Mark, tab.IsBroken));
        await file.ReloadAsync();
        Assert.False(file.IsStarting);

        workspace.Tabs.Activate(tab);
        Assert.Equal((true, TabMark.Starting), (file.IsStarting, place.Mark));
        await ProgramStage.UntilAsync(() => tab.IsBroken, "the browser that cannot start");
        Assert.Equal(TabProblem.FolderNotWritable, file.Problem);

        // And only once.
        workspace.Tabs.Activate(workspace.Tabs.Home);
        workspace.Tabs.Activate(tab);
        Assert.False(file.IsStarting);
    });

    [Fact]
    public Task Kaydet_saves_the_file_of_the_tab_as_every_other_file() => ShellStage.RunAsync(async stage =>
    {
        var workspace = await stage.SignInAsync("ayse");
        var tab = workspace.Tabs.OpenDocument(Quote)!;

        var file = new DocumentView(stage.MakeNoBrowser(), workspace.TabServices, tab);

        file.Save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        // Pressed twice in a hurry it is one window.
        file.Save.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        await ProgramStage.UntilAsync(() => stage.PlacesAsked.Count > 0, "the window that asks for a place");
        stage.Settle();

        var asked = Assert.Single(stage.PlacesAsked);
        Assert.Equal(("TK-000002-R1.pdf", FileKind.Of("application/pdf")), (asked.FileName, asked.Kind));
    });
}
