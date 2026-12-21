using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.Api.Live;

/// <summary>
/// One open live connection (issue 17, K5): for this device, this user and this security stamp only. Its view of what it
/// may see (<see cref="Access"/>) is replaced as a whole by the broadcaster, which also cuts it through its context.
/// <see cref="Epoch"/> is the access epoch (<see cref="LiveConnections.Epoch"/>) taken before the view was read: a view read
/// before the latest access change or sweep is read again at the broadcaster's next turn.
/// </summary>
internal sealed class LiveConnection(
    string id, LiveIdentity identity, HubCallerContext context, LiveAccess access, DateTimeOffset readAt, DateTimeOffset expiresAt, long epoch)
{
    private volatile View view = new(access, readAt, epoch);

    public string Id { get; } = id;

    public LiveIdentity Identity { get; } = identity;

    /// <summary>When the connection is cut however valid it stays (K6.4).</summary>
    public DateTimeOffset ExpiresAt { get; } = expiresAt;

    public LiveAccess Access => view.Access;

    /// <summary>When <see cref="Access"/> was read.</summary>
    public DateTimeOffset ReadAt => view.ReadAt;

    /// <summary>The access epoch the view was read in.</summary>
    public long Epoch => view.Epoch;

    public void Update(LiveAccess access, DateTimeOffset readAt, long epoch) => view = new View(access, readAt, epoch);

    public void Abort() => context.Abort();

    private sealed record View(LiveAccess Access, DateTimeOffset ReadAt, long Epoch);
}

/// <summary>The open live connections of this server (one process, ADR 0006).</summary>
internal sealed class LiveConnections
{
    private readonly ConcurrentDictionary<string, LiveConnection> open = new(StringComparer.Ordinal);
    private long epoch;

    /// <summary>
    /// Grows on every access change and sweep (review 17 engine M-1): a hub that read a view while one was handled sees the
    /// older value, so its connection is read again at the next turn instead of counting as fresh for the cache time.
    /// </summary>
    public long Epoch => Interlocked.Read(ref epoch);

    /// <summary>Starts a new access epoch; returns it.</summary>
    public long Advance() => Interlocked.Increment(ref epoch);

    public int Count => open.Count;

    public IReadOnlyList<LiveConnection> All => [.. open.Values];

    /// <summary>The earliest maximum age among the open connections; null when none is open.</summary>
    public DateTimeOffset? NextExpiry => open.IsEmpty ? null : open.Values.Min(c => c.ExpiresAt);

    public void Add(LiveConnection connection) => open[connection.Id] = connection;

    public bool Remove(string id) => open.TryRemove(id, out _);

    public bool Contains(string id) => open.ContainsKey(id);
}
