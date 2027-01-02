using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Api.Live;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The live connection every host uses (issue 17, K10), against the real hub: it starts once, comes back after a cut and after a
/// long time hidden, and ends at a refusal. Here its events come on any thread, as in the desktop app, and it waits by the clock of the
/// test: what comes while that stands still comes at once.
/// </summary>
public sealed class SignalRLiveTransportTests(DroppingHubApiFactory factory) : IClassFixture<DroppingHubApiFactory>
{
    private static readonly Uri Hub = new("https://localhost" + LiveWire.Path);

    private readonly ManualTimeProvider clock = new();
    private readonly List<LiveConnectionState> states = [];
    private readonly List<LiveSignal> signals = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task It_hears_the_hub_and_connects_anew_only_after_a_long_time_hidden()
    {
        await using var live = Watched(await ToTheHubAsync());
        await live.StartAsync();
        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected);

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(30));
        await HeardAsync();
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Connected], Seen());

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(31));
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected);
        await HeardAsync();

        await live.StopAsync();
        Assert.Equal((LiveConnectionState.Disconnected, 5), (live.State, Seen().Count));
        await live.StartAsync();
        await ShownAsync([.. Seen().Take(5), LiveConnectionState.Connecting, LiveConnectionState.Connected]);
        await HeardAsync();
    }

    /// <summary>On another thread the cut can come while the start that it ends is still telling its subscribers.</summary>
    [Fact]
    public async Task A_connection_lost_while_its_start_still_ends_is_started_again()
    {
        await using var live = Watched(await ToTheHubAsync());
        var cut = false;
        live.StateChanged += () =>
        {
            if (live.State == LiveConnectionState.Connected && !cut)
            {
                cut = true;
                _ = Task.Run(() => live.BackInForegroundAsync(TimeSpan.FromMinutes(1)), Ct);
                SpinWait.SpinUntil(() => live.State == LiveConnectionState.Reconnecting, LiveListener.Patience);
                Thread.Sleep(50);
            }
        };

        await live.StartAsync();

        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected);
        await HeardAsync();
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task A_refusal_signs_out_and_ends_the_tries_until_the_next_start(HttpTransportType transport)
    {
        var ended = new SessionEnd();
        var signedIn = false;
        var refusals = 0;
        await using var live = Watched(await ToTheHubAsync(transport, (server, inUse) => new SessionExpiryHandler(() => ended, inUse)
        {
            InnerHandler = signedIn ? server : new Answering(() =>
            {
                refusals++;
                return new HttpResponseMessage(HttpStatusCode.Unauthorized);
            }),
        }));

        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Disconnected);
        await live.BackInForegroundAsync(TimeSpan.FromMinutes(1));
        Assert.Equal((1, 1), (refusals, ended.Count));

        await live.StopAsync();
        signedIn = true;
        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Disconnected, LiveConnectionState.Connecting, LiveConnectionState.Connected);

        // Only a connection whose refusal is forgotten is started anew here.
        await live.BackInForegroundAsync(TimeSpan.FromSeconds(31));
        await ShownAsync(
            LiveConnectionState.Connecting, LiveConnectionState.Disconnected, LiveConnectionState.Connecting, LiveConnectionState.Connected,
            LiveConnectionState.Reconnecting, LiveConnectionState.Connected);

        // The session ends while it is up: the next try is refused like the first.
        signedIn = false;
        await live.BackInForegroundAsync(TimeSpan.FromSeconds(31));
        await ShownAsync([.. Seen().Take(6), LiveConnectionState.Reconnecting, LiveConnectionState.Disconnected]);
        Assert.Equal((2, 2), (refusals, ended.Count));
    }

    /// <summary>Four tries on their own take 17 seconds (0, 2, 5 and 10 between them).</summary>
    [Fact]
    public async Task Back_in_the_foreground_a_connection_that_is_down_tries_at_once()
    {
        var tries = 0;
        await using var live = Watched(new SignalRLiveTransport(Hub, (options, _) => options.HttpMessageHandlerFactory = _ => new Answering(() =>
        {
            Interlocked.Increment(ref tries);
            throw new HttpRequestException("The network is gone.");
        }), clock));

        await live.StartAsync();
        await UntilAsync(
            () =>
            {
                _ = live.BackInForegroundAsync(TimeSpan.Zero);
                return Volatile.Read(ref tries) >= 4;
            });

        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Reconnecting], Seen());
    }

    /// <summary>The network of a phone may be there only a moment after the phone: the one try at once is not enough.</summary>
    [Fact]
    public async Task Back_in_the_foreground_during_a_wait_the_tries_run_as_after_a_fresh_loss()
    {
        var network = new DeadNetwork(clock);
        await using var live = Watched(Over(network));
        var start = clock.GetUtcNow();
        await live.StartAsync();
        await PassAsync(20);

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(10));
        await PassAsync(50);

        Assert.Equal([0, 2, 7, 17, 20, 22, 27, 37, 67], network.Tries.Since(start));
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Reconnecting], Seen());
    }

    /// <summary>The try under way is left to finish: it may be the one that succeeds.</summary>
    [Fact]
    public async Task Back_in_the_foreground_during_a_try_the_others_run_as_after_a_fresh_loss_once_it_has_failed()
    {
        var network = new DeadNetwork(clock);
        await using var live = Watched(Over(network));
        var start = clock.GetUtcNow();
        await live.StartAsync();
        await PassAsync(16);
        var hanging = network.Hold();
        clock.Advance(TimeSpan.FromSeconds(1));
        await UntilAsync(() => network.Tries.Count == 4);

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(10));
        clock.Advance(TimeSpan.FromSeconds(3));
        hanging.SetResult();
        await PassAsync(50);

        Assert.Equal([0, 2, 7, 17, 20, 22, 27, 37, 67], network.Tries.Since(start));
    }

    [Fact]
    public async Task Back_in_the_foreground_a_connection_that_was_stopped_stays_so()
    {
        var network = new DeadNetwork(clock);
        await using var live = Watched(Over(network));
        var start = clock.GetUtcNow();
        await live.StartAsync();
        await PassAsync(3);
        await live.StopAsync();

        await live.BackInForegroundAsync(TimeSpan.FromMinutes(1));
        clock.Advance(TimeSpan.FromMinutes(1));

        Assert.Equal([0, 2], network.Tries.Since(start));
        Assert.Equal((LiveConnectionState.Disconnected, 0), (live.State, clock.Timers));
    }

    [Fact]
    public async Task A_server_that_stays_away_is_tried_less_and_less_often_and_never_given_up()
    {
        var network = new DeadNetwork(clock);
        await using var live = Watched(Over(network));
        var start = clock.GetUtcNow();

        await live.StartAsync();
        await PassAsync(110);

        Assert.Equal([0, 2, 7, 17, 47, 77, 107], network.Tries.Since(start));
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Reconnecting], Seen());
    }

    [Theory]
    [InlineData(HttpTransportType.WebSockets)]
    [InlineData(HttpTransportType.LongPolling)]
    public async Task A_hub_that_drops_each_connection_at_once_is_tried_less_and_less_often(HttpTransportType transport)
    {
        var taken = new Tries(clock);
        using var dropping = factory.DropEach(taken.Add);
        await using var live = Watched(await ToTheHubAsync(transport));
        var start = clock.GetUtcNow();

        await live.StartAsync();
        await UntilAsync(() => clock.Timers == 1 || taken.Count > 20);
        Assert.Equal([0], taken.Since(start));
        await PassAsync(50);

        Assert.Equal([0, 2, 7, 17, 47], taken.Since(start));
        Assert.Equal(LiveConnectionState.Reconnecting, live.State);
    }

    [Fact]
    public async Task Back_in_the_foreground_the_waits_after_a_drop_begin_anew_too()
    {
        var taken = new Tries(clock);
        using var dropping = factory.DropEach(taken.Add);
        await using var live = Watched(await ToTheHubAsync());
        var start = clock.GetUtcNow();
        await live.StartAsync();
        await PassAsync(20);

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(10));
        await PassAsync(20);

        Assert.Equal([0, 2, 7, 17, 20, 22, 27, 37], taken.Since(start));
    }

    [Fact]
    public async Task A_connection_that_stood_for_five_seconds_is_tried_again_at_once_when_it_is_lost()
    {
        await using var live = Watched(await ToTheHubAsync());
        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromSeconds(5));

        await CutAsync();

        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected);
    }

    [Fact]
    public async Task A_connection_lost_sooner_counts_as_a_failed_try()
    {
        await using var live = Watched(await ToTheHubAsync());
        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMilliseconds(4999));

        await CutAsync();

        await UntilAsync(() => clock.Timers == 1);
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting], Seen());
        clock.Advance(TimeSpan.FromSeconds(2));
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected);
    }

    /// <summary>It was away for too short a time to doubt the connection, which is then lost all the same.</summary>
    [Fact]
    public async Task Back_in_the_foreground_a_connection_lost_right_after_is_tried_again_at_once()
    {
        await using var live = Watched(await ToTheHubAsync());
        await live.StartAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected);

        await live.BackInForegroundAsync(TimeSpan.FromSeconds(10));
        await CutAsync();

        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting, LiveConnectionState.Connected);
    }

    [Fact]
    public async Task A_connection_dropped_while_its_start_still_ends_counts_as_a_failed_try_too()
    {
        await using var live = Watched(await ToTheHubAsync());
        var cut = false;
        live.StateChanged += () =>
        {
            if (live.State == LiveConnectionState.Connected && !cut)
            {
                cut = true;
                _ = Task.Run(CutAsync, Ct);
                SpinWait.SpinUntil(() => live.State == LiveConnectionState.Reconnecting, LiveListener.Patience);
            }
        };

        await live.StartAsync();

        await UntilAsync(() => clock.Timers == 1);
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting], Seen());
    }

    /// <summary>In the desktop app the end of a start comes on the window's thread and a loss on any other, so while the window is busy the loss is there first.</summary>
    [Fact]
    public async Task A_drop_that_comes_before_the_end_of_its_start_counts_as_a_failed_try_too()
    {
        await using var live = Watched(await ToTheHubAsync(through: (server, _) => new OffTheWindow { InnerHandler = server }));
        using var window = new BusyThread();
        window.Run(() => _ = live.StartAsync());
        await UntilAsync(() => window.Waiting > 0);
        await CutAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Reconnecting);

        window.LetGo();

        // Connected is told for a connection that is gone already, and taken back before the next try is waited for.
        await UntilAsync(() => clock.Timers == 1);
        Assert.Equal(
            [LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting], Seen());
    }

    /// <summary>The loss is still being told when the window calls the connection connected and ends the start: that word is taken back before the wait.</summary>
    [Fact]
    public async Task A_loss_told_over_the_end_of_its_start_is_waited_out_as_lost_and_a_return_ends_that_wait()
    {
        await using var live = Watched(await ToTheHubAsync(through: (server, _) => new OffTheWindow { InnerHandler = server }));
        using var window = new BusyThread();
        using var telling = new HeldWord(live, LiveConnectionState.Reconnecting);
        await LostWhileItsStartEndsAsync(live, window, telling);

        telling.LetGo();

        await UntilAsync(() => clock.Timers == 1);
        Assert.Equal(LiveConnectionState.Reconnecting, live.State);
        await live.BackInForegroundAsync(TimeSpan.MaxValue);
        await ShownAsync(
            LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting,
            LiveConnectionState.Connected);
    }

    [Fact]
    public async Task Back_in_the_foreground_before_the_wait_after_such_a_loss_has_begun_it_is_tried_at_once()
    {
        await using var live = Watched(await ToTheHubAsync(through: (server, _) => new OffTheWindow { InnerHandler = server }));
        using var window = new BusyThread();
        using var telling = new HeldWord(live, LiveConnectionState.Reconnecting);
        await LostWhileItsStartEndsAsync(live, window, telling);

        await live.BackInForegroundAsync(TimeSpan.MaxValue);
        telling.LetGo();

        await ShownAsync(
            LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting,
            LiveConnectionState.Connected);
    }

    /// <summary>The same a moment later: the connection is just being called lost for the second time, and its wait comes next.</summary>
    [Fact]
    public async Task Back_in_the_foreground_while_the_wait_after_such_a_loss_begins_it_is_tried_at_once()
    {
        await using var live = Watched(await ToTheHubAsync(through: (server, _) => new OffTheWindow { InnerHandler = server }));
        using var window = new BusyThread();
        using var telling = new HeldWord(live, LiveConnectionState.Reconnecting);
        await LostWhileItsStartEndsAsync(live, window, telling);
        using var tellingAgain = new HeldWord(live, LiveConnectionState.Reconnecting);
        telling.LetGo();
        await UntilAsync(() => tellingAgain.IsHeld);

        await live.BackInForegroundAsync(TimeSpan.MaxValue);
        tellingAgain.LetGo();

        await ShownAsync(
            LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting,
            LiveConnectionState.Connected);
    }

    /// <summary>It stood from the moment the server had answered, not from when the busy window got round to it.</summary>
    [Fact]
    public async Task A_connection_that_stood_for_five_seconds_before_the_busy_window_heard_of_it_is_tried_again_at_once_too()
    {
        await using var live = Watched(await ToTheHubAsync(through: (server, _) => new OffTheWindow { InnerHandler = server }));
        using var window = new BusyThread();
        window.Run(() => _ = live.StartAsync());
        await UntilAsync(() => window.Waiting > 0);
        clock.Advance(TimeSpan.FromSeconds(5));
        await CutAsync();
        await ShownAsync(LiveConnectionState.Connecting, LiveConnectionState.Reconnecting);

        window.LetGo();

        await ShownAsync(
            LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected, LiveConnectionState.Reconnecting,
            LiveConnectionState.Connected);
    }

    [Fact]
    public void It_waits_longer_after_each_failed_try_up_to_half_a_minute() =>
        Assert.Equal([0, 2, 5, 10, 30, 30], Enumerable.Range(0, 6).Select(i => (int)SignalRLiveTransport.RetryDelay(i).TotalSeconds));

    private SignalRLiveTransport Over(DeadNetwork network) => new(Hub, (options, _) => options.HttpMessageHandlerFactory = _ => network, clock);

    /// <summary>
    /// The real hub as the administrator; for each try <paramref name="through"/> may put a handler in front of the server's, and is given the
    /// way to ask whether the connection is still in use.
    /// </summary>
    private async Task<SignalRLiveTransport> ToTheHubAsync(
        HttpTransportType transport = HttpTransportType.LongPolling, Func<HttpMessageHandler, Func<bool>, HttpMessageHandler>? through = null)
    {
        var admin = await factory.AdministratorAsync();
        var server = factory.Server;
        return new SignalRLiveTransport(Hub, (options, inUse) =>
        {
            options.Transports = transport;
            options.HttpMessageHandlerFactory = _ => through is null ? server.CreateHandler() : through(server.CreateHandler(), inUse);
            options.Headers["Cookie"] = admin.CookieHeader!;
            options.WebSocketFactory = async (context, cancellationToken) =>
            {
                var client = server.CreateWebSocketClient();
                client.ConfigureRequest = request => request.Headers.Cookie = admin.CookieHeader;
                return await client.ConnectAsync(context.Uri, cancellationToken);
            };
        }, clock);
    }

    private SignalRLiveTransport Watched(SignalRLiveTransport live)
    {
        live.StateChanged += () =>
        {
            lock (states)
            {
                states.Add(live.State);
            }
        };
        live.Received += signal =>
        {
            lock (signals)
            {
                signals.Add(signal);
            }
        };
        return live;
    }

    private List<LiveConnectionState> Seen()
    {
        lock (states)
        {
            return [.. states];
        }
    }

    private async Task ShownAsync(params LiveConnectionState[] expected)
    {
        await UntilAsync(() => Seen().Count >= expected.Length);
        Assert.Equal(expected, Seen());
    }

    /// <summary>Publishes until the connection hears it once: the hub may still be registering it.</summary>
    private async Task HeardAsync()
    {
        var product = Guid.NewGuid();
        await UntilAsync(() =>
        {
            factory.Publish(new LiveSignal(LiveTopic.Catalog, [product], [], []));
            lock (signals)
            {
                return signals.Any(s => s.TouchesProduct(product));
            }
        });
    }

    /// <summary>The server cuts the connection, once the hub has it.</summary>
    private async Task CutAsync()
    {
        await HeardAsync();
        foreach (var connection in factory.Services.GetRequiredService<LiveConnections>().All)
        {
            connection.Abort();
        }
    }

    /// <summary>
    /// A connection is lost before the busy window has heard that it stands, and while the loss is still being told the window calls it
    /// connected and ends the start. What follows the loss waits for <paramref name="telling"/>.
    /// </summary>
    private async Task LostWhileItsStartEndsAsync(SignalRLiveTransport live, BusyThread window, HeldWord telling)
    {
        window.Run(() => _ = live.StartAsync());
        await UntilAsync(() => window.Waiting > 0);
        await CutAsync();
        await UntilAsync(() => telling.IsHeld);
        window.LetGo();
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Reconnecting, LiveConnectionState.Connected], Seen());
    }

    /// <summary>Lets time pass for a connection that is down, second by second: what one of them brought is over when the connection waits again.</summary>
    private async Task PassAsync(int seconds)
    {
        for (var passed = 0; ; passed++)
        {
            await UntilAsync(() => clock.Timers == 1);
            if (passed == seconds)
            {
                return;
            }

            clock.Advance(TimeSpan.FromSeconds(1));
        }
    }

    private static async Task UntilAsync(Func<bool> done)
    {
        var deadline = DateTime.UtcNow + LiveListener.Patience;
        while (!done())
        {
            Assert.True(DateTime.UtcNow < deadline, "It did not happen in time.");
            await Task.Delay(20, Ct);
        }
    }

    private sealed class SessionEnd : ISessionEndListener
    {
        public int Count { get; private set; }

        public void MarkSignedOut() => Count++;
    }

    /// <summary>The thread of a window that is busy: what continues on it waits until the test lets it.</summary>
    private sealed class BusyThread : SynchronizationContext, IDisposable
    {
        private readonly ConcurrentQueue<Action> waiting = [];

        public int Waiting => waiting.Count;

        public void Run(Action action)
        {
            var before = Current;
            SetSynchronizationContext(this);
            action();
            SetSynchronizationContext(before);
        }

        public void LetGo()
        {
            while (waiting.TryDequeue(out var one))
            {
                one();
            }
        }

        public override void Post(SendOrPostCallback d, object? state) => waiting.Enqueue(() => d(state));

        /// <summary>After a failure too: a connection does not end before its start has.</summary>
        public void Dispose() => LetGo();
    }

    /// <summary>Holds the thread that tells of a state, the next time it is told, until the test lets it go on.</summary>
    private sealed class HeldWord : IDisposable
    {
        private readonly ManualResetEventSlim released = new();
        private int held;

        public HeldWord(SignalRLiveTransport live, LiveConnectionState state) => live.StateChanged += () =>
        {
            if (live.State == state && Interlocked.Exchange(ref held, 1) == 0)
            {
                released.Wait(LiveListener.Patience);
            }
        };

        public bool IsHeld => Volatile.Read(ref held) == 1;

        public void LetGo() => released.Set();

        /// <summary>After a failure too; the event itself stays, for the thread may still be on its way out of it.</summary>
        public void Dispose() => LetGo();
    }

    /// <summary>The test server's handler continues on the thread it was called on; that of a real network does not.</summary>
    private sealed class OffTheWindow : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.Run(() => base.SendAsync(request, cancellationToken), cancellationToken);
    }

    /// <summary>When something was tried, by the clock of the test.</summary>
    private sealed class Tries(ManualTimeProvider clock)
    {
        private readonly ConcurrentQueue<DateTimeOffset> times = [];

        public int Count => times.Count;

        public void Add() => times.Enqueue(clock.GetUtcNow());

        /// <summary>How many seconds after that moment each one came.</summary>
        public int[] Since(DateTimeOffset moment) => [.. times.Where(time => time >= moment).Select(time => (int)(time - moment).TotalSeconds)];
    }

    /// <summary>A network that leads nowhere: every try on it fails, at once or when the test lets it.</summary>
    private sealed class DeadNetwork(ManualTimeProvider clock) : HttpMessageHandler
    {
        private volatile Task held = Task.CompletedTask;

        public Tries Tries { get; } = new(clock);

        /// <summary>From now on a try hangs until the returned source is completed.</summary>
        public TaskCompletionSource Hold()
        {
            var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            held = release.Task;
            return release;
        }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tries.Add();
            await held.WaitAsync(cancellationToken);
            throw new HttpRequestException("The network is gone.");
        }
    }

    private sealed class Answering(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer());
    }
}
