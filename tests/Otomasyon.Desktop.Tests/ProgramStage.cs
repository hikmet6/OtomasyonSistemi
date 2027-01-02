using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.Desktop.Files;
using Otomasyon.Desktop.Shell;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tabs;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Tests.Shell;
using Otomasyon.Desktop.Tests.Update;
using Otomasyon.Desktop.Update;
using Otomasyon.Desktop.Windows;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests;

/// <summary>
/// The core with a server of the test's own, on the thread the elements are made on. No window is opened and no browser started: pages of the test's own stand in
/// the tabs. What the program would show over its own window is kept, and the test has said before what the person presses there.
/// </summary>
internal sealed class ProgramStage : IDisposable
{
    public const string Password = "GIZLI-SIFRE";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private ProgramStage()
    {
        // The feeds note when they read by the real clock, and the age of that is measured with this one.
        Clock.Advance(DateTimeOffset.UtcNow - Clock.GetUtcNow());
        Questions = new Questions(Answer);
        Core = new DesktopCore(
            new DesktopHost
            {
                DataFolder = Folder.Path,
                Version = "1.2.3",
                Computer = Computer,
                Ui = new WindowThread(Dispatcher.CurrentDispatcher),
                Clock = Clock,
                Logs = Logs,
                AddTabServices = services =>
                {
                    TabServices.Add(services, Questions, AskPlace);
                    // In place of the real one, which would open them.
                    services.AddSingleton<IOutsidePrograms>(new OutsideList(OpenedOutside));
                },
            },
            new ConnectionPool("Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)", Server),
            session =>
            {
                Lines.Add(new FakeLine(session));
                return Lines[^1];
            });
        Core.Settings.Server = FakeServer.Address;
    }

    public TempFolder Folder { get; } = new();

    public FakeServer Server { get; } = new();

    public FakeComputer Computer { get; } = new();

    public ManualTimeProvider Clock { get; } = new();

    public TestLogs Logs { get; } = new();

    /// <summary>Every live connection that was made, the newest last.</summary>
    public List<FakeLine> Lines { get; } = [];

    public DesktopCore Core { get; }

    public Workspaces Workspaces => Core.Workspaces;

    public Questions Questions { get; }

    /// <summary>What was asked in windows over the program's own: the title of each, and all it says.</summary>
    public List<string[]> Asked { get; } = [];

    /// <summary>The button the person presses in each of them; null presses none, as the cross of the window does.</summary>
    public string? Reply { get; set; }

    /// <summary>What the person does in such a window instead of pressing one button.</summary>
    public Action<Window>? InOver { get; set; }

    /// <summary>What the window of Windows that asks for the place of a file was opened with.</summary>
    public List<SaveRequest> PlacesAsked { get; } = [];

    /// <summary>The path the person chooses there; null is its cross.</summary>
    public Func<SaveRequest, string?> Place { get; set; } = _ => null;

    /// <summary>What comes of making the browser behind the tabs ready; it is there unless the test says otherwise.</summary>
    public Func<Task> Browser { get; set; } = () => Task.CompletedTask;

    /// <summary>The installed copy this program is, and the server it has its versions from. Without one it is a copy that does not update itself.</summary>
    public UpdateTrial? Trial { get; set; }

    /// <summary>The server the package was made for; none unless the test says so.</summary>
    public Uri? PackagedServer { get; set; }

    public UpdateWatch Updates => field ??= new UpdateWatch(
        Core.Settings,
        server => Trial?.Start() ?? new ProgramUpdates(server, key: null, locator: null!, Logs.CreateLogger<ProgramUpdates>()),
        StartOptions.Read(["--veri", Folder.Path]),
        new WindowThread(Dispatcher.CurrentDispatcher),
        Clock);

    /// <summary>What was opened in other programs.</summary>
    public List<string> OpenedOutside { get; } = [];

    /// <summary>What stands in each tab of the workspaces that are shown.</summary>
    public Dictionary<WorkspaceTab, StandInPage> Pages { get; } = [];

    /// <summary>Whether the person works in the main window; otherwise they are in another program.</summary>
    public bool IsInFront { get; set; }

    /// <summary>How often the main window gave its place to be kept.</summary>
    public int PlacesKept { get; private set; }

    public static Task RunAsync(Func<ProgramStage, Task> test) => LookThread.RunAsync(async () =>
    {
        using var stage = new ProgramStage();
        await test(stage);
        await stage.Workspaces.CloseAllAsync();
    });

    /// <summary>Waits for what comes by itself: an answer of the server takes its way over other threads.</summary>
    public static async Task UntilAsync(Func<bool> holds, string what)
    {
        var clock = Stopwatch.StartNew();
        while (!holds())
        {
            Assert.True(clock.Elapsed < Patience, $"Waited in vain for {what}.");
            await Task.Delay(5);
        }
    }

    /// <summary>Somebody signs in and is at work, past the sign-in of the window.</summary>
    public async Task<Workspace> SignInAsync(string userName, int tabs = 1)
    {
        var result = await Workspaces.SignInAsync(userName, Password);
        Assert.Equal(SignInStatus.SignedIn, result.Status);
        Lines[^1].Become(LiveConnectionState.Connected);
        var workspace = Workspaces.Front!;
        while (workspace.Tabs.All.Count < tabs)
        {
            workspace.Tabs.OpenEmpty();
        }

        return workspace;
    }

    /// <summary>An administrator ends the session of the person who is at work, and a screen of theirs asks for something.</summary>
    public async Task EndSessionAsync(Workspace workspace)
    {
        Server.End(Lines.Count);
        await using var page = workspace.TabServices.CreateAsyncScope();
        using var answer = await page.ServiceProvider.GetRequiredService<HttpClient>().GetAsync("api/deneme");
        await UntilAsync(() => workspace.Locked == LockReason.SessionEnded, "the end of the session");
    }

    /// <summary>A workspace as the window shows it.</summary>
    public WorkspaceView MakeView(Workspace workspace) => new(Core, workspace, "1.2.3", tab => Pages[tab] = new StandInPage(tab, workspace.TabServices));

    /// <summary>The main window, which is not opened.</summary>
    public MainWindow MakeWindow() => new(new ProgramParts
    {
        Core = Core,
        MakeView = MakeView,
        MakeBrowser = () => Browser(),
        Outside = new OutsideList(OpenedOutside),
        Folder = new DataFolder(Folder.Path),
        Version = "1.2.3",
        PackagedServer = PackagedServer,
        Updates = Updates,
        Clock = Clock,
        Log = Logs.CreateLogger<MainWindow>(),
        ShowOver = (window, _) => Answer(window),
        IsInFront = _ => IsInFront,
        SavePlace = _ => PlacesKept++,
    });

    public void Dispose()
    {
        Updates.Dispose();
        Core.Dispose();
        Logs.Dispose();
        Folder.Dispose();
    }

    private string? AskPlace(SaveRequest request)
    {
        PlacesAsked.Add(request);
        return Place(request);
    }

    private void Answer(Window window)
    {
        var seen = Seen.In(window);
        Asked.Add([window.Title, .. seen.Texts]);
        if (InOver is { } act)
        {
            act(window);
        }
        else if (Reply is { } word)
        {
            seen.Press(word);
        }
    }

    private sealed class OutsideList(List<string> opened) : IOutsidePrograms
    {
        public void Open(string address) => opened.Add(address);
    }
}
