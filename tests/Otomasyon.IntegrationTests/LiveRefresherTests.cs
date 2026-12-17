using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A screen's refresh on live signals (issue 17, K9): a burst becomes one read after a quiet moment, a steady stream still
/// reads at the longest wait, a read never overlaps another, unrelated signals are ignored, a failed read waits for the
/// next signal, and leaving the screen cancels what was pending. Pure, on a hand-moved clock.
/// </summary>
public sealed class LiveRefresherTests
{
    private static readonly TimeSpan Delay = TimeSpan.FromMilliseconds(300);
    private static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(2);
    private static readonly Guid Shelf = Guid.NewGuid();

    private readonly ManualTimeProvider clock = new();
    private readonly FakeLiveTransport transport = new();
    private readonly LiveUpdates live;

    public LiveRefresherTests()
    {
        live = new LiveUpdates(transport, clock);
        _ = live.StartAsync("ayse");
    }

    private static LiveSignal OnShelf(Guid shelf) => new(LiveTopic.Stock, [], [shelf], []);

    private LiveRefresher Refresher(Func<Task> refresh, Func<LiveSignal, bool>? relevant = null) =>
        new(live, [LiveTopic.Stock], relevant ?? (s => s.TouchesBin(Shelf)), refresh, clock, Delay, MaxWait);

    [Fact]
    public void A_burst_becomes_one_read_after_a_quiet_moment()
    {
        var reads = 0;
        using var refresher = Refresher(() => Read(ref reads));

        for (var i = 0; i < 5; i++)
        {
            transport.Send(OnShelf(Shelf));
            clock.Advance(TimeSpan.FromMilliseconds(100));
        }

        Assert.Equal(0, reads);
        clock.Advance(Delay);
        Assert.Equal(1, reads);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, reads);
    }

    [Fact]
    public void A_steady_stream_still_reads_at_the_longest_wait()
    {
        var reads = 0;
        using var refresher = Refresher(() => Read(ref reads));

        for (var i = 0; i < 10; i++)
        {
            transport.Send(OnShelf(Shelf));
            clock.Advance(TimeSpan.FromMilliseconds(250));
        }

        // 2.5 s of signals 250 ms apart: the first read at 2 s, the rest after the quiet moment.
        Assert.Equal(1, reads);
        clock.Advance(Delay);
        Assert.Equal(2, reads);
    }

    [Fact]
    public async Task A_signal_during_a_read_makes_one_more_read_after_it_and_reads_never_overlap()
    {
        var reads = 0;
        var running = 0;
        var overlapped = false;
        var gate = new TaskCompletionSource();
        using var refresher = Refresher(async () =>
        {
            overlapped |= Interlocked.Increment(ref running) > 1;
            reads++;
            if (reads == 1)
            {
                await gate.Task;
            }

            Interlocked.Decrement(ref running);
        });

        transport.Send(OnShelf(Shelf));
        clock.Advance(Delay);
        Assert.Equal(1, reads);
        transport.Send(OnShelf(Shelf));
        transport.Send(OnShelf(Shelf));
        clock.Advance(MaxWait);
        Assert.Equal(1, reads);

        gate.SetResult();
        await refresher.Idle();
        clock.Advance(Delay);
        await refresher.Idle();

        Assert.Equal(2, reads);
        Assert.False(overlapped);
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(2, reads);
    }

    [Fact]
    public void An_unrelated_signal_reads_nothing()
    {
        var reads = 0;
        using var refresher = Refresher(() => Read(ref reads));

        transport.Send(OnShelf(Guid.NewGuid()));
        transport.Send(new LiveSignal(LiveTopic.Counts, [], [], [], Wide: true));
        clock.Advance(MaxWait);

        Assert.Equal(0, reads);
    }

    [Fact]
    public void Leaving_the_screen_cancels_the_pending_read()
    {
        var reads = 0;
        var refresher = Refresher(() => Read(ref reads));

        transport.Send(OnShelf(Shelf));
        refresher.Dispose();
        refresher.Dispose();
        clock.Advance(MaxWait);
        transport.Send(OnShelf(Shelf));
        clock.Advance(MaxWait);

        Assert.Equal(0, reads);
    }

    [Fact]
    public async Task A_failed_read_waits_for_the_next_signal()
    {
        var reads = 0;
        using var refresher = Refresher(() =>
        {
            reads++;
            return reads == 1 ? Task.FromException(new HttpRequestException("Sunucu yok.")) : Task.CompletedTask;
        });

        transport.Send(OnShelf(Shelf));
        clock.Advance(Delay);
        await refresher.Idle();
        clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(1, reads);

        transport.Send(OnShelf(Shelf));
        clock.Advance(Delay);
        Assert.Equal(2, reads);
    }

    [Fact]
    public void A_reconnect_reads_once_through_the_wide_signal()
    {
        var reads = 0;
        using var refresher = Refresher(() => Read(ref reads));
        transport.Become(LiveConnectionState.Connected);
        transport.Become(LiveConnectionState.Reconnecting);

        transport.Become(LiveConnectionState.Connected);
        clock.Advance(Delay);

        Assert.Equal(1, reads);
    }

    private static Task Read(ref int reads)
    {
        reads++;
        return Task.CompletedTask;
    }
}
