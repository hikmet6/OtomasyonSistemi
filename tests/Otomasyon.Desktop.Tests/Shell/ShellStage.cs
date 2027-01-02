using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Windows;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Shell;

/// <summary>
/// Workspaces in their views, without a window: what is in them is built, laid out and asked on the thread of the look. The core is the real one, over the
/// test's own server, clock and live connection; only the pages are stood in for.
/// </summary>
internal sealed class ShellStage : IDisposable
{
    public const string Version = "1.2.3";

    private readonly TempFolder folder = new();
    private readonly TestLogs logs = new();
    private readonly Dictionary<WorkspaceTab, StandInPage> pages = [];
    private readonly List<UIElement> shown = [];
    private IInputElement? asked;

    private ShellStage()
    {
        // The feeds note when they read by the real clock, and the age of that is measured with this one.
        Clock.Advance(DateTimeOffset.UtcNow - Clock.GetUtcNow());
        Core = new DesktopCore(
            new DesktopHost
            {
                DataFolder = folder.Path,
                Version = Version,
                Computer = new FakeComputer(),
                Ui = new Thread(Dispatcher.CurrentDispatcher),
                Clock = Clock,
                Logs = logs,
                AddTabServices = services =>
                {
                    FakeWindow.AddTabServices(services);
                    services.AddTabViews().AddSingleton<StatusLine>();
                    services.AddSingleton(new Questions(_ => { })).AddSingleton<Func<SaveRequest, string?>>(request =>
                    {
                        PlacesAsked.Add(request);
                        return null;
                    }).AddSingleton<IFileDownloader, FileHandover>();
                },
            },
            new ConnectionPool("Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)", Server),
            session => Line = new FakeLine(session));
        Core.Settings.Server = FakeServer.Address;
    }

    public FakeServer Server { get; } = new();

    public ManualTimeProvider Clock { get; } = new();

    public DesktopCore Core { get; }

    /// <summary>The live connection that was made last.</summary>
    public FakeLine Line { get; private set; } = null!;

    /// <summary>The files somebody was asked a place for. They gave none.</summary>
    public List<SaveRequest> PlacesAsked { get; } = [];

    /// <summary>What happens to a page as it is made, before anybody listens to it.</summary>
    public Action<StandInPage>? Made { get; set; }

    /// <summary>Runs a test on the thread of the look. What it awaits lets the other tests there have their turn.</summary>
    public static Task RunAsync(Func<ShellStage, Task> test) => LookThread.RunAsync(async () =>
    {
        using var stage = new ShellStage();
        await test(stage);
    });

    /// <summary>Signs somebody in and shows their workspace, connected and with everything read that it reads at first.</summary>
    public async Task<WorkspaceView> OpenAsync(string userName = "ayse")
    {
        var view = Show(await SignInAsync(userName));
        await SettleAsync();
        return view;
    }

    public async Task<Workspace> SignInAsync(string userName)
    {
        Assert.Equal(SignInStatus.SignedIn, (await Core.Workspaces.SignInAsync(userName, Desk.Password)).Status);
        Line.Become(LiveConnectionState.Connected);
        return Core.Workspaces.Front!;
    }

    /// <summary>The view of a workspace as it stands in a window of this size.</summary>
    public WorkspaceView Show(Workspace workspace, double width = 1366, double height = 736) =>
        Show(new WorkspaceView(Core, workspace, Version, tab => Make(tab, workspace)), width, height);

    public WorkspaceView Show(WorkspaceView view, double width = 1366, double height = 736)
    {
        var ground = new ContentControl { Resources = Themed.Theme, Style = (Style)Themed.Theme["Ground"], Content = view };
        ground.AddHandler(Keyboard.PreviewGotKeyboardFocusEvent, new KeyboardFocusChangedEventHandler((_, e) => asked = e.NewFocus));
        _ = new NoWindow { RootVisual = ground };
        Themed.Lay(ground, new Size(width, height));
        shown.Add(ground);
        return view;
    }

    public StandInPage PageOf(WorkspaceTab tab) => pages[tab];

    /// <summary>The browser for real tabs, which is never started: where its folder would be there is a file. So they have no web view, and need no window.</summary>
    public WebEnvironment MakeNoBrowser()
    {
        var taken = folder.Of("tarayici");
        System.IO.File.WriteAllText(taken, "");
        return new WebEnvironment(taken, logs.CreateLogger<WebEnvironment>());
    }

    /// <summary>Who wanted the keyboard last, and nobody any more once this was asked. Without a window WPF gives it to none, but it says each time who is to have it.</summary>
    public IInputElement? Asked()
    {
        var last = asked;
        asked = null;
        return last;
    }

    /// <summary>What was begun comes to its end: what is being read, and then what waits for the thread.</summary>
    public async Task SettleAsync()
    {
        foreach (var workspace in Core.Workspaces.All.Where(workspace => workspace.Locked is null))
        {
            // Begins nothing a second time: whoever asks shares the start that is on its way.
            await workspace.Shell.StartAsync(workspace.User.ToPrincipal());
            await workspace.Pending.Idle();
            await workspace.Notifications.Idle();
        }

        Settle();
    }

    /// <summary>What waits for the thread has had its turn, and everything that is new stands in its place.</summary>
    public void Settle()
    {
        LookThread.DoEvents();
        shown.ForEach(ground => ground.UpdateLayout());
    }

    public void Dispose()
    {
        Core.Dispose();
        logs.Dispose();
        folder.Dispose();
    }

    private StandInPage Make(WorkspaceTab tab, Workspace workspace)
    {
        var page = pages[tab] = new StandInPage(tab, workspace.TabServices);
        Made?.Invoke(page);
        return page;
    }

    private sealed class Thread(Dispatcher dispatcher) : IUiThread
    {
        public bool IsCurrent => dispatcher.CheckAccess();

        public void Post(Action action) => dispatcher.BeginInvoke(action);
    }
}
