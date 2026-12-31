using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>Sevk fişi (K5, K12, S31): written with the movement of "Araç çıktı", read by both sides.</summary>
internal sealed partial class TransferService
{
    /// <summary>
    /// What every departure of a vehicle ("Araç çıktı", "Sevke ekle") writes last, after every check that can refuse it: the slip
    /// of its movement, and the receiver's notification (T2-13). The number is drawn once,
    /// so a refusal uses up none and a deadlock retry keeps it; the transfer's header is locked by then.
    /// </summary>
    private Func<InventoryDbContext, Guid, CancellationToken, Task> WriteSlip(Transfer transfer)
    {
        string? code = null;
        return async (context, movementId, cancellationToken) =>
        {
            code ??= await context.NextDispatchSlipCodeAsync(cancellationToken);
            context.TransferDispatchSlips.Add(new TransferDispatchSlip
            {
                Id = Guid.CreateVersion7(),
                CompanyId = transfer.CompanyId,
                Code = code,
                TransferId = transfer.Id,
                MovementId = movementId,
                CreatedAt = clock.GetUtcNow(),
                CreatedBy = user.UserId,
            });
            await notifications.AddNextAsync(
                NotificationKind.IncomingTransfer, transfer.TargetBranchId, new DocumentRef(DocumentKind.Transfer, transfer.Id), cancellationToken, movementId);
        };
    }

    /// <summary>The slip of a movement; null for one that has none.</summary>
    private Task<DispatchSlipItem?> SlipOfAsync(Guid movementId, CancellationToken cancellationToken) =>
        db.TransferDispatchSlips.AsNoTracking().Where(s => s.MovementId == movementId)
            .Select(s => new DispatchSlipItem(s.Id, s.Code, s.CreatedAt)).SingleOrDefaultAsync(cancellationToken);

    /// <summary>The slips of a transfer, the newest first.</summary>
    private Task<List<DispatchSlipItem>> SlipsAsync(Guid transferId, CancellationToken cancellationToken) =>
        db.TransferDispatchSlips.AsNoTracking().Where(s => s.TransferId == transferId)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Code)
            .Select(s => new DispatchSlipItem(s.Id, s.Code, s.CreatedAt)).ToListAsync(cancellationToken);

    /// <summary>
    /// A dispatch slip with what left, per product, lot and condition in the order the movement has it. Whoever may see the
    /// transfer may read it: it says nothing of the sender's shelves, nor of prices, costs and suppliers (K15).
    /// </summary>
    public async Task<(DispatchSlip? Value, OperationProblem? Problem)> SlipAsync(Guid id, Guid slipId, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var slip = await db.TransferDispatchSlips.AsNoTracking().SingleOrDefaultAsync(s => s.Id == slipId && s.TransferId == id, cancellationToken);
        if (slip is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, SlipNotFoundMessage));
        }

        var source = await branches.FindAsync(transfer!.SourceBranchId, cancellationToken);
        var target = await branches.FindAsync(transfer.TargetBranchId, cancellationToken);
        return (new DispatchSlip(
            slip.Id,
            slip.Code,
            slip.CreatedAt,
            slip.CreatedBy is { } by ? (await users.FindManyAsync([by], cancellationToken)).GetValueOrDefault(by)?.FullName : null,
            transfer.Code,
            await company.GetCompanyNameAsync(cancellationToken),
            source?.Code ?? string.Empty,
            source?.Name ?? string.Empty,
            target?.Code ?? string.Empty,
            target?.Name ?? string.Empty,
            await SlipLinesAsync(slip.MovementId, cancellationToken))
        {
            OrderCode = (await OrdersAsync([transfer], cancellationToken)).Values.SingleOrDefault()?.Code,
        }, null);
    }

    private async Task<IReadOnlyList<DispatchSlipLine>> SlipLinesAsync(Guid movementId, CancellationToken cancellationToken)
    {
        var rows = await (
            from line in db.StockMovementLines.AsNoTracking()
            join batch in db.Batches on line.BatchId equals batch.Id
            join condition in db.StorageConditions on line.FromConditionId equals condition.Id
            where line.MovementId == movementId
            orderby line.LineNo
            select new { line.ProductId, batch.LotNo, Condition = condition.Name, line.Quantity })
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. rows.Select(r => r.ProductId).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. products.Values.Select(p => p.BrandId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        return [.. rows
            .GroupBy(r => (r.ProductId, r.LotNo, r.Condition))
            .Where(g => products.ContainsKey(g.Key.ProductId))
            .Select(g =>
            {
                var product = products[g.Key.ProductId];
                return new DispatchSlipLine(
                    product.InternalCode, product.Designation, product.Name, brands.GetValueOrDefault(product.BrandId) ?? string.Empty,
                    g.Key.LotNo, g.Key.Condition, g.Sum(r => r.Quantity), units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty);
            })];
    }
}
