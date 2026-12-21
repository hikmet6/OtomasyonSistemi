using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The screens' side of live updates (issue 17, K9, K10): topics reach their subscribers only, a reconnect (and coming back
/// to the foreground) refreshes every subscribed topic once with a wide signal, Access never reaches a screen, and one
/// failing screen does not stop the others. Pure, with a fake transport.
/// </summary>
public sealed class LiveUpdatesTests
{
    private static readonly Guid Product = Guid.NewGuid();

    private static LiveSignal Stock(params Guid[] products) => new(LiveTopic.Stock, products, [], []);

    [Fact]
    public async Task A_signal_reaches_the_subscribers_of_its_topic_only()
    {
        var (transport, live) = Started();
        var stock = new List<LiveSignal>();
        var counts = new List<LiveSignal>();
        using var a = live.Subscribe([LiveTopic.Stock], s => Add(stock, s));
        using var b = live.Subscribe([LiveTopic.Counts, LiveTopic.Reservations], s => Add(counts, s));
        await live.StartAsync("ayse");

        transport.Send(Stock(Product));
        transport.Send(new LiveSignal(LiveTopic.Reservations, [], [], [], Guid.NewGuid()));
        transport.Send(new LiveSignal(LiveTopic.Devices, [], [], []));

        Assert.Equal([LiveTopic.Stock], stock.Select(s => s.Topic));
        Assert.Equal(Product, Assert.Single(stock).ProductIds.Single());
        Assert.Equal([LiveTopic.Reservations], counts.Select(s => s.Topic));
    }

    [Fact]
    public async Task After_dispose_a_subscriber_hears_nothing_and_a_second_dispose_is_harmless()
    {
        var (transport, live) = Started();
        var heard = 0;
        var subscription = live.Subscribe([LiveTopic.Stock], _ => Count(ref heard));
        await live.StartAsync("ayse");

        transport.Send(Stock());
        subscription.Dispose();
        subscription.Dispose();
        transport.Send(Stock());

        Assert.Equal(1, heard);
    }

    [Fact]
    public async Task Starting_again_for_the_same_user_is_ignored_and_another_user_stops_the_first()
    {
        var (transport, live) = Started();

        await live.StartAsync("ayse");
        await live.StartAsync("ayse");
        Assert.Equal((1, 0), (transport.Starts, transport.Stops));

        await live.StartAsync("mehmet");
        Assert.Equal((2, 1), (transport.Starts, transport.Stops));
    }

    [Fact]
    public async Task Stop_keeps_the_subscribers_but_stops_the_transport()
    {
        var (transport, live) = Started();
        var heard = 0;
        using var subscription = live.Subscribe([LiveTopic.Stock], _ => Count(ref heard));
        await live.StartAsync("ayse");

        live.Stop();
        live.Stop();
        Assert.Equal(1, transport.Stops);

        await live.StartAsync("ayse");
        transport.Send(Stock());
        Assert.Equal((2, 1), (transport.Starts, heard));
    }

    [Fact]
    public async Task A_first_connect_that_needed_retries_refreshes_once()
    {
        // The screens read while the server was still away; what came in before the connection is read again (review 17
        // fix round N-4, the same rule as a reconnect).
        var (transport, live) = Started();
        var heard = 0;
        using var subscription = live.Subscribe([LiveTopic.Counts], _ => Count(ref heard));
        await live.StartAsync("ayse");

        transport.Become(LiveConnectionState.Connecting);
        transport.Become(LiveConnectionState.Reconnecting);
        transport.Become(LiveConnectionState.Connected);

        Assert.Equal(1, heard);
    }

    [Fact]
    public async Task A_reconnect_refreshes_each_subscribed_topic_once_and_the_first_connect_does_not()
    {
        var (transport, live) = Started();
        var heard = new List<LiveSignal>();
        using var a = live.Subscribe([LiveTopic.Stock], s => Add(heard, s));
        using var b = live.Subscribe([LiveTopic.Stock, LiveTopic.Counts], s => Add(heard, s));
        using var c = live.Subscribe([LiveTopic.Devices], s => Add(heard, s));
        await live.StartAsync("ayse");

        transport.Become(LiveConnectionState.Connecting);
        transport.Become(LiveConnectionState.Connected);
        Assert.Empty(heard);

        transport.Become(LiveConnectionState.Reconnecting);
        transport.Become(LiveConnectionState.Connected);

        Assert.All(heard, s => Assert.True(s.Wide));
        Assert.Equal(
            [(LiveTopic.Stock, 2), (LiveTopic.Counts, 1), (LiveTopic.Devices, 1)],
            heard.GroupBy(s => s.Topic).Select(g => (g.Key, g.Count())).OrderBy(p => p.Key));
    }

