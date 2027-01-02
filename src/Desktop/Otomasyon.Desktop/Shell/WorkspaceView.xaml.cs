using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Auth;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// One workspace on the screen: rail, menu, strip, pages, status bar. Hidden with <see cref="Visibility.Collapsed"/> it shows nothing of itself, and its pages
/// go on. Of a locked workspace it shows nothing in any case.
/// </summary>
public sealed partial class WorkspaceView : UserControl
{
    private readonly Workspaces workspaces;
    private readonly Workspace workspace;
    private bool menuFromKeyboard;

    public WorkspaceView(DesktopCore core, Workspace workspace, WebEnvironment browser, string version)
        : this(core, workspace, version, tab => tab.IsDocument ? new DocumentView(browser, workspace.TabServices, tab) : new TabView(browser, workspace.TabServices, tab))
    {
    }

    internal WorkspaceView(DesktopCore core, Workspace workspace, string version, Func<WorkspaceTab, ITabView> open)
    {
        workspaces = core.Workspaces;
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
        Rail.MenuRequested += ToggleMenu;
        Rail.KeyDown += CloseMenuOnEscape;
        Menu.KeyDown += CloseMenuOnEscape;
        Menu.Chosen += Open;
        ShowMenu();
        Bottom.Show(messages, workspace.Live, clock, core.Settings.Server?.Authority ?? "", version);
        tabs.Refused += sentence => messages.Say(sentence, warning: true);

        Person.Show(workspace);
        Person.Menu.SwitchUserRequested += workspaces.SwitchUser;
        Person.Menu.SettingsRequested += () => SettingsRequested?.Invoke();
        Person.Menu.SignOutRequested += SignOut;

        Strip.Used += TakeFocusSoon;
        Strip.Show(tabs);
        // After the strip: each page tells its tab there how it is.
        Pages.Marked += Strip.Mark;
        Pages.Used += TakeFocusSoon;
        Pages.Show(tabs, open, clock);

        Update.RestartRequested += () =>
        {
            RestartRequested?.Invoke();
            // If a page asks about what was not saved, that is answered in the page.
            TakeFocusSoon();
        };
        Update.LaterRequested += () =>
        {
            LaterRequested?.Invoke();
            TakeFocusSoon();
        };

        tabs.PropertyChanged += (_, _) => TakeFocusSoon();
        workspace.PropertyChanged += (_, change) =>
        {
            if (change.PropertyName == nameof(Workspace.User))
            {
                ShowMenu();
            }

            ShowLock();
        };
        ShowLock();
    }

    /// <summary>"Ayarlar" in the menu of the person.</summary>
    public event Action? SettingsRequested;

    /// <summary>The person wants the new version now.</summary>
    public event Action? RestartRequested;

    /// <summary>The person goes on with the one that runs.</summary>
    public event Action? LaterRequested;


    /// <summary>The keyboard goes to the page in front, or to what there is to do in its place. Only after the person did something in this window.</summary>
    public void TakeFocus() => Pages.TakeFocus();

    /// <param name="words">What is said of a new version over the pages; null while none is offered.</param>
    public void OfferUpdate(string? words)
    {
        Update.Words.Text = words ?? "";
        Update.Visibility = words is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>Ends all its pages in every state; the workspace is closed already.</summary>
    public Task CloseAsync()
    {
        Rail.Dispose();
        Bottom.Dispose();
        return Pages.CloseAsync();
    }

    /// <summary>"Menü": opens the panel, or closes it.</summary>
    internal void ToggleMenu(bool fromKeyboard)
    {
        if (Menu.Visibility == Visibility.Visible)
        {
            CloseMenu();
            return;
        }

        menuFromKeyboard = fromKeyboard;
        Menu.Reset();
        Menu.Visibility = Visibility.Visible;
        Rail.Menu.PanelOpen = true;
        Soon(Menu.TakeFocus);
    }

    private void CloseMenuOnEscape(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && Menu.Visibility == Visibility.Visible)
        {
            e.Handled = true;
            CloseMenu();
        }
    }

    /// <summary>The keyboard goes back to where it was: to the button, or into the page for whoever came with the mouse.</summary>
    private void CloseMenu()
    {
        HideMenu();
        Soon(menuFromKeyboard ? () => Rail.Menu.Focus() : TakeFocus);
    }

    private void HideMenu()
    {
        Menu.Visibility = Visibility.Collapsed;
        Rail.Menu.PanelOpen = false;
    }

    private void Open(ScreenEntry screen, bool behind)
    {
        if (behind)
        {
            workspace.Tabs.OpenNew(screen.Route, behind: true);
        }
        else if (workspace.Tabs.ShowScreen(screen) is not null)
        {
            // Without room for one more tab it stays open: closing a tab gives the room, and then the same click works.
            HideMenu();
            TakeFocusSoon();
        }
    }

    private async void SignOut()
    {
        var leaving = workspaces.SignOutAsync();
        // If a page asks about what was not saved, that is answered in the page.
        TakeFocusSoon();
        await leaving;
    }

    /// <summary>The screens the person may see, as the last sign-in answered.</summary>
    private void ShowMenu() => Menu.Show(workspace.User.ToPrincipal().HasPermission);

    private void TakeFocusSoon() => Soon(TakeFocus);

    /// <summary>When what the person has just done is over: a button that is pressed takes the keyboard itself first, and what is new has to stand in the window.</summary>
    private void Soon(Action takeFocus) => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
    {
        // Somebody who went to another program meanwhile types there.
        if (IsVisible && Window.GetWindow(this) is null or { IsActive: true })
        {
            takeFocus();
        }
    });

    /// <summary>The window around it hides the workspace then. Nothing of it can be seen or reached even if it forgets to.</summary>
    private void ShowLock()
    {
        var open = workspace.Locked is null;
        Whole.Visibility = open ? Visibility.Visible : Visibility.Collapsed;
        Bottom.IsLocked = !open;
        if (!open)
        {
            HideMenu();
        }
    }
}
