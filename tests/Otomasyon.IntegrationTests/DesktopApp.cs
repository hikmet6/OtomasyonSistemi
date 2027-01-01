using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Api.Live;
using Otomasyon.Desktop.Core;
using Otomasyon.Desktop.Core.People;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Desktop.Tests.Core;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// One installed desktop app: its core as the program makes it, over the test server instead of the program's sockets, and pages without a web view.
/// A test runs on the thread the program would have for its window; the clock stands unless the test moves it.
/// </summary>
internal sealed class DesktopApp : IDisposable
{
    private readonly OtomasyonApiFactory factory;
    private readonly TempFolder folder = new();
    private readonly TestLogs logs = new();
    private readonly UiPump ui = new();
    private readonly DesktopCore core;

    /// <param name="computer">That of another app, for the same one started again.</param>
    public DesktopApp(OtomasyonApiFactory factory, FakeComputer? computer = null)
    {
        this.factory = factory;
        Computer = computer ?? new FakeComputer();
        Way = new WayToServer(factory.Server.CreateHandler());
        core = new DesktopCore(
            new DesktopHost
            {
                DataFolder = folder.Path,
                Version = "1.2.3",
                Computer = Computer,
                Ui = ui,
                Clock = Clock,
                Logs = logs,
                AddTabServices = FakeWindow.AddTabServices,
            },
            new ConnectionPool(DesktopClient.Agent, Way),
            Connect);
        core.Settings.Server = new Uri("https://localhost/");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public FakeComputer Computer { get; }

    public WayToServer Way { get; }

    public ManualTimeProvider Clock { get; } = new();

    public Workspaces Workspaces => core.Workspaces;

    public DesktopSignIn SignIn => core.SignIn;

    public Task RunAsync(Func<Task> test) => ui.RunAsync(test);

    /// <summary>A sign-in that succeeds, at a computer the server knows; the workspace is read and connected when it ends.</summary>
    public async Task<Workspace> SignInAsync(string userName, string password = TestUsers.Password)
    {
        var result = await Workspaces.SignInAsync(userName, password);
        Assert.Equal((SignInStatus.SignedIn, null), (result.Status, result.Text));
        var workspace = Workspaces.Front!;
        // The hub has it a moment after the app is connected, and what is published before that is not for it.
        await UntilAsync(() => workspace.Live.State == LiveConnectionState.Connected && ConnectionsOf(workspace.User.Id) > 0);
        await IdleAsync();
        return workspace;
    }

    /// <summary>The first sign-in at this computer, which an administrator approves for everybody before it succeeds.</summary>
    public async Task<Workspace> SignInNewAsync(BrowserClient admin, string userName)
    {
        var waiting = await Workspaces.SignInAsync(userName, TestUsers.Password);
        Assert.Equal(SignInStatus.Refused, waiting.Status);
        await LiveDevices.ApproveAsync(admin, (await DesktopDevices.OfAsync(admin, userName)).Id, Channels.DesktopApp);
        return await SignInAsync(userName);
    }

    public static FakePage Open(Workspace workspace, string address) => FakePage.Load(workspace.Tabs.OpenNew(address)!, workspace.TabServices);

    /// <summary>A screen asks the server, as its clients do.</summary>
    public static async Task<HttpStatusCode> AskAsync(FakePage page, string path)
    {
        using var answer = await page.Services.GetRequiredService<HttpClient>().GetAsync(path, Ct);
        return answer.StatusCode;
    }

    public static async Task<T> ReadAsync<T>(FakePage page, string path) =>
        (await page.Services.GetRequiredService<HttpClient>().GetFromJsonAsync<T>(path, Ct))!;

    /// <summary>How many live connections the server has of a person.</summary>
    public int ConnectionsOf(Guid userId) => Connections(userId).Count();

    /// <summary>The session in whose name the person's one live connection is open.</summary>
    public Guid SessionOf(Guid userId) => Connections(userId).Single().DesktopSessionId!.Value;

    /// <summary>Whether the server still has the session.</summary>
    public async Task<bool> HasAsync(Guid session) =>
        await DesktopDevices.SqlAsync(factory, $"SELECT COUNT(*) FROM [identity].[DesktopSessions] WHERE [Id] = '{session}'") == 1;

    /// <summary>Waits for what comes from the server in its own time.</summary>
    public Task UntilAsync(Func<bool> condition) => UntilAsync(() => Task.FromResult(condition()));

    public async Task UntilAsync(Func<Task<bool>> condition)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (!await condition())
        {
            Assert.True(DateTime.UtcNow < deadline, "What was waited for did not come.");
            await Task.Delay(10, Ct);
        }
    }

    /// <summary>Lets everything run that waits for the window's thread, and the shared services end their reading.</summary>
    public async Task IdleAsync()
    {
        foreach (var workspace in Workspaces.All)
        {
            await workspace.Pending.Idle();
            await workspace.Notifications.Idle();
        }

        await ui.IdleAsync();
    }

    public void Dispose()
    {
        // The next test of the class shares the server, and is to find nothing of this one there.
        ui.RunAsync(Workspaces.CloseAllAsync).GetAwaiter().GetResult();
        core.Dispose();
        ui.Dispose();
        logs.Dispose();
        folder.Dispose();
    }

    private IEnumerable<LiveIdentity> Connections(Guid userId) =>
        factory.Services.GetRequiredService<LiveConnections>().All.Select(connection => connection.Identity).Where(identity => identity.UserId == userId);

    /// <summary>As the program connects; the test server alone has no sockets, so what the client would put on one is handed to it here.</summary>
    private SignalRLiveTransport Connect(DesktopSession session) => new(new Uri(session.Server, LiveWire.Path), options =>
    {
        session.Identify(options);
        options.WebSocketFactory = async (context, cancellationToken) =>
        {
            var token = await context.Options.AccessTokenProvider!();
            var client = factory.Server.CreateWebSocketClient();
            client.ConfigureRequest = request =>
            {
                foreach (var (name, value) in context.Options.Headers)
                {
                    request.Headers[name] = value;
                }

                request.Headers.Authorization = $"Bearer {token}";
            };
            return await client.ConnectAsync(context.Uri, cancellationToken);
        };
    });
}

/// <summary>The way to the test server, on which a request can be held up.</summary>
internal sealed class WayToServer(HttpMessageHandler server) : DelegatingHandler(server)
{
    private readonly ConcurrentDictionary<string, Task> held = [];

    /// <summary>Holds the next request to this path until the returned source is completed; only then the server gets it.</summary>
    public TaskCompletionSource Hold(string path)
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        held[path] = release.Task;
        return release;
    }

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (held.TryRemove(request.RequestUri!.AbsolutePath, out var release))
        {
            await release.WaitAsync(cancellationToken);
        }

        return await base.SendAsync(request, cancellationToken);
    }
}
