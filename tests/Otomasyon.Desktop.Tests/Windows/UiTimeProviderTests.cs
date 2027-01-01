using Otomasyon.Desktop.Windows;

namespace Otomasyon.Desktop.Tests.Windows;

public sealed class UiTimeProviderTests : IDisposable
{
    private static readonly TimeSpan Never = Timeout.InfiniteTimeSpan;
    private static readonly TimeSpan Soon = TimeSpan.FromSeconds(5);

    private readonly UiThread ui = new();
    private readonly UiTimeProvider clock;
    private int posted;

    public UiTimeProviderTests()
    {
        clock = new UiTimeProvider(ui.Dispatcher);
        ui.Dispatcher.Hooks.OperationPosted += (_, _) => Interlocked.Increment(ref posted);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => ui.Dispose();

    [Fact]
    public async Task The_callback_runs_on_the_thread_of_the_window_with_its_state()
    {
        var called = new TaskCompletionSource<(Thread Thread, object? State)>();
        using var timer = clock.CreateTimer(state => called.TrySetResult((Thread.CurrentThread, state)), "durum", TimeSpan.FromMilliseconds(20), Never);

        Assert.Equal((ui.Dispatcher.Thread, "durum"), await called.Task.WaitAsync(Soon, Ct));
    }

    [Fact]
    public async Task What_waits_by_this_clock_goes_on_on_the_thread_of_the_window()
    {
        var thread = await ui.Run(async () =>
        {
            await Task.Delay(TimeSpan.FromMilliseconds(20), clock, Ct);
            return Thread.CurrentThread;
        }).WaitAsync(Soon, Ct);

        Assert.Equal(ui.Dispatcher.Thread, thread);
    }

    /// <summary>The times the base class allows, each with the ticks it gives: none yet, one, or one after the other.</summary>
    [Theory]
    [InlineData(-1, -1, 0)]
    [InlineData(-1, 10, 0)]
    [InlineData(0, -1, 1)]
    [InlineData(0, 0, 1)]
    [InlineData(30, -1, 1)]
    [InlineData(30, 0, 1)]
    [InlineData(0, 30, 3)]
    [InlineData(30, 30, 3)]
    public async Task Every_pair_of_times_is_kept(int dueMilliseconds, int periodMilliseconds, int atLeast)
    {
        var made = new Ticks();
        using var timer = clock.CreateTimer(made.Count, null, TimeSpan.FromMilliseconds(dueMilliseconds), TimeSpan.FromMilliseconds(periodMilliseconds));
        await made.ReachAsync(atLeast);

        var changed = new Ticks();
        using var other = clock.CreateTimer(changed.Count, null, Never, Never);
        Assert.True(other.Change(TimeSpan.FromMilliseconds(dueMilliseconds), TimeSpan.FromMilliseconds(periodMilliseconds)));
        await changed.ReachAsync(atLeast);

        if (atLeast < 3)
        {
            await Task.Delay(150, Ct);
            Assert.Equal((atLeast, atLeast), (made.Seen, changed.Seen));
        }
    }

    [Theory]
    [InlineData(-2, 0)]
    [InlineData(0, -2)]
    [InlineData(4294967295, 0)]
    public async Task A_time_the_base_class_refuses_is_refused_and_changes_nothing(long dueMilliseconds, long periodMilliseconds)
    {
        var (due, period) = (TimeSpan.FromMilliseconds(dueMilliseconds), TimeSpan.FromMilliseconds(periodMilliseconds));
        Assert.Throws<ArgumentOutOfRangeException>(() => clock.CreateTimer(_ => { }, null, due, period));
        Assert.Throws<ArgumentNullException>(() => clock.CreateTimer(null!, null, Never, Never));

        var ticks = new Ticks();
        using var timer = clock.CreateTimer(ticks.Count, null, TimeSpan.FromMilliseconds(50), Never);
        Assert.Throws<ArgumentOutOfRangeException>(() => timer.Change(due, period));

        await ticks.ReachAsync(1);
    }

    /// <summary>The window is busy while the timer runs out, so the tick waits for its turn; then the same thread does away with the timer.</summary>
    [Theory]
    [InlineData("Dispose")]
    [InlineData("DisposeAsync")]
    [InlineData("Change")]
    public void A_tick_that_waited_for_its_turn_does_not_come_any_more(string how)
    {
        var ticks = new Ticks();
        ui.Run(() =>
        {
            var timer = MakeAndStayBusyUntilItsTickWaits(ticks);
            switch (how)
            {
                case "Dispose": timer.Dispose(); break;
                case "DisposeAsync": Assert.True(timer.DisposeAsync().IsCompletedSuccessfully); break;
                default: timer.Change(Never, Never); break;
            }
        });

        ui.Settle();
        Assert.Equal(0, ticks.Seen);
    }

    [Fact]
    public void After_its_end_it_cannot_be_set_again()
    {
        var timer = clock.CreateTimer(_ => { }, null, Never, Never);
        timer.Dispose();
        timer.Dispose();

        Assert.False(timer.Change(TimeSpan.Zero, Never));
    }

    [Fact]
    public void What_a_busy_window_missed_comes_once_and_not_in_a_heap()
    {
        var ticks = new Ticks();
        ui.Run(() =>
        {
            var timer = MakeAndStayBusyUntilItsTickWaits(ticks);
            Thread.Sleep(200);
            ui.Dispatcher.BeginInvoke(timer.Dispose); // Its turn comes after everything that waits by now, and before any later tick.
        });

        ui.Settle();
        Assert.Equal(1, ticks.Seen);
    }

    /// <summary>The shared services change their timer while they hold a lock that the callback takes too.</summary>
    [Fact]
    public async Task Changing_it_never_waits_for_the_window()
    {
        var gate = new Lock();
        var entered = new TaskCompletionSource();
        using var timer = clock.CreateTimer(_ => { }, null, Never, Never);
        var window = ui.Dispatcher.InvokeAsync(() =>
        {
            entered.SetResult();
            Thread.Sleep(50);
            lock (gate)
            {
            }
        });
        await entered.Task.WaitAsync(Soon, Ct);

        await Task.Run(
            () =>
            {
                lock (gate)
                {
                    timer.Change(TimeSpan.Zero, Never);
                    Thread.Sleep(100);
                    timer.Dispose();
                }
            },
            Ct).WaitAsync(Soon, Ct);

        await window.Task.WaitAsync(Soon, Ct);
    }

    [Fact]
    public async Task Ended_from_another_thread_it_waits_for_the_callback_at_work()
    {
        var entered = new TaskCompletionSource();
        var finished = false;
        var timer = clock.CreateTimer(
            _ =>
            {
                entered.SetResult();
                Thread.Sleep(100);
                finished = true;
            },
            null,
            TimeSpan.Zero,
            Never);
        await entered.Task.WaitAsync(Soon, Ct);

        await timer.DisposeAsync().AsTask().WaitAsync(Soon, Ct);

        Assert.True(finished);
    }

    [Fact]
    public async Task The_callback_keeps_the_context_of_whoever_made_the_timer()
    {
        var name = new AsyncLocal<string?> { Value = "yapan" };
        var seen = new TaskCompletionSource<string?>();
        using var timer = clock.CreateTimer(_ => seen.TrySetResult(name.Value), null, Never, Never);

        name.Value = "değiştiren";
        timer.Change(TimeSpan.Zero, Never);

        Assert.Equal("yapan", await seen.Task.WaitAsync(Soon, Ct));
    }

    [Fact]
    public async Task An_error_in_a_callback_does_not_end_a_timer_that_repeats()
    {
        var ticks = new Ticks();
        ui.Dispatcher.UnhandledException += (_, e) => e.Handled = true;
        using var timer = clock.CreateTimer(
            _ =>
            {
                ticks.Count(null);
                throw new InvalidOperationException("deneme");
            },
            null,
            TimeSpan.Zero,
            TimeSpan.FromMilliseconds(20));

        await ticks.ReachAsync(3);
    }

    [Fact]
    public void It_tells_the_time_of_the_computer()
    {
        Assert.InRange(clock.GetUtcNow(), DateTimeOffset.UtcNow.AddSeconds(-5), DateTimeOffset.UtcNow.AddSeconds(5));
        Assert.Equal(TimeZoneInfo.Local, clock.LocalTimeZone);
    }

    /// <summary>On the thread of the window; nothing but the tick is posted to it meanwhile.</summary>
    private ITimer MakeAndStayBusyUntilItsTickWaits(Ticks ticks)
    {
        var before = Volatile.Read(ref posted);
        var timer = clock.CreateTimer(ticks.Count, null, TimeSpan.FromMilliseconds(1), TimeSpan.FromMilliseconds(10));
        Assert.True(SpinWait.SpinUntil(() => Volatile.Read(ref posted) > before, Soon));
        return timer;
    }

    private sealed class Ticks
    {
        private int seen;

        public int Seen => Volatile.Read(ref seen);

        public void Count(object? state) => Interlocked.Increment(ref seen);

        public async Task ReachAsync(int count)
        {
            using var late = new CancellationTokenSource(Soon);
            while (Seen < count)
            {
                await Task.Delay(5, late.Token);
            }
        }
    }
}
