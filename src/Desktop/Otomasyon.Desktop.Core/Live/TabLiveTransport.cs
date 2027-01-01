using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Core.Live;

/// <summary>
/// One tab's share of its workspace's live connection (ADR 0036). While the tab is shown, its screens hear what they would in a browser. While it is
/// hidden or its workspace is locked they hear nothing; shown again, they read once what they missed, and nothing when they missed nothing, so
/// walking through the tabs costs no request.
/// </summary>
internal sealed class TabLiveTransport : ILiveTransport, IDisposable
{
    private readonly WorkspaceLive line;
    private readonly TimeProvider clock;
    private readonly ITimer timer;
    private bool started;
    private bool shown;
    private bool missed;

    // What LiveUpdates above this transport goes by when it decides whether to read: it reads on every connect but the first, on the first too when
    // that took several tries, and it drops a Resumed that comes within MergeWindow of its last read.
    private bool metBefore;
    private DateTimeOffset? readAt;

    public TabLiveTransport(WorkspaceLive line, TimeProvider clock)
    {
        this.line = line;
        this.clock = clock;
        timer = clock.CreateTimer(_ => ReadWhatWasMissed(), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    public event Action? Resumed;

    /// <summary>As the screens of this tab were last told.</summary>
    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    /// <summary>Cut or stopped: what happens now will not come over it. One that is being made is there in a moment.</summary>
    private bool LineIsAway => line.State is LiveConnectionState.Reconnecting or LiveConnectionState.Disconnected;

    public Task StartAsync()
    {
        if (!started)
        {
            started = true;
            line.Received += OnReceived;
            line.StateChanged += OnStateChanged;
        }

        metBefore = false;
        readAt = null;
        missed = false;
        Show(shown);
        return Task.CompletedTask;
    }

    public Task StopAsync()
    {
        Leave();
        if (State != LiveConnectionState.Disconnected)
        {
            State = LiveConnectionState.Disconnected;
            StateChanged?.Invoke();
        }

        return Task.CompletedTask;
    }

    /// <summary>Whether the tab is the one a person sees.</summary>
    public void Show(bool show)
    {
        shown = show;
        if (!started)
        {
            return;
        }

        if (shown)
        {
            CatchUp();
        }
        else if (LineIsAway)
        {
            // What happens until the connection is back passes it by. The same goes for a page that is built behind meanwhile: it has read before that,
            // or in vain, as a locked workspace may have no session.
            missed = true;
        }
    }

    public void Dispose()
    {
        Leave();
        timer.Dispose();
    }

    private void Leave()
    {
        started = false;
        line.Received -= OnReceived;
        line.StateChanged -= OnStateChanged;
    }

    private void OnReceived(LiveSignal signal)
    {
        if (shown)
        {
            Received?.Invoke(signal);
        }
        else
        {
            missed = true;
        }
    }

    private void OnStateChanged() => Show(shown);

    private void CatchUp()
    {
        if (State != line.State)
        {
            State = line.State;
            var reads = metBefore && State == LiveConnectionState.Connected;
            metBefore |= State is LiveConnectionState.Connected or LiveConnectionState.Reconnecting;
            StateChanged?.Invoke();
            if (reads)
            {
                missed = false;
                readAt = clock.GetUtcNow();
            }
        }

        if (State == LiveConnectionState.Connecting)
        {
            // Its outcome is near, and a connect makes the screens read by itself: asked now, they would read twice. But a server that takes the
            // connection and stays silent can leave it like this for minutes: they wait no longer than the time in which two reads count as one.
            timer.Change(LiveUpdates.MergeWindow, Timeout.InfiniteTimeSpan);
            return;
        }

        ReadWhatWasMissed();
    }

    private void ReadWhatWasMissed()
    {
        if (!shown || !started || !missed)
        {
            return;
        }

        var wait = readAt + LiveUpdates.MergeWindow - clock.GetUtcNow();
        if (wait > TimeSpan.Zero)
        {
            // Dropped if it came now, and the screens would go on with what is out of date.
            timer.Change(wait.Value, Timeout.InfiniteTimeSpan);
            return;
        }

        // Until a connection that is being made is there, more may pass the screens by.
        missed = State == LiveConnectionState.Connecting;
        Resumed?.Invoke();
        // Taken last, so it is never before the time LiveUpdates took for the same read.
        readAt = clock.GetUtcNow();
    }
}
