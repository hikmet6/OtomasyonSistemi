using System.Net;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Client;

/// <summary>
/// The browser's live connection (issue 17, K10): SignalR to <c>/api/live</c> over WebSockets or long polling, with the
/// same cookies and the same session handling as every API call (<see cref="SessionExpiryHandler"/>: a 401 signs out, a
/// 403 asks the profile endpoint). It retries for ever (0, 2, 5, 10, 30 s, then every 30 s; a server restart can take
/// minutes) until the server refuses the session: then it stops until the next sign-in. Back in the foreground
/// (<c>wwwroot/js/live.js</c>) it reconnects at once if it is down; the screens read again when it is connected again, not
/// before (a read made while the hub was still down could miss what came in meanwhile; review 17 platform I-4).
/// </summary>
internal sealed class SignalRLiveTransport(IServiceProvider services, NavigationManager navigation, IJSRuntime js) : ILiveTransport, IAsyncDisposable
{
    /// <summary>Hidden longer than this, the app reads again when it comes back even if the connection looks up.</summary>
    private static readonly TimeSpan HiddenLong = TimeSpan.FromSeconds(30);

    private HubConnection? connection;
    private CancellationTokenSource? running;
    private CancellationTokenSource? wake;
    private IJSObjectReference? module;
    private DotNetObjectReference<Visibility>? visibility;
    private bool refused;
    private HubConnection? starting;

    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    /// <summary>Never raised: coming back always goes through a reconnect, whose <see cref="StateChanged"/> refreshes.</summary>
    public event Action? Resumed
    {
        add { }
        remove { }
    }

    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    public async Task StartAsync()
    {
        if (connection is not null)
        {
            return;
        }

        refused = false;
        running = new CancellationTokenSource();
        connection = Build();
        _ = KeepStartedAsync(connection, running.Token);
        await WatchAsync();
    }

    public async Task StopAsync()
    {
        var stopping = connection;
        connection = null;
        running?.Cancel();
        running?.Dispose();
        running = null;
        Become(LiveConnectionState.Disconnected);
        await UnwatchAsync();
        if (stopping is not null)
        {
            try
            {
                await stopping.DisposeAsync();
            }
            catch (Exception)
            {
                // Already gone.
            }
        }
    }

    public async ValueTask DisposeAsync()
    {
        await StopAsync();
        if (module is not null)
        {
            try
            {
                await module.DisposeAsync();
            }
            catch (JSDisconnectedException)
            {
                // Nothing left to release.
            }
        }
    }

    private HubConnection Build()
    {
        var built = new HubConnectionBuilder()
            .WithUrl(new Uri(new Uri(navigation.BaseUri), LiveWire.Path.TrimStart('/')), options =>
            {
                options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling;
                options.HttpMessageHandlerFactory = inner => new SessionExpiryHandler(services) { InnerHandler = inner };
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, LiveJsonContext.Default))
            .Build();
        built.On<LiveSignal>(LiveWire.ChangedMethod, signal => Received?.Invoke(signal));
        built.Closed += error =>
        {
            // Lost (or closed to reconnect after a long time hidden): start again with the same delays, unless refused.
            if (ReferenceEquals(built, connection) && running is { } run && !refused)
            {
                Become(LiveConnectionState.Reconnecting);
                _ = KeepStartedAsync(built, run.Token);
            }
            else
            {
                Changed(built, LiveConnectionState.Disconnected);
            }

            return Task.CompletedTask;
        };
        return built;
    }

    private async Task KeepStartedAsync(HubConnection hub, CancellationToken stop)
    {
        if (ReferenceEquals(starting, hub))
        {
            return;
        }

        starting = hub;
        try
        {
            await StartUntilUpAsync(hub, stop);
        }
        finally
        {
            if (ReferenceEquals(starting, hub))
            {
                starting = null;
            }
        }
    }

