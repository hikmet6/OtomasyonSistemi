using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>
/// Tells of the goods an order waits for when they have arrived (T2-13): which orders <see cref="OrderWaiting"/> calls arrived is
/// read before a transaction changes stock, allocations or what an order waits for, and again when it changed them; the orders
/// that are new among them get a notification. Whoever owns the transaction calls <see cref="BeforeAsync"/> on every attempt after
/// it took its locks and before its first write, and <see cref="AfterAsync"/> after the last one, just before
/// <see cref="NotificationWriter.SaveAsync"/>; an exception <see cref="StartsOver"/> knows starts the attempt over.
/// <para>
/// It takes no lock. Of two transactions that both see the same order arrive, the second breaks the index of the sequences, which
/// were read before the state, starts over and finds it arrived already. What it does not settle: goods that come in while another
/// open transaction makes an order wait for them; neither sees the other, and only the count of arrived orders tells of it.
/// </para>
/// </summary>
internal sealed class ArrivalNotifications(InventoryDbContext db, NotificationWriter notifications)
{
    private const int ChunkSize = 1000;

    /// <summary>An order arrived that was not looked at before the writes: the next attempt looks at it too.</summary>
    private sealed class Unseen : Exception;

    /// <summary>Orders an earlier attempt found too late.</summary>
    private readonly HashSet<Guid> unseen = [];

    private IReadOnlyCollection<(Guid BranchId, Guid ProductId)> places = [];
    private HashSet<Guid> seen = [];
    private HashSet<Guid> arrived = [];
    private Dictionary<(Guid DocumentId, Guid BranchId), int> sequences = [];
    private bool mayRelease;

    /// <summary>Whether a failed attempt only has to be made again from its start, because of notifications others wrote or an order seen too late.</summary>
    public static bool StartsOver(Exception exception) =>
        exception is Unseen
        || (exception is DbUpdateException update && ApiProblems.IsUniqueViolation(update, NotificationModel.SequenceIndex));

    /// <summary>
    /// Looks at the orders that wait for a product where the transaction may change what is free or what waits
    /// (<paramref name="changing"/>). One query when nobody waits, none when nothing changes. <paramref name="mayRelease"/> when
    /// an order may lose what it has, and so begin to wait; <paramref name="own"/> is the order written, or the one goods are brought to.
    /// </summary>
    public async Task BeforeAsync(
        IReadOnlyCollection<(Guid BranchId, Guid ProductId)> changing, bool mayRelease, Guid? own, CancellationToken cancellationToken)
    {
        (places, this.mayRelease, seen, arrived, sequences) = (changing, mayRelease, [], [], []);
        if (places.Count == 0)
        {
            return;
        }

        seen = [.. (await WaitingAsync(cancellationToken)).Keys, .. unseen];
        if (own is { } id)
        {
            seen.Add(id);
        }

        // The sequences before the state: whoever tells in between then takes the number this one would use.
        if (seen.Count > 0)
        {
            sequences = await notifications.LastSequencesAsync(NotificationKind.ArrivedGoods, seen, cancellationToken);
            arrived = await ArrivedAsync(seen, cancellationToken);
        }
    }

    /// <summary>
    /// Adds a notification for every order that has arrived since <see cref="BeforeAsync"/>, except the one this transaction opened
    /// (<paramref name="opened"/>). An order that fetched goods were brought to (<paramref name="fetched"/>, by that movement)
    /// is told of that instead, whatever else came for it.
    /// </summary>
    public async Task AfterAsync(
        CancellationToken cancellationToken, Guid? opened = null, (Guid OrderId, Guid BranchId, Guid MovementId)? fetched = null)
    {
        if (fetched is { } brought)
        {
            Tell(brought.OrderId, brought.BranchId, brought.MovementId);
        }

        if (places.Count > 0 && (seen.Count > 0 || mayRelease))
        {
            var waiting = await WaitingAsync(cancellationToken);
            var now = await ArrivedAsync(
                [.. waiting.Keys.Where(id => !arrived.Contains(id) && id != opened && id != fetched?.OrderId)], cancellationToken);
            if (now.Any(id => !seen.Contains(id)))
            {
                unseen.UnionWith(now);
                throw new Unseen();
            }

            foreach (var id in now)
            {
                Tell(id, waiting[id], null);
            }
        }

        unseen.Clear();
    }

    private void Tell(Guid orderId, Guid branchId, Guid? movementId) => notifications.Add(
        NotificationKind.ArrivedGoods, branchId, new DocumentRef(DocumentKind.CustomerOrder, orderId),
        sequences.GetValueOrDefault((orderId, branchId)) + 1, movementId);

    /// <summary>The open orders, with their locations, of which a line on one of the places has less allocated than it wants.</summary>
    private async Task<Dictionary<Guid, Guid>> WaitingAsync(CancellationToken cancellationToken)
    {
        var orders = new Dictionary<Guid, Guid>();
        foreach (var branch in places.GroupBy(p => p.BranchId, p => p.ProductId))
        {
            foreach (var chunk in branch.Distinct().Chunk(ChunkSize))
            {
                var found = await (
                    from l in db.OrderLines.AsNoTracking()
                    join o in db.CustomerOrders on l.OrderId equals o.Id
                    where chunk.Contains(l.ProductId) && l.Quantity != null && l.Quantity > l.AllocatedQuantity
                        && o.BranchId == branch.Key && o.Type == CustomerOrderType.Order && o.ClosedAt == null && o.CancelledAt == null
                    select o.Id).Distinct().ToListAsync(cancellationToken);
                found.ForEach(id => orders[id] = branch.Key);
            }
        }

        return orders;
    }

    /// <summary>Those of the orders that have arrived, by all their products: an order arrives once, not per product.</summary>
    private async Task<HashSet<Guid>> ArrivedAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken)
    {
        var found = new HashSet<Guid>();
        foreach (var chunk in orderIds.Chunk(ChunkSize))
        {
            var scope = db.CustomerOrders.AsNoTracking().Where(o => chunk.Contains(o.Id));
            found.UnionWith((await OrderWaiting.ReadAsync(db, scope, arrivedOnly: true, cancellationToken)).Select(w => w.OrderId));
        }

        return found;
    }
}
