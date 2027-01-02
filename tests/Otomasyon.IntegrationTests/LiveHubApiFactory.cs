using System.Net.WebSockets;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using System.Threading.Channels;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Api.Live;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The API with the production device flow and short live timings (issue 17): signals go out within tens of
/// milliseconds, so a test waits briefly for what it expects and a short window for what must not come.
/// </summary>
public class LiveHubApiFactory : DeviceFlowApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("Live:CoalesceMs", "20");
        builder.UseSetting("Live:MinIntervalMs", "50");
        foreach (var (key, value) in Settings)
        {
            builder.UseSetting(key, value);
        }
    }

    /// <summary>More <c>Live</c> settings for a derived factory.</summary>
    protected virtual IEnumerable<(string Key, string Value)> Settings => [];

    /// <summary>Publishes a signal the way a module does.</summary>
    internal void Publish(LiveSignal signal, LivePace pace = LivePace.Normal) => Services.GetRequiredService<ILiveSignals>().Publish(signal, pace);
}

/// <summary>A live connection that lives about two seconds (K6.4).</summary>
public sealed class ShortLivedHubApiFactory : LiveHubApiFactory
{
    protected override IEnumerable<(string Key, string Value)> Settings => [("Live:MaxConnectionHours", "0.0005")];
}

/// <summary>
/// A hub that a test can make drop every connection it takes: it finds nobody behind the session then, as when that ends between the check of
/// the request and the connection.
/// </summary>
public sealed class DroppingHubApiFactory : LiveHubApiFactory
{
    private volatile Action? dropped;

    /// <summary>Until the result is disposed the hub drops each connection, and tells of it.</summary>
    internal IDisposable DropEach(Action tell)
    {
        dropped = tell;
        return new Dropping(this);
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services =>
        {
            var real = services.Single(s => s.ServiceType == typeof(ILiveAccess)).ImplementationType!;
            services.AddScoped<ILiveAccess>(provider => new Access((ILiveAccess)ActivatorUtilities.CreateInstance(provider, real), this));
        });
    }

    private sealed class Access(ILiveAccess real, DroppingHubApiFactory factory) : ILiveAccess
    {
        public async Task<LiveIdentity?> IdentifyAsync(CancellationToken cancellationToken = default)
        {
            if (factory.dropped is not { } tell)
            {
                return await real.IdentifyAsync(cancellationToken);
            }

            tell();
            return null;
        }

        public Task<LiveAccess> ReadAsync(LiveIdentity identity, CancellationToken cancellationToken = default) => real.ReadAsync(identity, cancellationToken);
    }

    private sealed class Dropping(DroppingHubApiFactory factory) : IDisposable
    {
        public void Dispose() => factory.dropped = null;
    }
}

/// <summary>
/// One browser's connection to the live hub over the test server's WebSocket (or long polling), with the browser's
/// cookies, or one of the desktop app's with its token in the header. Collects the signals it receives; <see cref="WaitForAsync"/> waits a bounded time for a match and
/// <see cref="AssertNoneAsync"/> watches a short window for what must not arrive.
/// </summary>
internal sealed class LiveListener : IAsyncDisposable
{
    public static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    public static readonly TimeSpan Quiet = TimeSpan.FromMilliseconds(600);

    /// <summary>Longer than the test pacing (20 ms merge, 50 ms apart): whatever was published before has gone out.</summary>
    public static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(150);

    private readonly List<LiveSignal> received = [];
    private readonly List<JsonElement> raw = [];
    private readonly Lock gate = new();
    private readonly Channel<bool> arrivals = Channel.CreateUnbounded<bool>();
    private readonly TaskCompletionSource<Exception?> closed = new(TaskCreationOptions.RunContinuationsAsynchronously);

