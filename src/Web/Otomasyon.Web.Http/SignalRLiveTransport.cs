using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.AspNetCore.Http.Connections.Client;
using Microsoft.AspNetCore.SignalR.Client;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Http;

/// <summary>
/// The live connection of both hosts (issue 17, K10): SignalR to <c>/api/live</c> over WebSockets or long polling, with the
/// host's identity (<paramref name="configureHttp"/>, which also brings the same session handling as every API call,
/// <see cref="SessionExpiryHandler"/>: a 401 signs out, a 403 asks the profile endpoint). <paramref name="hubAddress"/> is the
/// API's address with <see cref="LiveWire.Path"/>. It retries for ever (0, 2, 5, 10, 30 s, then every 30 s; a server restart can take
/// minutes) until the server refuses the session: then it stops until the next sign-in. Back in the foreground
/// (<see cref="BackInForegroundAsync"/>) these waits begin anew, so it reconnects at once if it is down; the screens read again when it is
/// connected again, not before (a read made while the hub was still down could miss what came in meanwhile; review 17 platform I-4).
/// They begin anew too when a connection is lost that had stood for a while (<see cref="Stood"/>). One lost sooner counts as a failed try:
/// a hub that takes each connection and drops it again would otherwise be asked without a pause.
/// <para>
/// A connection that was stopped has no say any more, and the host can ask for each whether it is still in use (the second argument of
/// <paramref name="configureHttp"/>): its closing may be answered when the next person is signed in.
/// </para>
/// <para>
/// It can be called from any thread and raises its events on whatever thread it is on: the browser has only one, and a host with a
/// UI thread takes them there itself (<see cref="ILiveTransport"/>).
/// </para>
/// </summary>
public sealed class SignalRLiveTransport(Uri hubAddress, Action<HttpConnectionOptions, Func<bool>> configureHttp, TimeProvider? clock = null)
    : ILiveConnection, IAsyncDisposable
{
    /// <summary>Hidden longer than this, the app reads again when it comes back even if the connection looks up.</summary>
    private static readonly TimeSpan HiddenLong = TimeSpan.FromSeconds(30);

    /// <summary>A connection lost sooner than this counts as a failed try.</summary>
    private static readonly TimeSpan Stood = TimeSpan.FromSeconds(5);

    private readonly TimeProvider clock = clock ?? TimeProvider.System;

    /// <summary>Guards the fields below and <see cref="State"/>; never held while an event is raised or a wait is cancelled.</summary>
    private readonly Lock gate = new();

    private HubConnection? connection;
    private CancellationTokenSource? running;

    /// <summary>Ends the wait there is. It is set together with a <see cref="State"/> that is not Connected (<see cref="NextTryAsync"/>).</summary>
    private CancellationTokenSource? wake;

    /// <summary>The tries since the waits last began anew; they say how long the next one waits (<see cref="RetryDelay"/>).</summary>
    private int tries;

    /// <summary>Since when the connection stands, as the wire has it (<see cref="State"/> may hear of it later); null until the try under way has succeeded.</summary>
    private long? stoodSince;

    private bool refused;
    private HubConnection? starting;
    private bool lostWhileStarting;

    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    /// <summary>Never raised: coming back always goes through a reconnect, whose <see cref="StateChanged"/> refreshes.</summary>
    public event Action? Resumed
    {
        add { }
        remove { }
    }

    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    public Task StartAsync()
    {
        HubConnection hub;
        CancellationToken stop;
        lock (gate)
        {
            if (connection is not null)
            {
                return Task.CompletedTask;
            }

            refused = false;
            tries = 0;
            connection = hub = Build();
            running = new CancellationTokenSource();
            stop = running.Token;
        }

        _ = KeepStartedAsync(hub, stop);
        return Task.CompletedTask;
    }

    public async Task StopAsync()
    {
        HubConnection? stopping;
        CancellationTokenSource? ended;
        bool changed;
        lock (gate)
        {
            stopping = connection;
            connection = null;
            ended = running;
            running = null;
            wake = null;
            changed = State != LiveConnectionState.Disconnected;
            State = LiveConnectionState.Disconnected;
        }

        ended?.Cancel();
        ended?.Dispose();
        if (changed)
        {
            StateChanged?.Invoke();
        }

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

    public async ValueTask DisposeAsync() => await StopAsync();

    /// <summary>
    /// Back in the foreground after this long hidden: a connection that is down tries as after a fresh loss, at once and then again and
    /// again (the network of a phone may come back after the phone); a try under way is left to finish first. One that looks up after a
    /// long time hidden may be dead without knowing it (a phone drops it in the background), so it is closed and started again.
    /// Either way the screens read again once it is connected (<see cref="LiveUpdates"/> refreshes on every reconnect).
    /// </summary>
    public async Task BackInForegroundAsync(TimeSpan hidden)
    {
        CancellationTokenSource? waiting = null;
        HubConnection? doubtful = null;
        lock (gate)
        {
            if (connection is null || refused)
            {
                return;
            }

            tries = 0;
            if (State != LiveConnectionState.Connected)
            {
                waiting = wake;
            }
            else if (hidden > HiddenLong)
            {
                doubtful = connection;
            }
        }

        try
        {
            waiting?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The wait was over by itself.
        }

        if (doubtful is not null)
        {
            try
            {
                // Closed starts it again.
                await doubtful.StopAsync();
            }
            catch (Exception)
            {
                // Closed already.
            }
        }
    }

    private HubConnection Build()
    {
        HubConnection? built = null;
        built = new HubConnectionBuilder()
            .WithUrl(hubAddress, options =>
            {
                options.Transports = HttpTransportType.WebSockets | HttpTransportType.LongPolling;
                configureHttp(options, () => IsInUse(built));
            })
            .AddJsonProtocol(options => options.PayloadSerializerOptions.TypeInfoResolverChain.Insert(0, LiveJsonContext.Default))
            .Build();
        built.On<LiveSignal>(LiveWire.ChangedMethod, signal => Received?.Invoke(signal));
        built.Closed += error =>
        {
            // Lost (or closed to reconnect after a long time hidden, when the waits have begun anew already): start again, unless refused.
            CancellationToken? again = null;
            lock (gate)
            {
                if (ReferenceEquals(built, connection) && running is { } run && !refused)
                {
                    again = run.Token;
                    if (stoodSince is { } since && clock.GetElapsedTime(since) >= Stood)
                    {
                        tries = 0;
                    }
                }
            }

            if (again is { } stop)
            {
                Changed(built, LiveConnectionState.Reconnecting);
                _ = KeepStartedAsync(built, stop);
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
        lock (gate)
        {
            if (!ReferenceEquals(hub, connection))
            {
                return;
            }

            if (ReferenceEquals(starting, hub))
            {
                lostWhileStarting = true;
                return;
            }

            starting = hub;
            lostWhileStarting = false;
        }

        try
        {
            await StartUntilUpAsync(hub, stop);
            while (MustStartAgain(hub))
            {
                await StartUntilUpAsync(hub, stop);
            }
        }
        catch (Exception)
        {
            // A subscriber threw: the next start does not wait for this one. Only here, because after a normal end the mark may
            // be that of the next start already.
            StartingEnded(hub);
            throw;
        }
    }

    /// <summary>
    /// Whether the connection was lost again before its start had quite ended: on another thread Closed can come in between, and
    /// it leaves the next start to the one that is still running.
    /// </summary>
    private bool MustStartAgain(HubConnection hub)
    {
        lock (gate)
        {
            if (ReferenceEquals(starting, hub) && lostWhileStarting)
            {
                lostWhileStarting = false;
                return true;
            }

            StartingEnded(hub);
            return false;
        }
    }

    private void StartingEnded(HubConnection hub)
    {
        lock (gate)
        {
            if (ReferenceEquals(starting, hub))
            {
                starting = null;
            }
        }
    }

    private async Task StartUntilUpAsync(HubConnection hub, CancellationToken stop)
    {
        while (await NextTryAsync(hub, stop))
        {
            Changed(hub, State == LiveConnectionState.Disconnected ? LiveConnectionState.Connecting : LiveConnectionState.Reconnecting);
            try
            {
                await ConnectAsync(hub, stop);
                Changed(hub, LiveConnectionState.Connected);
                return;
            }
            catch (HttpRequestException exception) when (IsRefusal(exception))
            {
                lock (gate)
                {
                    refused |= ReferenceEquals(hub, connection);
                }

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
        }
    }

    /// <summary>One try. When it succeeded is noted on the thread that brings the answer: the one that started it may be a window that is busy for seconds.</summary>
    private async Task ConnectAsync(HubConnection hub, CancellationToken stop)
    {
        await hub.StartAsync(stop).ConfigureAwait(false);
        lock (gate)
        {
            if (ReferenceEquals(hub, connection))
            {
                stoodSince = clock.GetTimestamp();
            }
        }
    }

    /// <summary>
    /// Waits until the next try is due, or less when the app comes back to the foreground, and counts that try. False once the connection
    /// was stopped: what the fields hold then is that of the next start.
    /// <para>
    /// On another thread the end of a start can call the connection connected after Closed has called it lost. That is taken back here, in one
    /// go with the beginning of the wait, so that no wait runs under Connected, where a return would not look for one.
    /// </para>
    /// </summary>
    private async Task<bool> NextTryAsync(HubConnection hub, CancellationToken stop)
    {
        using var woken = CancellationTokenSource.CreateLinkedTokenSource(stop);
        TimeSpan delay;
        bool takenBack;
        lock (gate)
        {
            if (!ReferenceEquals(hub, connection))
            {
                return false;
            }

            delay = RetryDelay(tries);
            wake = woken;
            takenBack = State == LiveConnectionState.Connected;
            if (takenBack)
            {
                State = LiveConnectionState.Reconnecting;
            }
        }

        if (takenBack)
        {
            StateChanged?.Invoke();
        }

        try
        {
            await Task.Delay(delay, clock, woken.Token);
        }
        catch (OperationCanceledException)
        {
            // Stopped, or woken to try at once.
        }

        lock (gate)
        {
            if (!ReferenceEquals(hub, connection))
            {
                return false;
            }

            wake = null;
            tries++;
            stoodSince = null;
            return true;
        }
    }

    private bool IsInUse(HubConnection? hub)
    {
        lock (gate)
        {
            return hub is not null && ReferenceEquals(hub, connection);
        }
    }

    /// <summary>The state of the connection in use; one that was stopped meanwhile has no say any more.</summary>
    private void Changed(HubConnection hub, LiveConnectionState state)
    {
        lock (gate)
        {
            if (!ReferenceEquals(hub, connection) || State == state)
            {
                return;
            }

            State = state;
        }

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
}
