using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// A transfer bound to a customer order (Bağlı transfer, T2-08): opened and given up by the order's side, inside its
/// transaction. The order it is bound to is written once and never changes.
/// </summary>
internal sealed partial class TransferService
{
    /// <summary>The reasons a bound transfer is cancelled with when its order no longer wants what it was to bring (K7).</summary>
    public const string OrderCancelledReason = "Sipariş iptal edildi";

    public const string OrderLoweredReason = "Sipariş azaltıldı";

    public const string OrderDeliveredReason = "Sipariş teslim edildi";

    /// <summary>The order wants as much as ever and got it another way: from its own shelf or with another transfer.</summary>
    public const string OrderCoveredReason = "Siparişin beklediği mal başka yerden karşılandı";

    /// <summary>Adds a transfer that fetches goods for the order, all of each line allocated at the sender; the caller holds the rows and adds the totals.</summary>
    public static void AddBound(
        InventoryDbContext context, Guid id, CustomerOrder order, string code, Guid sourceBranchId, IReadOnlyList<(Guid ProductId, decimal Quantity)> lines)
    {
        context.Transfers.Add(new Transfer
        {
            Id = id,
            CompanyId = order.CompanyId,
            Code = code,
            SourceBranchId = sourceBranchId,
            TargetBranchId = order.BranchId,
            Status = TransferStatus.Preparing,
            OrderId = order.Id,
        });
        context.TransferLines.AddRange(lines.Select((line, i) => new TransferLine
        {
            Id = Guid.CreateVersion7(), TransferId = id, LineNo = i + 1, ProductId = line.ProductId, Quantity = line.Quantity, AllocatedQuantity = line.Quantity,
        }));
    }

    /// <summary>
    /// Cancels a transfer that is being prepared and has nothing in Gidecekler; its header stays locked. Refused with
    /// <paramref name="picked"/> when something of it is picked.
    /// </summary>
    public static async Task<OperationProblem?> CancelPreparingAsync(
        InventoryDbContext context, Guid id, Guid? userId, string reason, DateTimeOffset now, string picked, CancellationToken cancellationToken)
    {
        if (await SetCancelledAsync(context, id, userId, reason, now, cancellationToken) == 0)
        {
            return Conflict(await context.Transfers.AnyAsync(t => t.Id == id && t.Status == TransferStatus.Cancelled, cancellationToken) ? CancelledMessage : LeftMessage);
        }

        return await HoldsAsync(context, id, BinKind.Outgoing, cancellationToken) ? Conflict(picked) : null;
    }

    /// <summary>
    /// Takes what the bound transfer still has allocated off its lines and returns it; the caller holds the rows and the
    /// transfer's header, frees the totals and tells the order's history.
    /// </summary>
    public static async Task<List<(Guid ProductId, decimal Quantity)>> ReleaseAsync(InventoryDbContext context, Guid id, CancellationToken cancellationToken)
    {
        var lines = await context.TransferLines.Where(l => l.TransferId == id && l.AllocatedQuantity > 0).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        List<(Guid, decimal)> freed = [.. lines.Select(l => (l.ProductId, l.AllocatedQuantity))];
        lines.ForEach(l => l.AllocatedQuantity = 0m);
        return freed;
    }

    /// <summary>
    /// Frees what the order no longer wants of the goods its transfers that have not left still have to pick (K7), the newest
    /// transfer first; what is picked or on its way stays and is counted first. A cancelled order wants nothing. The pick lists
    /// of a cancelled order's transfers close, and so does every transfer here that has nothing left to bring. The caller holds
    /// the rows at the senders, then <paramref name="transferIds"/>, then the order, which is <paramref name="work"/>.
    /// </summary>
    public static async Task CutAsync(
        InventoryDbContext context, OrderWork work, IReadOnlyCollection<Guid> transferIds, Guid userId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var over = work.Order.CancelledAt is not null;
        var transfers = await context.Transfers.AsNoTracking().Where(t => transferIds.Contains(t.Id) && t.Status == TransferStatus.Preparing)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Code).ToListAsync(cancellationToken);
        if (transfers.Count == 0)
        {
            return;
        }

