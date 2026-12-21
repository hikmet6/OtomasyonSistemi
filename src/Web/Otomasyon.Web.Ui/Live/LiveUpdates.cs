using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Web.Ui.Live;

/// <summary>
/// The screens' side of live updates (issue 17, K9, K10): started for the signed-in user by the layout, it hands each
/// signal to the subscribers of its topic. Missed signals are not replayed: after a reconnect, or when the app comes back
/// to the foreground, every subscribed topic gets one wide signal ("read again"). A reconnect always does, since a read
/// made before the hub was back can miss what came in meanwhile; a return to the foreground just after a refresh adds none
/// (review 17 platform I-4).
/// <see cref="LiveTopic.Access"/> is the server's own business and never reaches a screen. One subscriber's failure does
/// not keep the signal from the others.
/// </summary>
public sealed class LiveUpdates : IDisposable
{
    /// <summary>A return to the foreground this soon after a refresh adds none.</summary>
    public static readonly TimeSpan MergeWindow = TimeSpan.FromSeconds(2);

    private readonly ILiveTransport transport;
    private readonly TimeProvider clock;
    private readonly Lock gate = new();
    private readonly List<Subscription> subscriptions = [];
    private string? userKey;
    private bool connectedOnce;
    private bool retried;
    private DateTimeOffset? refreshedAt;

    public LiveUpdates(ILiveTransport transport, TimeProvider? clock = null)
    {
        this.transport = transport;
        this.clock = clock ?? TimeProvider.System;
        StateSince = this.clock.GetUtcNow();
        transport.Received += OnReceived;
        transport.StateChanged += OnStateChanged;
        transport.Resumed += OnResumed;
    }

    /// <summary>Raised on every change of <see cref="State"/>.</summary>
    public event Action? StateChanged;

    /// <summary>False on a host without a live connection: the screens then read on Yenile only, and nothing says "cut".</summary>
    public bool IsAvailable => transport.IsAvailable;

    public LiveConnectionState State => transport.State;

    /// <summary>When <see cref="State"/> last changed (the status mark waits a while before it shows a cut).</summary>
    public DateTimeOffset StateSince { get; private set; }

    /// <summary>Starts the connection for this user; again for the same user changes nothing, another user stops the first.</summary>
    public Task StartAsync(string userKey)
    {
        if (userKey == this.userKey)
        {
            return Task.CompletedTask;
        }

        Stop();
        this.userKey = userKey;
        connectedOnce = false;
        retried = false;
        refreshedAt = null;
        return transport.StartAsync();
    }

    /// <summary>Stops the connection (signed out); the screens' subscriptions stay for the next start.</summary>
    public void Stop()
    {
        if (userKey is null)
        {
            return;
        }

        userKey = null;
        _ = transport.StopAsync();
    }

    /// <summary>Hands the signals of these topics to the handler until the returned subscription is disposed.</summary>
    public IDisposable Subscribe(IReadOnlyCollection<LiveTopic> topics, Func<LiveSignal, Task> handler)
    {
        var subscription = new Subscription(this, [.. topics.Where(t => t != LiveTopic.Access)], handler);
        lock (gate)
        {
            subscriptions.Add(subscription);
        }

        return subscription;
    }

    public void Dispose()
    {
        transport.Received -= OnReceived;
        transport.StateChanged -= OnStateChanged;
        transport.Resumed -= OnResumed;
        lock (gate)
        {
            subscriptions.Clear();
        }
    }

    private void OnReceived(LiveSignal signal)
    {
        if (signal.Topic != LiveTopic.Access)
        {
            _ = DispatchAsync(signal);
        }
    }

    private void OnStateChanged()
    {
        StateSince = clock.GetUtcNow();
        if (State == LiveConnectionState.Reconnecting)
        {
            retried = true;
        }

        if (State == LiveConnectionState.Connected)
        {
            // The first connect refreshes too when it needed retries: the screens read while the server was away (review 17
            // fix round N-4).
            if (connectedOnce || retried)
            {
                RefreshAll(always: true);
            }

            connectedOnce = true;
        }

        StateChanged?.Invoke();
    }

    private void OnResumed() => RefreshAll(always: false);

    /// <summary>One wide signal per subscribed topic: what was missed while cut is read again (no replay).</summary>
    private void RefreshAll(bool always)
    {
        var now = clock.GetUtcNow();
        if (!always && refreshedAt is { } last && now - last < MergeWindow)
        {
            return;
        }

        refreshedAt = now;
        foreach (var topic in Snapshot().SelectMany(s => s.Topics).Distinct())
        {
            _ = DispatchAsync(LiveSignal.Everything(topic));
        }
    }

    private async Task DispatchAsync(LiveSignal signal)
    {
        foreach (var subscription in Snapshot().Where(s => s.Topics.Contains(signal.Topic)))
        {
            try
            {
                await subscription.Handler(signal);
            }
            catch (Exception)
            {
                // A screen's failure is its own (it shows its own error); the other screens still hear the signal.
            }
        }
    }

    private Subscription[] Snapshot()
    {
        lock (gate)
        {
            return [.. subscriptions];
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (gate)
        {
            subscriptions.Remove(subscription);
        }
    }

    private sealed class Subscription(LiveUpdates owner, HashSet<LiveTopic> topics, Func<LiveSignal, Task> handler) : IDisposable
    {
        public HashSet<LiveTopic> Topics { get; } = topics;

        public Func<LiveSignal, Task> Handler { get; } = handler;

        public void Dispose() => owner.Remove(this);
    }
}
