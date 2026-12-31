using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// What the order's side writes of a transfer bound to a customer order (Bağlı transfer, T2-08), inside its own transaction: the
/// transfer opened, cut and given up. The posting engine and the order forms call it, so it needs no more than the context.
/// </summary>
internal static class BoundTransfers
{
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
            return Conflict(await context.Transfers.AnyAsync(t => t.Id == id && t.Status == TransferStatus.Cancelled, cancellationToken) ? TransferService.CancelledMessage : TransferService.LeftMessage);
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
            await CloseEmptyAsync(context, transfer.Id, userId, over ? TransferRules.OrderCancelledReason : TransferRules.OrderLoweredReason, now, cancellationToken);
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

    /// <summary>Marks a transfer that is being prepared as cancelled; 0 when it is not being prepared any more.</summary>
    public static Task<int> SetCancelledAsync(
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

    /// <summary>Whether the transfer has goods in this area of its sender.</summary>
    public static Task<bool> HoldsAsync(InventoryDbContext context, Guid id, BinKind area, CancellationToken cancellationToken) =>
        context.StockQuants.AnyAsync(
            q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == id && q.BinKind == area && q.Quantity > 0, cancellationToken);

    private static OperationProblem Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}
