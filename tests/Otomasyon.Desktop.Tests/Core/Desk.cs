using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Core.Tabs;
using Otomasyon.IntegrationTests;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>
/// The whole core as the program makes it, at a computer of the test's own: its server, its clock, its live connections, and what the window would
/// bring. It counts at every change how many tabs of the program are shown.
/// </summary>
internal sealed class Desk : IDisposable
{
    public const string Password = "GIZLI-SIFRE";

    private readonly TempFolder folder = new();
    private readonly HashSet<WorkspaceTab> watched = [];

    public Desk()
    {
        // The feeds note when they read by the real clock, and the age of that is measured with this one.
        Clock.Advance(DateTimeOffset.UtcNow - Clock.GetUtcNow());
        Core = new DesktopCore(
            new DesktopHost
            {
                DataFolder = folder.Path,
                Version = "1.2.3",
                Computer = Computer,
                Ui = Ui,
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
        Workspaces.All.CollectionChangedOn(_ => Watch());
    }

    public UiPump Ui { get; } = new();

    public FakeServer Server { get; } = new();

    public FakeComputer Computer { get; } = new();

    public ManualTimeProvider Clock { get; } = new();

    public TestLogs Logs { get; } = new();

    /// <summary>Every live connection that was made, the newest last.</summary>
    public List<FakeLine> Lines { get; } = [];

    public DesktopCore Core { get; }

    public Workspaces Workspaces => Core.Workspaces;

    /// <summary>The most tabs that were shown at a time.</summary>
    public int MostShown { get; private set; }

    public string SettingsText => string.Concat(Directory.GetFiles(folder.Path).Select(File.ReadAllText));

    public Task RunAsync(Func<Task> test) => Ui.RunAsync(async () =>
    {
        await test();
        Assert.InRange(MostShown, 0, 1);
    });

    /// <summary>Signs in and waits until the workspace has read and is connected.</summary>
    public async Task<Workspace> SignInAsync(string userName)
    {
        var result = await Workspaces.SignInAsync(userName, Password);
        Assert.Equal(SignInStatus.SignedIn, result.Status);
        Watch();
        await ConnectAsync();
        return Workspaces.Front!;
    }

    public async Task ConnectAsync()
    {
        Lines[^1].Become(LiveConnectionState.Connected);
        await IdleAsync();
    }

    public async Task SendAsync(LiveTopic topic = LiveTopic.Stock)
    {
        Lines[^1].Send(new LiveSignal(topic, [Guid.NewGuid()], [], []));
        await IdleAsync();
    }

    /// <summary>A screen asks something, and with it learns whether its session still counts.</summary>
    public async Task<bool> AskAsync(FakePage page)
    {
        using var answer = await page.Services.GetRequiredService<HttpClient>().GetAsync("api/deneme");
        await IdleAsync();
        return answer.IsSuccessStatusCode;
    }

    /// <summary>Lets everything run that waits for the UI thread, and the shared services end their reading.</summary>
    public async Task IdleAsync()
    {
        foreach (var workspace in Workspaces.All)
        {
            await workspace.Pending.Idle();
            await workspace.Notifications.Idle();
        }

        await Ui.IdleAsync();
    }

    public void Dispose()
    {
        Core.Dispose();
        Ui.Dispose();
        Logs.Dispose();
        folder.Dispose();
    }

    private void Watch()
    {
        foreach (var tabs in Workspaces.All.Select(workspace => workspace.Tabs).ToArray())
        {
            if (watched.Add(tabs.Home))
            {
                tabs.All.CollectionChangedOn(_ => Watch());
                tabs.Home.PropertyChanged += (_, _) => Count();
            }

            foreach (var tab in tabs.All.Where(watched.Add))
            {
                tab.PropertyChanged += (_, _) => Count();
            }
        }

        Count();
    }

    private void Count() => MostShown = Math.Max(MostShown, watched.Count(tab => tab.IsShown));
}
