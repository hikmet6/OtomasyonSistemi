using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>What a posting may make arrive for the orders that wait (T2-13); the search is <see cref="Notifications.ArrivalNotifications"/>.</summary>
internal sealed partial class StockPosting
{
    /// <summary>
    /// Looks at the waiting orders before the posting writes. Goods can arrive where shelves and Gelenler together gain them and,
    /// under an order or a transfer that fetches for one, wherever the posting holds allocations: it may free them, and what the
    /// vehicle leaves behind or loses, the order waits for again at its own location. Any other movement, a sale above all, asks nothing.
    /// </summary>
    private async Task WatchArrivalsAsync(
        HeldAllocations held, MovementHeader header, PostingContext context, IReadOnlyList<PlannedLine> lines, CancellationToken cancellationToken)
    {
        var places = lines
            .Where(l => l.To is not null && held.Taken.GetValueOrDefault(l.ProductId) < 0 && held.IsAvailable(l.To.BinId))
            .Select(l => (context.Bins[l.To!.BinId].BranchId, l.ProductId))
            .ToHashSet();
        var mayRelease = held.BoundTo is not null || CustomerOrderService.IsOrder(header.Document.Kind);
        if (mayRelease)
        {
            places.UnionWith(held.Allocated.Keys.Select(id => (held.BranchId, id)));
            places.UnionWith(header.NewDocument?.Elsewhere ?? []);
        }

        if (held.BoundTo is { } orderId)
        {
            var orderBranch = await db.CustomerOrders.Where(o => o.Id == orderId).Select(o => o.BranchId).SingleAsync(cancellationToken);
            places.UnionWith(held.Allocated.Keys.Select(id => (orderBranch, id)));
        }

        await arrivals.BeforeAsync(places, mayRelease, held.BoundTo, cancellationToken);
    }

    /// <summary>The order whose Gidecekler the receipt of its transfer brought goods to (T2-08, K5); null for every other movement.</summary>
    private static (Guid OrderId, Guid BranchId, Guid MovementId)? Fetched(HeldAllocations held, StockMovement movement) =>
        held.BoundTo is { } orderId && movement.Kind == MovementKind.TransferReceipt && movement.Lines.Any(l => l.ToDocumentId == orderId)
            ? (orderId, held.BranchId, movement.Id)
            : null;
}
