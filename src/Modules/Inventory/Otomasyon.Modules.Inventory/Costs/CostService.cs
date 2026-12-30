using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Costs;

/// <summary>What a cost write changed, for the live signal: the card and the locations where the batch came in.</summary>
internal sealed record CostWritten(BatchCostDetail Detail, IReadOnlyList<Guid> BranchIds);

/// <summary>
/// A batch's purchase price after the fact (T2-01, K10, owner ruling S2). The batch and the ledger never change; a write adds a
/// correction with the next sequence, and the price that stands is the latest one. Location: the caller must see (read) or
/// operate at (write) a location where the batch came into stock.
/// </summary>
internal sealed class CostService(
    InventoryDbContext db,
    BinAccess access,
    StockOperations operations,
    ICurrentUser user,
    IUserDirectory users,
    ICompanyDirectory company,
    TimeProvider clock)
{
    public async Task<(BatchCostDetail? Value, OperationProblem? Problem)> ReadAsync(Guid batchId, CancellationToken cancellationToken)
    {
        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.Id == batchId, cancellationToken);
        if (batch is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, BatchCostRules.NotFoundMessage));
        }

        var branches = await BranchesAsync(batchId, cancellationToken);
        if (!await AnyAsync(branches, access.CanViewAsync, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, BatchCostRules.NoAccessMessage));
        }

        return (await DetailAsync(batch, branches, cancellationToken), null);
    }

    /// <summary>
    /// Writes the price: (1) never empty, by the currency rules; (2) the batch (404) where the caller operates (403); (3) the
    /// sequence the caller read must still stand (409); (4) the permission for an empty or a written price (403); (5) the
    /// correction added, the unique sequence turning a concurrent write of the same sequence into a conflict.
    /// </summary>
    public async Task<(CostWritten? Value, OperationProblem? Problem)> WriteAsync(Guid batchId, SetBatchCostRequest request, CancellationToken cancellationToken)
    {
        if (request.UnitCost is not { } unitCost)
        {
            return (null, OperationProblem.Invalid("unitCost", BatchCostRules.RequiredMessage));
        }

        // Only the price that stands may have more decimals than a typed one; whether it is that one is seen below.
        if (CurrencyRules.Check(unitCost, request.Currency, request.Rate, derived: true) is { } wrong)
        {
            return (null, OperationProblem.Invalid(wrong.Field == "unitPrice" ? "unitCost" : wrong.Field, wrong.Message));
        }

        var batch = await db.Batches.AsNoTracking().SingleOrDefaultAsync(b => b.Id == batchId, cancellationToken);
        if (batch is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, BatchCostRules.NotFoundMessage));
        }

        var branches = await BranchesAsync(batchId, cancellationToken);
        if (!await AnyAsync(branches, access.CanOperateAsync, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, BatchCostRules.NoAccessMessage));
        }

        var current = await CurrentAsync(batch, cancellationToken);
        if (current.Sequence != request.Sequence)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, BatchCostRules.StaleMessage, "sequence"));
        }

        if (!BatchCostRules.MayWrite(current.UnitCost is not null, await operations.MayAsync(InventoryPermissions.CostView), await operations.MayAsync(InventoryPermissions.CostChange)))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, BatchCostRules.ChangeForbiddenMessage));
        }

        if (unitCost != current.UnitCost && !MovementRules.IsPrice(unitCost, derived: false))
        {
            return (null, OperationProblem.Invalid("unitCost", MovementRules.PriceMessage));
        }

        db.BatchCostCorrections.Add(new BatchCostCorrection
        {
            Id = Guid.CreateVersion7(),
            CompanyId = await company.GetCompanyIdAsync(cancellationToken),
            BatchId = batch.Id,
            Sequence = current.Sequence + 1,
            UnitCost = unitCost,
            Currency = CurrencyRules.Normalize(request.Currency),
            Rate = request.Rate,
            PreviousUnitCost = current.UnitCost,
            PreviousCurrency = current.UnitCost is null ? null : current.Currency ?? CurrencyRules.Default,
            PreviousRate = current.UnitCost is null ? null : current.Rate,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.UserId,
        });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, InventoryDbContext.CostCorrectionSequenceIndex))
        {
            db.ChangeTracker.Clear();
            return (null, new OperationProblem(StatusCodes.Status409Conflict, BatchCostRules.StaleMessage, "sequence"));
        }

        db.ChangeTracker.Clear();
        return (new CostWritten(await DetailAsync(batch, branches, cancellationToken), branches), null);
    }

    /// <summary>
    /// The locations where the batch came into stock: where its lines put goods in from nowhere (an entry, an opening, a
    /// surplus), and where a transfer of it was taken over (T2-06, K14): who holds the goods has their cost too.
    /// </summary>
    private async Task<List<Guid>> BranchesAsync(Guid batchId, CancellationToken cancellationToken) =>
        await db.StockMovementLines.AsNoTracking()
            .Where(l => l.BatchId == batchId)
            .Join(db.StockMovements, l => l.MovementId, m => m.Id, (l, m) => new { l.FromBinId, m.Kind, m.BranchId, m.ToBranchId })
            .Where(x => x.FromBinId == null || x.Kind == MovementKind.TransferReceipt)
            .Select(x => x.FromBinId == null ? x.BranchId : x.ToBranchId)
            .Where(b => b != null)
            .Select(b => b!.Value)
            .Distinct()
            .ToListAsync(cancellationToken);

    private static async Task<bool> AnyAsync(IEnumerable<Guid> branches, Func<Guid, CancellationToken, Task<bool>> allowed, CancellationToken cancellationToken)
    {
        foreach (var branch in branches)
        {
            if (await allowed(branch, cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    private async Task<BatchCostRules.Cost> CurrentAsync(Batch batch, CancellationToken cancellationToken)
    {
        var latest = await db.BatchCostCorrections.AsNoTracking()
            .Where(c => c.BatchId == batch.Id)
            .OrderByDescending(c => c.Sequence)
            .Select(c => new BatchCostRules.Cost(c.UnitCost, c.Currency, c.Rate, c.Sequence))
            .FirstOrDefaultAsync(cancellationToken);
        return BatchCostRules.Current(batch.UnitCost, batch.CostCurrency, batch.CostRate, latest is null ? [] : [latest]);
    }

    private async Task<BatchCostDetail> DetailAsync(Batch batch, IReadOnlyList<Guid> branches, CancellationToken cancellationToken)
    {
        var corrections = await db.BatchCostCorrections.AsNoTracking().Where(c => c.BatchId == batch.Id).OrderBy(c => c.Sequence).ToListAsync(cancellationToken);
        var names = await users.FindManyAsync([.. corrections.Select(c => c.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var current = BatchCostRules.Current(
            batch.UnitCost, batch.CostCurrency, batch.CostRate, [.. corrections.Select(c => new BatchCostRules.Cost(c.UnitCost, c.Currency, c.Rate, c.Sequence))]);
        var canWrite = BatchCostRules.MayWrite(current.UnitCost is not null, await operations.MayAsync(InventoryPermissions.CostView), await operations.MayAsync(InventoryPermissions.CostChange))
            && await AnyAsync(branches, access.CanOperateAsync, cancellationToken);
        return new BatchCostDetail(
            batch.Id,
            batch.ProductId,
            batch.ReceiptDate,
            batch.LotNo,
            current.UnitCost,
            current.UnitCost is null ? null : current.Currency ?? CurrencyRules.Default,
            current.Rate,
            current.Sequence,
            canWrite,
            [.. corrections.OrderByDescending(c => c.Sequence).Select(c => new BatchCostChange(
                c.Sequence, c.UnitCost, c.Currency, c.Rate, c.PreviousUnitCost, c.PreviousCurrency, c.PreviousRate, c.CreatedAt, c.CreatedBy,
                c.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null))]);
    }
}
