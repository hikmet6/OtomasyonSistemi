using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Start;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Desktop.Tests.Look;
using Otomasyon.Desktop.Windows;
using Otomasyon.IntegrationTests;
using Otomasyon.Web.Ui.Live;
using TempFolder = Otomasyon.Desktop.Tests.Start.TempFolder;

namespace Otomasyon.Desktop.Tests;

/// <summary>
/// The core with a server of the test's own, on the thread the elements are made on. No window is opened: what the program would show over its own is kept, and
/// the test has said before what the person presses there.
/// </summary>
internal sealed class ProgramStage : IDisposable
{
    public const string Password = "GIZLI-SIFRE";

    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    private readonly TempFolder folder = new();

    private ProgramStage()
    {
        // The feeds note when they read by the real clock, and the age of that is measured with this one.
        Clock.Advance(DateTimeOffset.UtcNow - Clock.GetUtcNow());
        Core = new DesktopCore(
            new DesktopHost
            {
                DataFolder = folder.Path,
                Version = "1.2.3",
                Computer = Computer,
                Ui = new WindowThread(Dispatcher.CurrentDispatcher),
                Clock = Clock,
                Logs = Logs,
                AddTabServices = FakeWindow.AddTabServices,
            },
            new ConnectionPool("Otomasyon-Masaustu/1.2.3 (Windows 10.0.19045; MAGAZA-PC)", Server),
            session =>
            {
                Lines.Add(new FakeLine(session));
                return Lines[^1];
            });
        Core.Settings.Server = FakeServer.Address;
        Questions = new Questions(Answer);
    }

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

    public void Dispose()
    {
        Core.Dispose();
        Logs.Dispose();
        folder.Dispose();
    }

    private void Answer(Window window)
    {
        var seen = Seen.In(window);
        Asked.Add([window.Title, .. seen.Texts]);
        if (Reply is { } word)
        {
            seen.Press(word);
        }
    }
}
