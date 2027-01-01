using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// The place of a tab below the strip: its page, or a card where it has none that can live. All places lie above each other and fill the same room; only
/// that of the tab in front shows something, and for a moment the page before it (<see cref="Stays"/>). The page is a window of its own, so what is to be
/// seen with it takes room from it and never lies over it.
/// </summary>
internal sealed partial class TabPlace : UserControl
{
    private readonly WorkspaceTab tab;
    private readonly ITabView view;

    public TabPlace(WorkspaceTab tab, ITabView view)
    {
        this.tab = tab;
        this.view = view;
        InitializeComponent();
        CloseTab.Visibility = tab.IsPinned ? Visibility.Collapsed : Visibility.Visible;
        view.TitleChanged += tab.Titled;
        view.ProblemChanged += Note;
        view.StartingChanged += Draw;
        tab.PropertyChanged += (_, _) => Draw();
        // Without its runtime the browser has said so already, before anybody could listen.
        Note();
        Page.Child = view.Element;
    }

    /// <summary>"Sekmeyi kapat" on the card.</summary>
    public event Action<WorkspaceTab>? CloseRequested;

    /// <summary>The keyboard lost its place here: the card came where the page was, or the page is loaded anew because the person wanted it.</summary>
    public event Action? KeyboardLost;

    /// <summary><see cref="Mark"/> may have changed.</summary>
    public event Action<WorkspaceTab, TabMark>? Marked;

    public TabMark Mark => view.IsStarting ? TabMark.Starting : tab.IsBroken ? TabMark.Broken : TabMark.None;

    /// <summary>Its page is seen also while its tab is not in front any more: until the next one is drawn.</summary>
    public bool Stays
    {
        get;
        set
        {
            field = value;
            Draw();
        }
    }

    /// <summary>What is wrong with the page. While it is loaded anew, what was wrong before is no answer any more.</summary>
    private TabProblem? Wrong => view.IsStarting ? null : view.Problem;

    /// <summary>Also of one that threw: it says so itself, where the person is looking.</summary>
    private bool HasPage => Wrong is null or TabProblem.PageFailed or TabProblem.NotResponding;

    /// <summary>To the page, or to what there is to do in its place.</summary>
    public void TakeFocus()
    {
        if (Problem.IsVisible)
        {
            Reopen.Focus();
        }
        else
        {
            view.TakeFocus();
        }
    }

    public void StandOver() => view.StandOver();

    /// <summary>Ends when its page is drawn. Nobody waits for a card, or for a page that is still on its way.</summary>
    public Task SeenAsync() => view.IsStarting || !HasPage ? Task.CompletedTask : view.SeenAsync();

    /// <summary>Ends the page, in every state it may be in.</summary>
    public Task CloseAsync() => view.CloseAsync();

    private void Note()
    {
        // One that does not respond may come back, and with it all that was typed: it is not broken, and its tab may still ask about that.
        if (view.Problem is not (null or TabProblem.NotResponding))
        {
            tab.Broke();
        }

        Draw();
        if (Problem.Visibility == Visibility.Visible)
        {
            KeyboardLost?.Invoke();
        }
    }

    private void Draw()
    {
        if (!HasPage)
        {
            (Problem.Title, Problem.Text) = FrameTexts.Card(Wrong!.Value);
        }

        Show(Waiting, tab.IsShown && Wrong == TabProblem.NotResponding);
        Show(OldPermissions, tab.IsShown && tab.HasOldPermissions && Wrong is null);
        Show(view.Element, (tab.IsShown || Stays) && HasPage);
        Show(Problem, tab.IsShown && !HasPage);
        Marked?.Invoke(tab, Mark);

        static void Show(UIElement element, bool isSeen) => element.Visibility = isSeen ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnReopen(object sender, RoutedEventArgs e) => Reload();

    private async void Reload()
    {
        await view.ReloadAsync();
        KeyboardLost?.Invoke();
    }

    /// <summary>The page is well: what was typed in it goes only with the person's word, which the page asks for itself.</summary>
    private async void Refresh()
    {
        var asking = tab.MayLeaveAsync();
        if (!asking.IsCompleted)
        {
            // Into the page, where it is answered.
            KeyboardLost?.Invoke();
        }

        // Pressed twice it was one question, and the page stands anew already. Or the tab is closed: the same answer was waited for there too.
        if (await asking && tab.HasOldPermissions)
        {
            Reload();
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(tab);
}
