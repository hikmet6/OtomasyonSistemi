using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// A transfer bound to a customer order (Bağlı transfer, T2-08): opened and given up by the order's side, inside its
/// transaction. The order it is bound to is written once and never changes.
/// </summary>
internal sealed partial class TransferService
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
