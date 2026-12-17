using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Api.Live;

/// <summary>
/// One open live connection (issue 17, K5): for this device, this user and this security stamp only. Its view of what it
/// may see (<see cref="Access"/>) is replaced as a whole by the broadcaster, which also cuts it through its context.
/// </summary>
internal sealed class LiveConnection(string id, LiveIdentity identity, HubCallerContext context, LiveAccess access, DateTimeOffset connectedAt, DateTimeOffset expiresAt)
{
    private volatile View view = new(access, connectedAt);

    public string Id { get; } = id;

    public LiveIdentity Identity { get; } = identity;

    public DateTimeOffset ConnectedAt { get; } = connectedAt;

    /// <summary>When the connection is cut however valid it stays (K6.4).</summary>
    public DateTimeOffset ExpiresAt { get; } = expiresAt;

    public LiveAccess Access => view.Access;

    /// <summary>When <see cref="Access"/> was read.</summary>
    public DateTimeOffset ReadAt => view.ReadAt;

    public void Update(LiveAccess access, DateTimeOffset readAt) => view = new View(access, readAt);

    public void Abort() => context.Abort();

    private sealed record View(LiveAccess Access, DateTimeOffset ReadAt);
}

/// <summary>The open live connections of this server (one process, ADR 0006).</summary>
internal sealed class LiveConnections
{
    private readonly ConcurrentDictionary<string, LiveConnection> open = new(StringComparer.Ordinal);

    public int Count => open.Count;

    public IReadOnlyList<LiveConnection> All => [.. open.Values];

    /// <summary>The earliest maximum age among the open connections; null when none is open.</summary>
    public DateTimeOffset? NextExpiry => open.IsEmpty ? null : open.Values.Min(c => c.ExpiresAt);

    public void Add(LiveConnection connection) => open[connection.Id] = connection;

    public bool Remove(string id) => open.TryRemove(id, out _);

    public bool Contains(string id) => open.ContainsKey(id);
}
