using System.Threading.Channels;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Api.Live;

/// <summary>
/// Sends the modules' live signals to the connections that may see them (issue 17, K4, K6, K8). <see cref="Publish"/> only
/// queues (bounded; when full, the topic's signals merge into one wide signal: nothing is lost, only precision) and never
/// throws, so a module calls it after its commit without waiting. One loop merges and paces the signals
/// (<see cref="LiveCoalescer"/>), refreshes each connection's view when it is older than the cache (one read per user and
/// device per turn), cuts the connections whose session no longer stands, and sends to the audience
/// (<see cref="LiveAudience"/>). An <see cref="LiveTopic.Access"/> signal reads every view again at once and is never sent;
/// every view is read again on the sweep anyway; a connection is cut at its maximum age. A failing connection is logged
/// and cut; the loop itself never dies. Every send writes one information line (topic, recipients of open, ids, wide).
/// </summary>
internal sealed partial class LiveBroadcaster : BackgroundService, ILiveSignals
{
    /// <summary>The loop wakes at least this often to look at the connections' ages.</summary>
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(1);

    private readonly IOptionsMonitor<LiveOptions> options;
    private readonly LiveConnections connections;
    private readonly IHubContext<LiveHub> hub;
    private readonly IServiceScopeFactory scopes;
    private readonly TimeProvider clock;
    private readonly ILogger<LiveBroadcaster> logger;
    private readonly Channel<Queued> queue;

    // What did not fit in the queue: each becomes one wide signal for every location, a person's own still for that person alone.
    private readonly HashSet<LiveLane> overflowed = [];
    private readonly Lock overflowGate = new();

