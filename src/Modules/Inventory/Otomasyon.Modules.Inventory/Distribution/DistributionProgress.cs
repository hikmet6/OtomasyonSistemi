using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>An order of a list with what the list has of it and what was delivered of it while the list was open, by product.</summary>
internal sealed record ProgressOrder(
    Guid OrderId, IReadOnlyList<DistributionListLine> Lines, IReadOnlyDictionary<Guid, decimal> Delivered, IReadOnlyList<DeliveryNote> Slips, DateTimeOffset? CancelledAt)
{
    public DistributionState State { get; } = DistributionListRules.StateOf(Lines.Select(l => (l.Quantity, Delivered.GetValueOrDefault(l.ProductId))), CancelledAt is not null);

    public bool IsCancelled => CancelledAt is not null;

    /// <summary>When the last thing the list says of it happened; null when nothing did.</summary>
    public DateTimeOffset? LastAt => Slips.Select(n => (DateTimeOffset?)n.CreatedAt).Append(CancelledAt).Max();

    /// <summary>Nothing of it is to come any more, whatever the order wants: all of it was delivered, or the order was cancelled.</summary>
    public bool IsDone => IsCancelled || State == DistributionState.Delivered;

    /// <summary>The products of which the list has more than was delivered.</summary>
    public IEnumerable<Guid> Undelivered => Lines.Where(l => Delivered.GetValueOrDefault(l.ProductId) < l.Quantity).Select(l => l.ProductId);
}

/// <summary>
/// Reads what became of the orders of lists (T2-09, K7): never stored, but read from the slips written while the list was open
/// (<see cref="DistributionListRules.IsWithin"/>) and the ledger under them. A slip whose movement was undone by the time the list
/// was closed gave nothing out; one undone later did, as far as the list goes. So does a cancellation: later ones do not count.
/// <para>
/// Only goods out of the order's own areas are the list's; what the counter gave from a shelf (K17) never was on the vehicle. Goods
/// picked for the order after the list was made lie in the same areas and cannot be told from it: given out, they count.
/// </para>
/// </summary>
internal static class DistributionProgress
{
    /// <summary>The orders of the lists in their places. A fixed number of queries; plain reads, which take no lock.</summary>
    public static async Task<Dictionary<Guid, IReadOnlyList<ProgressOrder>>> ReadAsync(
        InventoryDbContext db, IReadOnlyCollection<DistributionList> lists, CancellationToken cancellationToken)
    {
        if (lists.Count == 0)
        {
            return [];
        }

        // Asked for by the lists and never by the ids found, which may be thousands. Named here: an expression cannot use the
        // context's own names for these tables.
        var listIds = lists.Select(l => l.Id).ToList();
        var oldest = lists.Min(l => l.CreatedAt);
        IQueryable<DistributionListOrder> onLists = db.DistributionListOrders.AsNoTracking().Where(o => listIds.Contains(o.ListId));
        IQueryable<DeliveryNote> written = db.DeliveryNotes.AsNoTracking().Where(n => n.CreatedAt > oldest && onLists.Any(o => o.OrderId == n.OrderId));
        var rows = await onLists.OrderBy(o => o.Position).ToListAsync(cancellationToken);
        var lines = (await db.DistributionListLines.AsNoTracking().Where(l => listIds.Contains(l.ListId)).ToListAsync(cancellationToken))
            .ToLookup(l => (l.ListId, l.OrderId));
        var cancelled = await db.CustomerOrders.AsNoTracking().Where(o => o.CancelledAt != null && onLists.Any(r => r.OrderId == o.Id))
            .ToDictionaryAsync(o => o.Id, o => o.CancelledAt!.Value, cancellationToken);
        var slips = await written.OrderBy(n => n.CreatedAt).ThenBy(n => n.Code).ToListAsync(cancellationToken);
        var undone = await db.StockMovements.AsNoTracking().Where(m => m.ReversesMovementId != null && written.Any(n => n.MovementId == m.ReversesMovementId))
            .ToDictionaryAsync(m => m.ReversesMovementId!.Value, m => m.CreatedAt, cancellationToken);
        var given = (await db.StockMovementLines.AsNoTracking().Where(l => l.FromDocumentId != Guid.Empty && written.Any(n => n.MovementId == l.MovementId))
            .GroupBy(l => new { l.MovementId, l.ProductId })
            .Select(g => new { g.Key.MovementId, g.Key.ProductId, Quantity = g.Sum(l => l.Quantity) })
            .ToListAsync(cancellationToken)).ToLookup(g => g.MovementId);
        var slipsOf = slips.ToLookup(n => n.OrderId!.Value);
        var ofList = rows.ToLookup(r => r.ListId);

        return lists.ToDictionary(l => l.Id, list => (IReadOnlyList<ProgressOrder>)[.. ofList[list.Id].Select(row =>
        {
            List<DeliveryNote> own = [.. slipsOf[row.OrderId].Where(n => given.Contains(n.MovementId) && DistributionListRules.IsWithin(n.CreatedAt, list.CreatedAt, list.ClosedAt)
                && (!undone.TryGetValue(n.MovementId, out var at) || DistributionListRules.IsAfter(at, list.ClosedAt)))];
            return new ProgressOrder(
                row.OrderId,
                [.. lines[(list.Id, row.OrderId)]],
                own.SelectMany(n => given[n.MovementId]).GroupBy(g => g.ProductId).ToDictionary(g => g.Key, g => g.Sum(m => m.Quantity)),
                own,
                cancelled.TryGetValue(row.OrderId, out var when) && !DistributionListRules.IsAfter(when, list.ClosedAt) ? when : null);
        })]);
    }
}