    private async Task StartUntilUpAsync(HubConnection hub, CancellationToken stop)
    {
        for (var attempt = 0; !stop.IsCancellationRequested && ReferenceEquals(hub, connection); attempt++)
        {
            Become(attempt == 0 && State == LiveConnectionState.Disconnected ? LiveConnectionState.Connecting : LiveConnectionState.Reconnecting);
            try
            {
                await hub.StartAsync(stop);
                Changed(hub, LiveConnectionState.Connected);
                return;
            }
            catch (HttpRequestException exception) when (IsRefusal(exception))
            {
                refused = true;
                Changed(hub, LiveConnectionState.Disconnected);
                return;
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                return;
            }
            catch (Exception)
            {
                // The server is down or restarting: wait and try again.
            }

            await WaitAsync(RetryDelay(attempt + 1), stop);
        }
    }

    /// <summary>Waits out the delay, or less when the app comes back to the foreground.</summary>
    private async Task WaitAsync(TimeSpan delay, CancellationToken stop)
    {
        using var woken = CancellationTokenSource.CreateLinkedTokenSource(stop);
        wake = woken;
        try
        {
            await Task.Delay(delay, woken.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped, or woken to try at once.
        }
        finally
        {
            wake = null;
        }
    }

    /// <summary>
    /// Back in the foreground: a connection that is down tries at once; one that looks up after a long time hidden may be
    /// dead without knowing it (a phone drops it in the background), so it is closed and started again. Either way the
    /// screens read again once it is connected (<see cref="LiveUpdates"/> refreshes on every reconnect).
    /// </summary>
    private async Task OnVisibleAsync(double hiddenMilliseconds)
    {
        if (connection is not { } hub || refused)
        {
            return;
        }

        if (State != LiveConnectionState.Connected)
        {
            wake?.Cancel();
        }
        else if (TimeSpan.FromMilliseconds(hiddenMilliseconds) > HiddenLong)
        {
            try
            {
                // Closed starts it again.
                await hub.StopAsync();
            }
            catch (Exception)
            {
                // Closed already.
            }
        }
    }

    private async Task WatchAsync()
    {
        try
        {
            module ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/live.js");
            visibility ??= DotNetObjectReference.Create(new Visibility(this));
            await module.InvokeVoidAsync("watch", visibility);
        }
        catch (JSException)
        {
            // Without the page's visibility the app still reconnects on its own schedule.
        }
    }

    private async Task UnwatchAsync()
    {
        // Let go of the callback before the await: a Start right after this Stop makes a new one, which this must not
        // dispose (review 17 platform M-2).
        var watched = visibility;
        visibility = null;
        if (module is not null)
        {
            try
            {
                await module.InvokeVoidAsync("unwatch");
            }
            catch (Exception exception) when (exception is JSException or JSDisconnectedException)
            {
                // The page is gone.
            }
        }

        watched?.Dispose();
    }

    private void Changed(HubConnection hub, LiveConnectionState state)
    {
        if (ReferenceEquals(hub, connection))
        {
            Become(state);
        }
    }

    private void Become(LiveConnectionState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        StateChanged?.Invoke();
    }

    private static bool IsRefusal(HttpRequestException exception) =>
        exception.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden;

    /// <summary>The wait before each try: 0 (at once), 2, 5, 10, 30 seconds, then every 30 seconds for ever.</summary>
    internal static TimeSpan RetryDelay(long attempt) => attempt switch
    {
        0 => TimeSpan.Zero,
        1 => TimeSpan.FromSeconds(2),
        2 => TimeSpan.FromSeconds(5),
        3 => TimeSpan.FromSeconds(10),
        _ => TimeSpan.FromSeconds(30),
    };

    /// <summary>The page's visibility callback (<c>live.js</c>).</summary>
    private sealed class Visibility(SignalRLiveTransport owner)
    {
        [JSInvokable("OnVisible")]
        public Task OnVisibleAsync(double hiddenMilliseconds) => owner.OnVisibleAsync(hiddenMilliseconds);
    }
}
