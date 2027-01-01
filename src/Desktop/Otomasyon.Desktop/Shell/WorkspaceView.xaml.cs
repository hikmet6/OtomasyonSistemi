using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// One workspace on the screen: rail, menu, strip, pages, status bar. Hidden with <see cref="Visibility.Collapsed"/> it shows nothing of itself, and its pages
/// go on. Of a locked workspace it shows nothing in any case.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    private readonly Workspace workspace;

    public WorkspaceView(DesktopCore core, Workspace workspace, WebEnvironment browser, string version)
        : this(core, workspace, version, tab => new TabView(browser, workspace.TabServices, tab))
    {
    }

    internal WorkspaceView(DesktopCore core, Workspace workspace, string version, Func<WorkspaceTab, ITabView> open)
    {
        this.workspace = workspace;
        InitializeComponent();

        // The clock of the program, whose timers come back on this thread, and the line the pages of this workspace say something in too.
        var clock = workspace.TabServices.GetRequiredService<TimeProvider>();
        var messages = workspace.TabServices.GetRequiredService<StatusLine>();
        var tabs = workspace.Tabs;

        Rail.Show(workspace, clock);
        Rail.ScreenRequested += route =>
        {
            tabs.ShowScreen(route);
            TakeFocusSoon();
        };
        Bottom.Show(messages, workspace.Live, clock, core.Settings.Server?.Authority ?? "", version);
        tabs.Refused += sentence => messages.Say(sentence, warning: true);

        Strip.Used += TakeFocusSoon;
        Strip.Show(tabs);
        // After the strip: each page tells its tab there how it is.
        Pages.Marked += Strip.Mark;
        Pages.Used += TakeFocusSoon;
        Pages.Show(tabs, open);

        tabs.PropertyChanged += (_, _) => TakeFocusSoon();
        workspace.PropertyChanged += (_, _) => ShowLock();
        ShowLock();
    }

    /// <summary>The keyboard goes to the page in front, or to what there is to do in its place. Only after the person did something in this window.</summary>
    public void TakeFocus() => Pages.TakeFocus();

    /// <summary>Ends all its pages in every state; the workspace is closed already.</summary>
    public Task CloseAsync()
    {
        Rail.Dispose();
        Bottom.Dispose();
        return Pages.CloseAsync();
    }

    /// <summary>When what the person has just done is over: a button that is pressed takes the keyboard itself first, and a new page has to stand in the window.</summary>
    private void TakeFocusSoon() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        // Somebody who went to another program meanwhile types there.
        if (IsVisible && Window.GetWindow(this) is null or { IsActive: true })
        {
            TakeFocus();
        }
    });

    /// <summary>The window around it hides the workspace then. Nothing of it can be seen or reached even if it forgets to.</summary>
    private void ShowLock() => Whole.Visibility = workspace.Locked is null ? Visibility.Visible : Visibility.Collapsed;
}
