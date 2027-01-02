using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Look;
using Otomasyon.Desktop.Settings;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.SignIn;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop;

/// <summary>
/// The window of the program: the workspace of the person at work, and when nobody is, the one screen that leads on from there. What is shown follows from the
/// core alone (<see cref="Follow"/>). How it is left stands in MainWindow.Leaving.cs, and what comes of new versions in
/// MainWindow.Updates.cs.
/// </summary>
internal sealed partial class MainWindow : Window
{
    private readonly ProgramParts parts;
    private readonly Questions questions;
    private readonly Dictionary<Workspace, WorkspaceView> views = [];

    /// <summary>Our windows over this one, the newest last.</summary>
    private readonly List<Window> over = [];

    private Screen screen;

    /// <summary>The server that screen was made for: what somebody typed there for one is not for another.</summary>
    private Uri? screenServer;
    private Workspace? shown;
    private Problem? browserProblem;
    private bool isAddressWanted;

    /// <summary>The keyboard was not ours when something new was shown; it goes there when the window is used again.</summary>
    private bool owesKeyboard = true;

    public MainWindow(ProgramParts parts)
    {
        this.parts = parts;
        questions = new Questions(ShowOver);
        InitializeComponent();
        ((INotifyCollectionChanged)Workspaces.All).CollectionChanged += (_, _) => Follow();
        Workspaces.PropertyChanged += OnCoreChanged;
        parts.Updates.Changed += FollowUpdates;
        Follow();
    }

    /// <summary>What stands in the window while no workspace does.</summary>
    private enum Screen
    {
        None,
        SignIn,
        Address,
        BrowserProblem,
        Closing,
    }

    private Workspaces Workspaces => parts.Core.Workspaces;

    private ServerForm? AddressForm => (Place.Child as Card)?.Content as ServerForm;

    /// <summary>Early, while the person types the password: the browser takes a second or two, and what is missing is said before somebody is at work.</summary>
    public async void MakeBrowserReady()
    {
        var before = browserProblem;
        Place.IsEnabled = before is null;
        try
        {
            await parts.MakeBrowser();
            browserProblem = null;
        }
        catch (Exception exception)
        {
            parts.Log.LogError(exception, "The browser behind the tabs cannot be used");
            browserProblem = Problem.Of((exception as WebStartException)?.Problem ?? TabProblem.NotStarted, parts.Folder.WebView);
        }

        Place.IsEnabled = true;
        if (before is not null && browserProblem == before)
        {
            (Place.Child as ProblemCard)?.SayStill();
            TakeKeyboard();
            return;
        }

        if (screen == Screen.BrowserProblem)
        {
            screen = Screen.None; // Another one is wrong now.
        }

        Follow();
    }

    /// <summary>An error that nobody caught: the program goes on, and the person is told where they look just now.</summary>
    public void SayError() => SayInFront(ProgramTexts.SomethingWentWrong);

    /// <summary>The computer woke up, or its network is there again.</summary>
    public void BackAgain() => (Place.Child as SignInView)?.BackAgain();

    /// <summary>The program was started a second time.</summary>
    /// <returns>False when this one is on its way out.</returns>
    public bool ComeToFront()
    {
        if (ending is not null)
        {
            return false;
        }

        InFront.Bring(this);
        return true;
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        TitleBar.Paint(this, ColourOf("NavyBrush"), ColourOf("WhiteBrush"));
    }

    protected override void OnActivated(EventArgs e)
    {
        base.OnActivated(e);
        if (owesKeyboard)
        {
            PassKeyboard();
        }
    }

    private Color ColourOf(string brush) => ((SolidColorBrush)FindResource(brush)).Color;

    private void OnCoreChanged(object? sender, PropertyChangedEventArgs e)
    {
        // Only the one at work can become locked; what is locked already does not say so again.
        if (sender is Workspace { Locked: not null } && e.PropertyName == nameof(Workspace.Locked))
        {
            EndAsking();
        }

        Follow();
    }

    /// <summary>Shows what the core says now. Called after every change, also in the middle of one: a workspace that is gone may still be the one in front.</summary>
    private void Follow()
    {
        RestartByItself();
        foreach (var (workspace, view) in views.Where(pair => !Workspaces.All.Contains(pair.Key)).ToList())
        {
            views.Remove(workspace);
            workspace.PropertyChanged -= OnCoreChanged;
            view.Visibility = Visibility.Collapsed;
            closingViews.RemoveAll(task => task.IsCompleted);
            closingViews.Add(CloseAsync(view));
        }

        foreach (var workspace in Workspaces.All.Where(workspace => !views.ContainsKey(workspace)).ToList())
        {
            var view = parts.MakeView(workspace);
            view.Visibility = Visibility.Collapsed;
            view.SettingsRequested += OpenSettings;
            OfferUpdates(view);
            CheckAfterCuts(workspace);
            views.Add(workspace, view);
            Views.Children.Add(view);
            workspace.PropertyChanged += OnCoreChanged;
        }

        var open = Workspaces.Front is { Locked: null } front && views.ContainsKey(front) ? front : null;
        var next = ending is not null ? Screen.Closing
            : browserProblem is not null ? Screen.BrowserProblem
            : isAddressWanted || parts.Core.Settings.Server is null ? Screen.Address
            : open is null ? Screen.SignIn
            : Screen.None;
        open = next == Screen.None ? open : null;
        var server = parts.Core.Settings.Server;
        if (next == screen && open == shown && server == screenServer)
        {
            return;
        }

        if (shown is not null && shown != open)
        {
            CloseOver();
        }

        shown = open;
        foreach (var (workspace, view) in views)
        {
            view.Visibility = workspace == open ? Visibility.Visible : Visibility.Collapsed;
        }

        if (next != screen || server != screenServer)
        {
            (screen, screenServer) = (next, server);
            AddressForm?.Leave();
            (Place.Child as SignInView)?.Leave();
            Place.Child = Make(next);
            Place.Visibility = Place.Child is null ? Visibility.Collapsed : Visibility.Visible;
        }

        TakeKeyboard();
    }