        var preparing = transfers.Select(t => t.Id).ToList();
        var lines = await context.TransferLines.Where(l => preparing.Contains(l.TransferId)).ToListAsync(cancellationToken);
        var cut = new HashSet<Guid>();
        foreach (var product in lines.GroupBy(l => l.ProductId).OrderBy(g => g.Min(l => l.LineNo)).ThenBy(g => g.Key))
        {
            var unpicked = product.Sum(l => l.AllocatedQuantity);
            var excess = unpicked - (over ? 0m : Math.Max(0m, work.Needs(product.Key) - (work.Goods.GetValueOrDefault(product.Key).Coming - unpicked)));
            foreach (var transfer in transfers)
            {
                if (product.SingleOrDefault(l => l.TransferId == transfer.Id) is not { } line || Math.Min(line.AllocatedQuantity, excess) is not (> 0 and var freed))
                {
                    continue;
                }

                line.AllocatedQuantity -= freed;
                excess -= freed;
                cut.Add(transfer.Id);
                await AllocationStore.AddAsync(context, transfer.SourceBranchId, product.Key, -freed, cancellationToken);
                work.Record(OrderEventKind.RequestReleased, product.Key, quantity: freed, note: TransferRules.ReleasedNote(transfer.Code, TransferRules.WithdrawnWord));
            }
        }

        await context.SaveChangesAsync(cancellationToken);
        foreach (var transfer in transfers.Where(t => over || cut.Contains(t.Id)).OrderBy(t => t.Id))
        {
            await CloseEmptyAsync(context, transfer.Id, userId, over ? OrderCancelledReason : OrderLoweredReason, now, cancellationToken);
            if (over)
            {
                await PickSources.CloseListsAsync(context, new DocumentRef(DocumentKind.Transfer, transfer.Id), now, cancellationToken);
            }
        }
    }

    /// <summary>
    /// Cancels a bound transfer being prepared that has nothing left to bring: nothing allocated and nothing in Gidecekler. Its
    /// open pick list closes with it. The caller holds the transfer and its order.
    /// </summary>
    public static async Task CloseEmptyAsync(
        InventoryDbContext context, Guid id, Guid userId, string reason, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!await context.TransferLines.AnyAsync(l => l.TransferId == id && l.AllocatedQuantity > 0, cancellationToken)
            && !await HoldsAsync(context, id, BinKind.Outgoing, cancellationToken)
            && await SetCancelledAsync(context, id, userId, reason, now, cancellationToken) > 0)
        {
            await PickSources.CloseListsAsync(context, new DocumentRef(DocumentKind.Transfer, id), now, cancellationToken);
        }
    }

    /// <summary>
    /// What the bound transfer still had allocated will not be sent, since the vehicle left without it (K3) or the sender
    /// cancelled (K7), as <paramref name="why"/> says: it is free at the sender and the order waits for it again. The caller
    /// holds the rows and the headers and saves.
    /// </summary>
    private async Task ReleaseUnsentAsync(
        InventoryDbContext context, Transfer transfer, CustomerOrder order, string why, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var freed = await ReleaseAsync(context, transfer.Id, cancellationToken);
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

    private static Task<int> SetCancelledAsync(
        InventoryDbContext context, Guid id, Guid? userId, string reason, DateTimeOffset now, CancellationToken cancellationToken) =>
        context.Transfers
            .Where(t => t.Id == id && t.Status == TransferStatus.Preparing)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(t => t.Status, TransferStatus.Cancelled)
                    .SetProperty(t => t.CancelledAt, now)
                    .SetProperty(t => t.CancelledBy, userId)
                    .SetProperty(t => t.CancelReason, reason)
                    .SetProperty(t => t.UpdatedAt, now)
                    .SetProperty(t => t.UpdatedBy, userId),
                cancellationToken);
}
