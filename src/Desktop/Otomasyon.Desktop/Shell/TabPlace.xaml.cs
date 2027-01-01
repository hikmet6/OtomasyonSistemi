using System.Windows;
using System.Windows.Controls;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Tabs;

namespace Otomasyon.Desktop.Shell;

/// <summary>
/// The place of a tab below the strip: its page, or a card where it has none that can live. All places lie above each other and fill the same room; only
/// that of the tab in front shows something. The page is a window of its own, so what is to be seen with it takes room from it and never lies over it.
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
        else if (Waiting.Visibility == Visibility.Visible)
        {
            WaitingText.SayAloud();
        }
    }

    private void Draw()
    {
        // While it is loaded anew, what was wrong before is no answer any more.
        var problem = view.IsStarting ? null : view.Problem;
        // A page that threw says so itself, where the person is looking.
        var stays = problem is null or TabProblem.PageFailed or TabProblem.NotResponding;
        if (!stays)
        {
            (Problem.Title, Problem.Text) = FrameTexts.Card(problem!.Value);
        }

        Show(Waiting, problem == TabProblem.NotResponding);
        Show(view.Element, stays);
        Show(Problem, !stays);
        Marked?.Invoke(tab, Mark);

        void Show(UIElement element, bool isThere) => element.Visibility = isThere && tab.IsShown ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void OnReopen(object sender, RoutedEventArgs e)
    {
        await view.ReloadAsync();
        KeyboardLost?.Invoke();
    }

    private void OnClose(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(tab);
}
