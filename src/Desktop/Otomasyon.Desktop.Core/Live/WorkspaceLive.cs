using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Http;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Desktop.Core.Live;

/// <summary>
/// The one live connection of a workspace (ADR 0036), for its own services and for every tab's <see cref="TabLiveTransport"/>. Each start makes a new
/// connection in the name of the session that is there then. A connection raises its events on any thread; they are handed over to the UI thread,
/// where whatever an earlier connection still had on its way is dropped.
/// </summary>
internal sealed class WorkspaceLive(Func<ILiveConnection> connect, IUiThread ui) : ILiveTransport
{
    /// <summary>A computer that slept or lost its network does not say for how long, and even a moment can have cut the connection without a word.</summary>
    private static readonly TimeSpan LongAway = TimeSpan.MaxValue;

    private ILiveConnection? connection;

    public event Action<LiveSignal>? Received;

    public event Action? StateChanged;

    /// <summary>Never raised: a connection that was away comes back by connecting again.</summary>
    public event Action? Resumed
    {
        add { }
        remove { }
    }

    public LiveConnectionState State { get; private set; } = LiveConnectionState.Disconnected;

    public Task StartAsync()
    {
        if (connection is not null)
        {
            return Task.CompletedTask;
        }

        var started = connection = connect();
        var order = new Lock();
        started.Received += signal => Hand(started, () => Received?.Invoke(signal));
        started.StateChanged += () =>
        {
            // Two changes can come in on two threads at once. Read and handed over in one go, the last one to arrive is the state there is.
            lock (order)
            {
                var state = started.State;
                Hand(started, () => Become(state));
            }
        };
        // Now, and not when the connection's own word has come through: whoever is shown next has to know that the answer is near.
        Become(LiveConnectionState.Connecting);
        return started.StartAsync();
    }

    public Task StopAsync()
    {
        if (connection is not { } stopped)
        {
            return Task.CompletedTask;
        }

        connection = null;
        // Before anybody hears of it: a listener that throws would leave it connected.
        var stopping = stopped.StopAsync();
        Become(LiveConnectionState.Disconnected);
        return stopping;
    }

    /// <summary>The computer was away and is back. Nothing happens while there is no connection: a locked workspace has none.</summary>
    public Task BackAgainAsync() => connection?.BackInForegroundAsync(LongAway) ?? Task.CompletedTask;

    private void Hand(ILiveTransport from, Action news) => ui.Post(() =>
    {
        if (ReferenceEquals(from, connection))
        {
            news();
        }
    });

    private void Become(LiveConnectionState state)
    {
        if (State != state)
        {
            State = state;
            StateChanged?.Invoke();
        }
    }
}
