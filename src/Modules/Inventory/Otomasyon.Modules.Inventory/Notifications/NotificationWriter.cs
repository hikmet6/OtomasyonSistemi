using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>
/// Writes the stored notifications (T2-13) in the transaction of their event, on the request's own context. Whoever owns the
/// transaction calls <see cref="Clear"/> at the start of every attempt, <see cref="SaveAsync"/> as its last write before the
/// commit and <see cref="Publish"/> after it; what happens in between only adds.
/// <para>
/// A row's sequence is the highest of its document, kind and location plus one, and has to be read before the state that decides
/// whether to write: whoever wrote meanwhile then breaks <see cref="NotificationModel.SequenceIndex"/> instead of telling twice.
/// <see cref="AddNextAsync"/> reads it itself and is for a caller that holds the document's row locked; without that lock,
/// <see cref="LastSequencesAsync"/> comes first, then the state, then <see cref="Add"/>.
/// </para>
/// </summary>
internal sealed partial class NotificationWriter(
    InventoryDbContext db, ICurrentUser user, TimeProvider clock, ILiveSignals live, ILogger<NotificationWriter> logger)
{
    private readonly List<Notification> waiting = [];
    private readonly HashSet<Guid> told = [];

    /// <summary>Those of them where goods arrived for an order.</summary>
    private readonly HashSet<Guid> arrivals = [];

    /// <summary>Forgets what an attempt that was not committed added.</summary>
    public void Clear()
    {
        waiting.Clear();
        told.Clear();
        arrivals.Clear();
    }

    /// <summary>The highest sequence each document has of the kind at the location; a document without one is not named.</summary>
    public async Task<Dictionary<(Guid DocumentId, Guid BranchId), int>> LastSequencesAsync(
        NotificationKind kind, IReadOnlyCollection<Guid> documentIds, CancellationToken cancellationToken)
    {
        var last = new Dictionary<(Guid DocumentId, Guid BranchId), int>();
        foreach (var chunk in documentIds.Distinct().Chunk(1000))
        {
            var rows = await db.Notifications
                .Where(n => n.Kind == kind && chunk.Contains(n.DocumentId))
                .GroupBy(n => new { n.DocumentId, n.BranchId })
                .Select(g => new { g.Key.DocumentId, g.Key.BranchId, Sequence = g.Max(n => n.Sequence) })
                .ToListAsync(cancellationToken);
            foreach (var row in rows)
            {
                last[(row.DocumentId, row.BranchId)] = row.Sequence;
            }
        }

        return last;
    }

    /// <summary>Adds a notification under a sequence that was read before the state that asks for it.</summary>
    public void Add(NotificationKind kind, Guid branchId, DocumentRef document, int sequence, Guid? movementId = null) =>
        waiting.Add(new Notification
        {
            Kind = kind,
            BranchId = branchId,
            DocumentKind = document.Kind,
            DocumentId = document.Id,
            Sequence = sequence,
            MovementId = movementId,
        });

    /// <summary>Adds the next notification of a document whose row the caller holds locked.</summary>
    public async Task AddNextAsync(
        NotificationKind kind, Guid branchId, DocumentRef document, CancellationToken cancellationToken, Guid? movementId = null)
    {
        var last = await LastSequencesAsync(kind, [document.Id], cancellationToken);
        Add(kind, branchId, document, last.GetValueOrDefault((document.Id, branchId)) + 1, movementId);
    }

    /// <summary>Writes what was added, in the order of the documents: two writers of the same ones meet at the first of them.</summary>
    public async Task SaveAsync(CancellationToken cancellationToken)
    {
        if (waiting.Count == 0)
        {
            return;
        }

        var (at, by) = (clock.GetUtcNow(), user.UserId);
        foreach (var row in waiting.OrderBy(n => n.DocumentId))
        {
            (row.CreatedAt, row.CreatedBy) = (at, by);
            db.Notifications.Add(row);
            told.Add(row.BranchId);
            if (row.Kind == NotificationKind.ArrivedGoods)
            {
                arrivals.Add(row.BranchId);
            }
        }

        waiting.Clear();
        await db.SaveChangesAsync(cancellationToken);
    }

    /// <summary>
    /// Tells the locations of what was saved; only after the commit. One signal, which names no document: whoever hears it asks
    /// for what is theirs. Goods that arrived for an order change the orders that are to be seen to, so their topic is told as well: who
    /// sees no stock hears of nothing else that the entry changed. Never throws, the event stands.
    /// </summary>
    public void Publish(LivePace pace = LivePace.Normal)
    {
        if (told.Count == 0)
        {
            return;
        }

        try
        {
            live.Publish(new LiveSignal(LiveTopic.Notifications, [], [], [.. told]), pace);
            if (arrivals.Count > 0)
            {
                live.Publish(new LiveSignal(LiveTopic.Reservations, [], [], [.. arrivals]), pace);
            }
        }
        catch (Exception exception) // A live signal never undoes a committed event.
        {
            PublishFailed(logger, exception);
        }

        Clear();
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The live signal of new notifications was not published.")]
    private static partial void PublishFailed(ILogger logger, Exception exception);
}