    public LiveBroadcaster(
        IOptionsMonitor<LiveOptions> options,
        LiveConnections connections,
        IHubContext<LiveHub> hub,
        IServiceScopeFactory scopes,
        TimeProvider clock,
        ILogger<LiveBroadcaster> logger)
    {
        this.options = options;
        this.connections = connections;
        this.hub = hub;
        this.scopes = scopes;
        this.clock = clock;
        this.logger = logger;
        queue = Channel.CreateBounded<Queued>(new BoundedChannelOptions(Math.Max(1, options.CurrentValue.QueueCapacity))
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.Wait,
        });
    }

    public void Publish(LiveSignal signal, LivePace pace = LivePace.Normal)
    {
        try
        {
            if (!queue.Writer.TryWrite(new Queued(signal, pace)))
            {
                lock (overflowGate)
                {
                    overflowed.Add(LiveLane.Of(signal));
                }

                QueueFull(logger, signal.Topic);
            }
        }
        catch (Exception exception)
        {
            PublishFailed(logger, exception, signal.Topic);
        }
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        var coalescer = new LiveCoalescer(() => options.CurrentValue);
        var nextSweep = clock.GetUtcNow().AddSeconds(options.CurrentValue.SweepSeconds);
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                var now = clock.GetUtcNow();
                var wake = Earliest(now + Tick, coalescer.NextDue, nextSweep, connections.NextExpiry);
                await WaitAsync(wake - now, stoppingToken);

                now = clock.GetUtcNow();
                var accessChanged = Take(coalescer, now);
                if (accessChanged || now >= nextSweep)
                {
                    connections.Advance();
                    nextSweep = now.AddSeconds(options.CurrentValue.SweepSeconds);
                }

                // Every view read before the latest access change or sweep, also one a hub read while it was handled.
                var epoch = connections.Epoch;
                var behind = connections.All.Where(c => c.Epoch < epoch).ToList();
                if (behind.Count > 0)
                {
                    await RefreshAsync(behind, now, epoch, force: true, stoppingToken);
                }

                foreach (var old in connections.All.Where(c => c.ExpiresAt <= now))
                {
                    Cut(old, "it reached its maximum age");
                }

                foreach (var signal in coalescer.Drain(now))
                {
                    await SendAsync(signal, stoppingToken);
                }
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception exception)
            {
                LoopFailed(logger, exception);
                try
                {
                    await Task.Delay(Tick, clock, stoppingToken);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private static DateTimeOffset Earliest(DateTimeOffset first, params DateTimeOffset?[] others) =>
        others.Aggregate(first, (earliest, other) => other is { } value && value < earliest ? value : earliest);

    private async Task WaitAsync(TimeSpan delay, CancellationToken stoppingToken)
    {
        if (delay <= TimeSpan.Zero)
        {
            return;
        }

        using var timeout = new CancellationTokenSource(delay, clock);
        using var either = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken, timeout.Token);
        try
        {
            await queue.Reader.WaitToReadAsync(either.Token);
        }
        catch (OperationCanceledException) when (!stoppingToken.IsCancellationRequested)
        {
            // The time came.
        }
    }

    /// <summary>Moves the queued signals into the coalescer; true when one of them was about access.</summary>
    private bool Take(LiveCoalescer coalescer, DateTimeOffset now)
    {
        var accessChanged = false;
        while (queue.Reader.TryRead(out var queued))
        {
            if (queued.Signal.Topic == LiveTopic.Access)
            {
                accessChanged = true;
            }
            else
            {
                coalescer.Add(queued.Signal, queued.Pace, now);
            }
        }

        LiveLane[] lost;
        lock (overflowGate)
        {
            lost = [.. overflowed];
            overflowed.Clear();
        }

        foreach (var lane in lost)
        {
            if (lane.Topic == LiveTopic.Access)
            {
                accessChanged = true;
            }
            else
            {
                coalescer.Add(LiveSignal.Everything(lane.Topic) with { OnlyUserId = lane.OnlyUserId }, LivePace.Normal, now);
            }
        }

        return accessChanged;
    }

    private async Task SendAsync(LiveSignal signal, CancellationToken stoppingToken)
    {
        var now = clock.GetUtcNow();
        var epoch = connections.Epoch;
        var open = connections.All;
        await RefreshAsync(open, now, epoch, force: false, stoppingToken);

        // A view that could not be read fresh does not receive (fail closed); it is read again next time.
        var fresh = now.AddSeconds(-options.CurrentValue.AccessCacheSeconds);
        var recipients = open.Where(c => connections.Contains(c.Id) && c.ReadAt >= fresh && LiveAudience.Receives(signal, c.Identity.UserId, c.Access)).ToList();
        await Task.WhenAll(recipients.Select(c => SendOneAsync(c, signal)));
        Sent(logger, signal.Topic, recipients.Count, open.Count, signal.ProductIds.Count + signal.BinIds.Count, signal.Wide);
    }

    private async Task SendOneAsync(LiveConnection connection, LiveSignal signal)
    {
        // A connection that does not take the message in time is cut like a failing one, so it never holds the loop
        // (review 17 engine M-3).
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(options.CurrentValue.SendTimeoutSeconds), clock);
            await hub.Clients.Client(connection.Id).SendAsync(LiveWire.ChangedMethod, signal, timeout.Token);
        }
        catch (Exception exception)
        {
            SendFailed(logger, exception, connection.Id);
            Cut(connection, "sending to it failed");
        }
    }

    /// <summary>
    /// Reads again the views older than the cache (all of them when <paramref name="force"/>), once per user, device,
    /// stamp and desktop session, and cuts the connections whose session no longer stands.
    /// </summary>
    private async Task RefreshAsync(IReadOnlyList<LiveConnection> open, DateTimeOffset now, long epoch, bool force, CancellationToken stoppingToken)
    {
        var stale = now.AddSeconds(-options.CurrentValue.AccessCacheSeconds);
        foreach (var group in open.Where(c => force || c.ReadAt < stale).GroupBy(c => c.Identity))
        {
            LiveAccess view;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                view = await scope.ServiceProvider.GetRequiredService<ILiveAccess>().ReadAsync(group.Key, stoppingToken);
            }
            catch (Exception exception) when (exception is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
            {
                ReadFailed(logger, exception, group.Key.UserId);

                // Counted as tried in this epoch with its old view and time: it still receives nothing once that is old (fail
                // closed), and is tried again at the sweep or a send, not on every turn of a database outage (review 17 fix
                // round N-8).
                foreach (var connection in group)
                {
                    connection.Update(connection.Access, connection.ReadAt, epoch);
                }

                continue;
            }

            foreach (var connection in group)
            {
                if (view.SignedIn)
                {
                    connection.Update(view, now, epoch);
                }
                else
                {
                    Cut(connection, "its session no longer stands");
                }
            }
        }
    }

    private void Cut(LiveConnection connection, string reason)
    {
        if (!connections.Remove(connection.Id))
        {
            return;
        }

        try
        {
            connection.Abort();
        }
        catch (Exception exception)
        {
            SendFailed(logger, exception, connection.Id);
        }

        CutLog(logger, connection.Id, connection.Identity.UserId, reason);
    }

    private sealed record Queued(LiveSignal Signal, LivePace Pace);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live {Topic} sent to {Recipients} of {Open} open connections; {Ids} ids, wide {Wide}.")]
    private static partial void Sent(ILogger logger, LiveTopic topic, int recipients, int open, int ids, bool wide);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live connection {ConnectionId} of user {UserId} cut: {Reason}.")]
    private static partial void CutLog(ILogger logger, string connectionId, Guid userId, string reason);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The live queue is full; {Topic} signals merge into one wide signal.")]
    private static partial void QueueFull(ILogger logger, LiveTopic topic);

    [LoggerMessage(Level = LogLevel.Error, Message = "Publishing a live {Topic} signal failed.")]
    private static partial void PublishFailed(ILogger logger, Exception exception, LiveTopic topic);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Sending to live connection {ConnectionId} failed.")]
    private static partial void SendFailed(ILogger logger, Exception exception, string connectionId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Reading what user {UserId}'s live connections may see failed; they receive nothing until it is read.")]
    private static partial void ReadFailed(ILogger logger, Exception exception, Guid userId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The live broadcaster's loop failed; it goes on.")]
    private static partial void LoopFailed(ILogger logger, Exception exception);
}