    [Fact]
    public async Task Coming_back_to_the_foreground_just_after_a_reconnect_refreshes_once()
    {
        var clock = new ManualTimeProvider();
        var (transport, live) = Started(clock);
        var heard = 0;
        using var subscription = live.Subscribe([LiveTopic.Counts], _ => Count(ref heard));
        await live.StartAsync("ayse");
        transport.Become(LiveConnectionState.Connected);
        transport.Become(LiveConnectionState.Reconnecting);

        transport.Become(LiveConnectionState.Connected);
        clock.Advance(TimeSpan.FromMilliseconds(400));
        transport.Resume();
        Assert.Equal(1, heard);

        clock.Advance(LiveUpdates.MergeWindow);
        transport.Resume();
        Assert.Equal(2, heard);
    }

    [Fact]
    public async Task A_reconnect_refreshes_even_just_after_a_refresh_so_nothing_between_them_is_missed()
    {
        // A read made while the hub was still down can miss what was posted before it came back (review 17 platform I-4).
        var clock = new ManualTimeProvider();
        var (transport, live) = Started(clock);
        var heard = 0;
        using var subscription = live.Subscribe([LiveTopic.Counts], _ => Count(ref heard));
        await live.StartAsync("ayse");
        transport.Become(LiveConnectionState.Connected);
        transport.Become(LiveConnectionState.Reconnecting);

        transport.Resume();
        clock.Advance(TimeSpan.FromMilliseconds(400));
        transport.Become(LiveConnectionState.Connected);
        Assert.Equal(2, heard);

        transport.Become(LiveConnectionState.Reconnecting);
        clock.Advance(TimeSpan.FromMilliseconds(400));
        transport.Become(LiveConnectionState.Connected);
        Assert.Equal(3, heard);
    }

    [Fact]
    public async Task Access_never_reaches_a_screen()
    {
        var (transport, live) = Started();
        var heard = 0;
        using var subscription = live.Subscribe(Enum.GetValues<LiveTopic>(), _ => Count(ref heard));
        await live.StartAsync("ayse");

        transport.Send(LiveSignal.Everything(LiveTopic.Access));
        transport.Become(LiveConnectionState.Connected);
        transport.Become(LiveConnectionState.Reconnecting);
        transport.Become(LiveConnectionState.Connected);

        Assert.Equal(Enum.GetValues<LiveTopic>().Length - 1, heard);
    }

    [Fact]
    public async Task A_failing_subscriber_does_not_stop_the_others()
    {
        var (transport, live) = Started();
        var heard = 0;
        using var failing = live.Subscribe([LiveTopic.Stock], _ => throw new InvalidOperationException("Ekran kapandı."));
        using var faulted = live.Subscribe([LiveTopic.Stock], _ => Task.FromException(new InvalidOperationException("Okunamadı.")));
        using var working = live.Subscribe([LiveTopic.Stock], _ => Count(ref heard));
        await live.StartAsync("ayse");

        transport.Send(Stock());
        transport.Send(Stock());

        Assert.Equal(2, heard);
    }

    [Fact]
    public void Without_a_transport_the_app_runs_without_live_updates()
    {
        var live = new LiveUpdates(new NullLiveTransport());

        Assert.False(live.IsAvailable);
        Assert.Equal(LiveConnectionState.Disconnected, live.State);
        Assert.True(live.StartAsync("ayse").IsCompletedSuccessfully);
    }

    private static (FakeLiveTransport Transport, LiveUpdates Live) Started(TimeProvider? clock = null)
    {
        var transport = new FakeLiveTransport();
        return (transport, new LiveUpdates(transport, clock));
    }

    private static Task Add(List<LiveSignal> list, LiveSignal signal)
    {
        list.Add(signal);
        return Task.CompletedTask;
    }

    private static Task Count(ref int heard)
    {
        heard++;
        return Task.CompletedTask;
    }
}

/// <summary>A transport the test drives: it sends signals, changes state and comes back to the foreground on demand.</summary>
internal sealed class FakeLiveTransport : ILiveTransport
{
    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    public event Action? Resumed;

    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    public int Starts { get; private set; }

    public int Stops { get; private set; }

    public Task StartAsync()
    {
        Starts++;
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Stops++;
        Become(LiveConnectionState.Disconnected);
        return Task.CompletedTask;
    }

    public void Send(LiveSignal signal) => Received?.Invoke(signal);

    public void Become(LiveConnectionState state)
    {
        State = state;
        StateChanged?.Invoke();
    }

    public void Resume() => Resumed?.Invoke();
}
