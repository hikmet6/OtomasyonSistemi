using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// A screen's refresh on live signals (issue 17, K9): a relevant signal is queued, and a burst becomes one
/// <c>refresh</c> after <c>delay</c> of quiet, or at <c>maxWait</c> after the first signal however steady the stream. A
/// signal during a refresh makes one more after it, never two at once. A failed refresh is left for the next signal (the
/// screen shows its own error). Disposing (leaving the screen) ends the subscription and drops what was pending.
/// </summary>
public sealed class LiveRefresher : IDisposable
{
    public static readonly TimeSpan DefaultDelay = TimeSpan.FromMilliseconds(300);
    public static readonly TimeSpan DefaultMaxWait = TimeSpan.FromSeconds(2);

    private readonly Func<LiveSignal, bool> relevant;
    private readonly Func<Task> refresh;
    private readonly TimeProvider clock;
    private readonly TimeSpan delay;
    private readonly TimeSpan maxWait;
    private readonly IDisposable subscription;
    private readonly ITimer timer;
    private readonly Lock gate = new();
    private DateTimeOffset? firstQueued;
    private bool running;
    private bool again;
    private bool disposed;
    private Task idle = Task.CompletedTask;

    public LiveRefresher(
        LiveUpdates live,
        IReadOnlyCollection<LiveTopic> topics,
        Func<LiveSignal, bool> relevant,
        Func<Task> refresh,
        TimeProvider? clock = null,
        TimeSpan? delay = null,
        TimeSpan? maxWait = null)
    {
        this.relevant = relevant;
        this.refresh = refresh;
        this.clock = clock ?? TimeProvider.System;
        this.delay = delay ?? DefaultDelay;
        this.maxWait = maxWait ?? DefaultMaxWait;
        timer = this.clock.CreateTimer(_ => Fire(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        subscription = live.Subscribe(topics, OnSignal);
    }

    /// <summary>The refresh on its way, if any (tests wait for it).</summary>
    public Task Idle()
    {
        lock (gate)
        {
            return idle;
        }
    }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
            {
                return;
            }

            disposed = true;
            firstQueued = null;
        }

        subscription.Dispose();
        timer.Dispose();
    }

    private Task OnSignal(LiveSignal signal)
    {
        if (!relevant(signal))
        {
            return Task.CompletedTask;
        }

        lock (gate)
        {
            if (disposed)
            {
                return Task.CompletedTask;
            }

            if (running)
            {
                again = true;
                return Task.CompletedTask;
            }

            Queue();
        }

        return Task.CompletedTask;
    }

    // Under the lock: due after the quiet delay, but never later than the longest wait from the first queued signal.
    private void Queue()
    {
        var now = clock.GetUtcNow();
        firstQueued ??= now;
        var due = Min(now + delay, firstQueued.Value + maxWait);
        timer.Change(Max(due - now, TimeSpan.Zero), Timeout.InfiniteTimeSpan);
    }

    private void Fire()
    {
        lock (gate)
        {
            if (disposed || running || firstQueued is null)
            {
                return;
            }

            firstQueued = null;
            running = true;
        }

        // Started outside the lock: a refresh may finish at once, or raise a signal of its own.
        var run = RunAsync();
        lock (gate)
        {
            idle = run;
        }
    }

    private async Task RunAsync()
    {
        try
        {
            await refresh();
        }
        catch (Exception)
        {
            // Left for the next signal: the screen keeps its own error text.
        }

        lock (gate)
        {
            running = false;
            if (again && !disposed)
            {
                again = false;
                Queue();
            }
        }
    }

    private static DateTimeOffset Min(DateTimeOffset a, DateTimeOffset b) => a < b ? a : b;

    private static TimeSpan Max(TimeSpan a, TimeSpan b) => a > b ? a : b;
}
