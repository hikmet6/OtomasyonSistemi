using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>Which open list an order is on (T2-09, K7), for the lists themselves and for Gidecekler.</summary>
internal static class DistributionListReader
{
    /// <summary>When the open list the order is on was made; null when it is on none.</summary>
    public static Task<DateTimeOffset?> OpenSinceAsync(InventoryDbContext db, Guid orderId, CancellationToken cancellationToken) =>
        db.DistributionListOrders.Where(o => o.IsOpen && o.OrderId == orderId)
            .Join(db.DistributionLists, o => o.ListId, l => l.Id, (o, l) => (DateTimeOffset?)l.CreatedAt).SingleOrDefaultAsync(cancellationToken);

    /// <summary>The open list of each of the orders that is on one; at most one each.</summary>
    public static async Task<Dictionary<Guid, DistributionList>> OpenListsAsync(
        InventoryDbContext db, IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken) =>
        await db.DistributionListOrders.AsNoTracking().Where(o => o.IsOpen && orderIds.Contains(o.OrderId))
            .Join(db.DistributionLists, o => o.ListId, l => l.Id, (o, l) => new { o.OrderId, List = l })
            .ToDictionaryAsync(o => o.OrderId, o => o.List, cancellationToken);
}
