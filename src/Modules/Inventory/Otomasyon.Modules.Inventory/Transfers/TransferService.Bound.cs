using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// A transfer bound to a customer order (Bağlı transfer, T2-08), in the steps of the transfer itself; what the order's side
/// writes is <see cref="BoundTransfers"/>. The order it is bound to is written once and never changes.
/// </summary>
internal sealed partial class TransferService
{
    /// <summary>
    /// What the bound transfer still had allocated will not be sent, since the vehicle left without it (K3) or the sender
    /// cancelled (K7), as <paramref name="why"/> says: it is free at the sender and the order waits for it again. The caller
    /// holds the rows and the headers and saves.
    /// </summary>
    private async Task ReleaseUnsentAsync(
        InventoryDbContext context, Transfer transfer, CustomerOrder order, string why, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var freed = await BoundTransfers.ReleaseAsync(context, transfer.Id, cancellationToken);
        if (freed.Count == 0)
        {
            return;
        }

        foreach (var (productId, quantity) in freed)
        {
            await AllocationStore.AddAsync(context, transfer.SourceBranchId, productId, -quantity, cancellationToken);
            context.OrderEvents.Add(OrderHistory.Entry(
                order.CompanyId, order.Id, OrderEventKind.RequestReleased, user.UserId, now, productId,
                quantity: quantity, note: TransferRules.ReleasedNote(transfer.Code, why)));
        }

        await context.CustomerOrders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(
            set => set.SetProperty(o => o.UpdatedAt, now).SetProperty(o => o.UpdatedBy, user.UserId), cancellationToken);
    }

    /// <summary>
    /// Where "Teslim al" puts goods for the order of a bound transfer, and how much of each product the order needs (K5): what
    /// it wants less what it got and holds, nothing once it is closed. What only waits on the shop's shelf for it counts as
    /// needed: these goods are the ones that were fetched. A key that was answered already is split as it was then, by what its
    /// movement gave the order. Nothing for any other transfer.
    /// </summary>
    private async Task<(StockTarget? Target, IReadOnlyDictionary<Guid, decimal> Needs)> NeedsAsync(
        Transfer transfer, string? answeredKey, CancellationToken cancellationToken)
    {
        if (transfer.OrderId is not { } orderId)
        {
            return (null, new Dictionary<Guid, decimal>());
        }

        var order = await db.CustomerOrders.AsNoTracking().SingleAsync(o => o.Id == orderId, cancellationToken);
        var target = new StockTarget(await AreaAsync(transfer.TargetBranchId, BinKind.Outgoing, cancellationToken), Document: order.Document);
        if (await operations.FindKeyedAsync(answeredKey, cancellationToken) is { } written)
        {
            return (target, (await ForOrderAsync(written.Id, cancellationToken)).ToDictionary(l => l.ProductId, l => l.Quantity));
        }

        var goods = await OrderGoods.ReadAsync(db, orderId, cancellationToken);
        var over = order.CancelledAt is not null || order.ClosedAt is not null;
        return (target, (await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId).ToListAsync(cancellationToken)).ToDictionary(
            l => l.ProductId,
            l => OrderRules.Takeable(l.Quantity, goods.GetValueOrDefault(l.ProductId).Delivered, goods.GetValueOrDefault(l.ProductId).Held, over)));
    }

    /// <summary>What the movement of a "Teslim al" put into an order's Gidecekler, per product in the order of its lines; empty when nothing.</summary>
    private async Task<IReadOnlyList<OrderQuantity>> ForOrderAsync(Guid movementId, CancellationToken cancellationToken) =>
        [.. (await db.StockMovementLines.AsNoTracking()
            .Where(l => l.MovementId == movementId && l.ToDocumentId != Guid.Empty)
            .OrderBy(l => l.LineNo)
            .Select(l => new { l.ProductId, l.Quantity })
            .ToListAsync(cancellationToken))
            .GroupBy(l => l.ProductId).Select(g => new OrderQuantity(g.Key, g.Sum(l => l.Quantity)))];
}
