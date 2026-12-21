using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Api.Live;

/// <summary>
/// The live hub (issue 17, K4, K5) at <c>/api/live</c>. It has no method a client can call: it only sends, through
/// <see cref="LiveBroadcaster"/>. The connecting request has already passed the <c>/api</c> group's login policy (session,
/// approved device open to the user, login permission on its channel); here the connection learns who it is and what it
/// may see, and is registered for exactly that device, user and stamp. Without an identity or a standing session it is
/// cut at once.
/// </summary>
internal sealed partial class LiveHub(
    ILiveAccess access,
    IHttpContextAccessor accessor,
    LiveConnections connections,
    IOptionsMonitor<LiveOptions> options,
    TimeProvider clock,
    ILogger<LiveHub> logger) : Hub
{
    public override async Task OnConnectedAsync()
    {
        // The Identity module reads the session and the device cookie through the accessor; with long polling the hub
        // runs outside the request that opened the connection, so the connection's own request is handed over. Over
        // WebSockets the upgrade request is already there and is left alone: the setter would clear it for everything
        // that runs after in that request (review 17 engine M-2). Anything else that flowed in (under long polling, the
        // first poll's context, which Kestrel may reuse) is replaced (review 17 fix round N-1).
        var own = Context.GetHttpContext();
        if (!ReferenceEquals(accessor.HttpContext, own))
        {
            accessor.HttpContext = own;
        }

        // Taken before the read: an access change handled meanwhile leaves this connection behind, and the broadcaster
        // reads it again at its next turn (review 17 engine M-1).
        var epoch = connections.Epoch;
        var readAt = clock.GetUtcNow();
        var identity = await access.IdentifyAsync(Context.ConnectionAborted);
        var view = identity is null ? LiveAccess.SignedOut : await access.ReadAsync(identity, Context.ConnectionAborted);
        if (identity is null || !view.SignedIn)
        {
            Refused(logger, Context.ConnectionId);
            Context.Abort();
            return;
        }

        connections.Add(new LiveConnection(
            Context.ConnectionId, identity, Context, view, readAt, readAt + TimeSpan.FromHours(options.CurrentValue.MaxConnectionHours), epoch));
        Opened(logger, Context.ConnectionId, identity.UserId, identity.DeviceId, connections.Count);
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        if (connections.Remove(Context.ConnectionId))
        {
            Closed(logger, Context.ConnectionId, connections.Count);
        }

        await base.OnDisconnectedAsync(exception);
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Live connection {ConnectionId} opened for user {UserId} on device {DeviceId}; {Count} open.")]
    private static partial void Opened(ILogger logger, string connectionId, Guid userId, Guid deviceId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live connection {ConnectionId} closed; {Count} open.")]
    private static partial void Closed(ILogger logger, string connectionId, int count);

    [LoggerMessage(Level = LogLevel.Information, Message = "Live connection {ConnectionId} refused: no identity or no standing session.")]
    private static partial void Refused(ILogger logger, string connectionId);
}
