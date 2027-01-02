using System.Collections.Concurrent;
using System.Net;
using Microsoft.AspNetCore.Http.Connections;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The live connection every host uses (issue 17, K10), against the real hub: it starts once, comes back after a cut and after a
/// long time hidden, and ends at a refusal. Here its events come on any thread, as in the desktop app, and it waits by the clock of the
/// test: what comes while that stands still comes at once.
/// </summary>
public sealed class SignalRLiveTransportTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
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

    [Fact]
    public async Task A_refusal_signs_out_and_ends_the_tries_until_the_next_start()
    {
        var ended = new SessionEnd();
        var signedIn = false;
        var refusals = 0;
        await using var live = Watched(await ToTheHubAsync(server => new SessionExpiryHandler(() => ended)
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
        await using var live = Watched(new SignalRLiveTransport(Hub, options => options.HttpMessageHandlerFactory = _ => new Answering(() =>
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

    [Fact]
    public async Task A_server_that_stays_away_is_tried_less_and_less_often_and_never_given_up()
    {
        var network = new DeadNetwork(clock);
        await using var live = Watched(new SignalRLiveTransport(Hub, options => options.HttpMessageHandlerFactory = _ => network, clock));
        var start = clock.GetUtcNow();

        await live.StartAsync();
        await PassAsync(110);

        Assert.Equal([0, 2, 7, 17, 47, 77, 107], network.Tries.Since(start));
        Assert.Equal([LiveConnectionState.Connecting, LiveConnectionState.Reconnecting], Seen());
    }

    [Fact]
    public void It_waits_longer_after_each_failed_try_up_to_half_a_minute() =>
        Assert.Equal([0, 2, 5, 10, 30, 30], Enumerable.Range(0, 6).Select(i => (int)SignalRLiveTransport.RetryDelay(i).TotalSeconds));

    /// <summary>The real hub as the administrator; for each try <paramref name="through"/> may put a handler in front of the server's.</summary>
    private async Task<SignalRLiveTransport> ToTheHubAsync(Func<HttpMessageHandler, HttpMessageHandler>? through = null)
    {
        var admin = await factory.AdministratorAsync();
        var server = factory.Server;
        return new SignalRLiveTransport(Hub, options =>
        {
            options.Transports = HttpTransportType.LongPolling;
            options.HttpMessageHandlerFactory = _ => through is null ? server.CreateHandler() : through(server.CreateHandler());
            options.Headers["Cookie"] = admin.CookieHeader!;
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

    /// <summary>When something was tried, by the clock of the test.</summary>
    private sealed class Tries(ManualTimeProvider clock)
    {
        private readonly ConcurrentQueue<DateTimeOffset> times = [];

        public void Add() => times.Enqueue(clock.GetUtcNow());

        /// <summary>How many seconds after that moment each one came.</summary>
        public int[] Since(DateTimeOffset moment) => [.. times.Where(time => time >= moment).Select(time => (int)(time - moment).TotalSeconds)];
    }

    /// <summary>A network that leads nowhere.</summary>
    private sealed class DeadNetwork(ManualTimeProvider clock) : HttpMessageHandler
    {
        public Tries Tries { get; } = new(clock);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Tries.Add();
            throw new HttpRequestException("The network is gone.");
        }
    }

    private sealed class Answering(Func<HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer());
    }
}