    /// <summary>At once, or when the person comes back from another program, whose keyboard is not ours to take.</summary>
    private void TakeKeyboard()
    {
        if (IsActive)
        {
            PassKeyboard();
        }
        else
        {
            owesKeyboard = true;
        }
    }

    private FrameworkElement? Make(Screen which) => which switch
    {
        Screen.SignIn => MakeSignIn(),
        Screen.Address => MakeAddress(),
        Screen.BrowserProblem => MakeProblem(browserProblem!),
        Screen.Closing when isRestarting => new Card { Title = UpdateTexts.Restarting, Text = UpdateTexts.RestartingText },
        Screen.Closing => new Card { Title = ProgramTexts.Closing, Text = ProgramTexts.ClosingText },
        _ => null,
    };

    private SignInView MakeSignIn()
    {
        var view = new SignInView(parts.Core, questions, parts.Clock, parts.PackagedServer);
        view.SettingsWanted += OpenSettings;
        view.AddressWanted += () =>
        {
            isAddressWanted = true;
            Follow();
        };
        view.SaidAfterwards += SayInFront;
        OfferUpdates(view);
        return view;
    }

    private Card MakeAddress()
    {
        var current = parts.Core.Settings.Server;
        var form = new ServerForm(parts.Core.ServerCheck, current, canCancel: current is not null);
        form.Cancelled += () =>
        {
            isAddressWanted = false;
            Follow();
        };
        form.Found += UseServer;
        return new Card { Title = ProgramTexts.ServerAddress, Text = ProgramTexts.ServerText, Content = form };
    }

    private ProblemCard MakeProblem(Problem problem)
    {
        var card = new ProblemCard(problem);
        card.Again += MakeBrowserReady;
        card.RuntimeWanted += () => parts.Outside.Open(ProblemCard.RuntimePage);
        card.CloseWanted += Close;
        return card;
    }

    /// <summary>In the status line of the person at work, or on the screen that is there instead.</summary>
    private void SayInFront(string text)
    {
        if (shown is not null)
        {
            shown.TabServices.GetRequiredService<StatusLine>().Say(text, warning: true);
        }
        else if (Place.Child is SignInView view)
        {
            view.Say(text);
        }
        else
        {
            AddressForm?.Say(text);
        }
    }

    private async void OpenSettings()
    {
        var (before, wasScreen) = (shown, screen);
        // Out of the event it is asked in: a web view does not bear a window that waits inside one of its own.
        await Dispatcher.Yield();
        if (over.Count > 0 || (shown, screen) != (before, wasScreen))
        {
            return; // Opened already, or the person who wanted it is not at work any more.
        }

        var window = new SettingsWindow(parts.Core, questions, parts.Version, parts.Updates, () => parts.Outside.Open(parts.Folder.Log));
        ShowOver(window);
        (Place.Child as SignInView)?.PeopleChanged();
        if (window.NewServer is { } address)
        {
            UseServer(address);
        }
    }

    private void ShowOver(Window window)
    {
        var below = over.LastOrDefault() ?? this;
        over.Add(window);
        try
        {
            parts.ShowOver(window, below);
        }
        finally
        {
            over.Remove(window);
            RestartByItself();
        }
    }

    /// <summary>Nothing of a person stays on the screen when they are not at work any more, neither ours nor what their workspace has opened.</summary>
    private void CloseOver()
    {
        foreach (var window in over.Concat(OwnedWindows.Cast<Window>()).Distinct().Reverse().ToList())
        {
            window.Close();
        }
    }

    private void PassKeyboard()
    {
        owesKeyboard = false;
        // What came just now is not laid out yet and cannot take the keyboard before.
        UpdateLayout();
        if (shown is not null)
        {
            views[shown].TakeFocus();
            return;
        }

        switch (Place.Child)
        {
            case SignInView signIn:
                signIn.TakeFocus();
                break;
            case ProblemCard problem:
                problem.TakeFocus();
                break;
            default:
                AddressForm?.TakeFocus();
                break;
        }
    }
}