    private LiveListener(HubConnection connection)
    {
        Connection = connection;
        connection.On<JsonElement>(LiveWire.ChangedMethod, json =>
        {
            var signal = json.Deserialize(LiveJsonContext.Default.LiveSignal)!;
            lock (gate)
            {
                raw.Add(json);
                received.Add(signal);
            }

            arrivals.Writer.TryWrite(true);
        });
        connection.Closed += error =>
        {
            closed.TrySetResult(error);
            return Task.CompletedTask;
        };
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public HubConnection Connection { get; }

    /// <summary>Completes when the connection closes (the server cut it, or it was stopped).</summary>
    public Task Closed => closed.Task;

    public IReadOnlyList<LiveSignal> Received
    {
        get
        {
            lock (gate)
            {
                return [.. received];
            }
        }
    }

    public IReadOnlyList<JsonElement> Raw
    {
        get
        {
            lock (gate)
            {
                return [.. raw];
            }
        }
    }

    /// <summary>A connection that is not started yet (for tests of a refused start).</summary>
    public static LiveListener Create(OtomasyonApiFactory factory, BrowserClient browser, HttpTransportType transport = HttpTransportType.WebSockets) =>
        Create(factory, "Cookie", browser.CookieHeader, transport);

    /// <summary>As the desktop app connects: the token of its session in the header of every request of the connection.</summary>
    public static LiveListener Create(OtomasyonApiFactory factory, DesktopClient app, HttpTransportType transport = HttpTransportType.WebSockets) =>
        Create(factory, "Authorization", app.AccessToken is null ? null : $"Bearer {app.AccessToken}", transport);

    private static LiveListener Create(OtomasyonApiFactory factory, string header, string? value, HttpTransportType transport)
    {
        var server = factory.Server;
        var connection = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri("https://localhost"), LiveWire.Path), options =>
            {
                options.Transports = transport;
                options.SkipNegotiation = false;
                options.HttpMessageHandlerFactory = _ => server.CreateHandler();
                if (value is not null)
                {
                    options.Headers[header] = value;
                }

                options.WebSocketFactory = async (context, cancellationToken) =>
                {
                    var client = server.CreateWebSocketClient();
                    client.ConfigureRequest = request =>
                    {
                        if (value is not null)
                        {
                            request.Headers[header] = value;
                        }
                    };
                    WebSocket socket = await client.ConnectAsync(context.Uri, cancellationToken);
                    return socket;
                };
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.TypeInfoResolverChain.Add(new DefaultJsonTypeInfoResolver()))
            .Build();
        return new LiveListener(connection);
    }

    /// <summary>Connects and waits until the hub has registered the connection, so nothing published after it is missed.</summary>
    public static Task<LiveListener> ConnectAsync(
        OtomasyonApiFactory factory, BrowserClient browser, HttpTransportType transport = HttpTransportType.WebSockets) =>
        ConnectAsync(factory, Create(factory, browser, transport));

    public static Task<LiveListener> ConnectAsync(
        OtomasyonApiFactory factory, DesktopClient app, HttpTransportType transport = HttpTransportType.WebSockets) =>
        ConnectAsync(factory, Create(factory, app, transport));

    private static async Task<LiveListener> ConnectAsync(OtomasyonApiFactory factory, LiveListener listener)
    {
        await listener.Connection.StartAsync(Ct);
        var connections = factory.Services.GetRequiredService<LiveConnections>();
        var deadline = DateTime.UtcNow + Patience;
        while (!connections.Contains(listener.Connection.ConnectionId!))
        {
            if (listener.Closed.IsCompleted || DateTime.UtcNow > deadline)
            {
                await listener.DisposeAsync();
                throw new InvalidOperationException("The hub did not register the connection.");
            }

            await Task.Delay(20, Ct);
        }

        return listener;
    }

    /// <summary>Waits up to <see cref="Patience"/> for a signal that matches; fails the test otherwise.</summary>
    public Task<LiveSignal> WaitForAsync(Func<LiveSignal, bool> match, TimeSpan? timeout = null) => WaitForAsync(match, 0, timeout);

    /// <summary>
    /// Lets the signals of earlier steps go out first (<see cref="Settle"/>: a change merged with another document loses its
    /// document), runs the action and waits for one more matching signal than had arrived before it.
    /// </summary>
    public async Task<LiveSignal> WaitForNewAsync(Func<LiveSignal, bool> match, Func<Task> action, TimeSpan? timeout = null)
    {
        await Task.Delay(Settle, Ct);
        var before = Received.Count(match);
        await action();
        return await WaitForAsync(match, before, timeout);
    }

    private async Task<LiveSignal> WaitForAsync(Func<LiveSignal, bool> match, int skip, TimeSpan? timeout)
    {
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        cancel.CancelAfter(timeout ?? Patience);
        try
        {
            while (true)
            {
                if (Received.Where(match).Skip(skip).FirstOrDefault() is { } found)
                {
                    return found;
                }

                await arrivals.Reader.ReadAsync(cancel.Token);
            }
        }
        catch (OperationCanceledException) when (!Ct.IsCancellationRequested)
        {
            throw new Xunit.Sdk.XunitException(
                $"No matching live signal arrived; received: {string.Join(", ", Received.Select(s => $"{s.Topic}{(s.Wide ? " wide" : "")}"))}.");
        }
    }

    /// <summary>Watches <see cref="Quiet"/> (or the given window) and fails if a matching signal arrives.</summary>
    public async Task AssertNoneAsync(Func<LiveSignal, bool> match, TimeSpan? window = null)
    {
        await Task.Delay(window ?? Quiet, Ct);
        Assert.DoesNotContain(Received, s => match(s));
    }

    /// <summary>Waits up to <see cref="Patience"/> for the server to close the connection.</summary>
    public async Task AssertCutAsync(TimeSpan? timeout = null)
    {
        var done = await Task.WhenAny(Closed, Task.Delay(timeout ?? Patience, Ct));
        Assert.True(done == Closed, "The server did not cut the live connection.");
    }

    public async ValueTask DisposeAsync() => await Connection.DisposeAsync();
}
