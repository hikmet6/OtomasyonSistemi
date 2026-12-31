using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Picking;

internal sealed partial class PickListService
{
    /// <summary>
    /// Bulunamadı (T2-05, K2, K3): a line's goods are not on a shelf of the list's location, or not in its Gelenler (T2-10, K6). Under the shelf's lock, then the
    /// list's, the server writes what the line has left, what it took from there and what the system has there, and opens the
    /// shelf's count task if it has none. Stock, allocation and the shelf's count lock are not touched. The same key finds its
    /// own mark whatever became of it; another mark of the line in the same open task answers with the first.
    /// </summary>
    public async Task<PickOutcome<PickListDetail>> MarkMissingAsync(Guid id, MarkMissingRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var (list, problem) = await PickableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var lines = await db.PickListLines.AsNoTracking().Where(l => l.ListId == id).ToListAsync(cancellationToken);
        if (lines.SingleOrDefault(l => l.Id == request.LineId) is not { } line)
        {
            return OperationProblem.Invalid("lineId", LineNotFoundMessage);
        }

        var bin = await db.Bins.AsNoTracking().Where(b => b.Id == request.BinId).Select(b => new { b.BranchId, b.Kind }).SingleOrDefaultAsync(cancellationToken);
        var wrong = bin is null ? BinNotFoundMessage
            : bin.BranchId != list!.BranchId ? OtherLocationMessage
            : bin.Kind is not (BinKind.Shelf or BinKind.Incoming) ? ShelfMissRules.OtherPlaceMessage
            : null;
        if (wrong is not null)
        {
            return OperationProblem.Invalid("binId", wrong);
        }

        if (request.BatchId is { } batchId && !await db.Batches.AnyAsync(b => b.Id == batchId && b.ProductId == line.ProductId, cancellationToken))
        {
            return OperationProblem.Invalid("batchId", "Parti bu ürünün değil.");
        }

        var miss = new ShelfMiss
        {
            Id = ShelfMissRules.IdFor(list!.CompanyId, request.IdempotencyKey!),
            CompanyId = list.CompanyId,
            PickListId = id,
            LineId = line.Id,
            BinId = request.BinId,
            ProductId = line.ProductId,
            ConditionId = request.ConditionId,
            BatchId = request.BatchId,
            CreatedBy = user.UserId,
        };
        await RepairListAsync(id, cancellationToken);
        return await HeldAsync(miss.BinId, ct => WriteMissAsync(list, lines, miss, bin!.Kind, ct), cancellationToken) is { } refused
            ? refused
            : new PickOutcome<PickListDetail>(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>
    /// "Geri al" of a mark (K3), by anyone who picks here, while its task is open: with the last live one the task closes too
    /// (a count that runs goes on). A mark withdrawn already is answered as it stands.
    /// </summary>
    public async Task<PickOutcome<PickListDetail>> WithdrawMissAsync(Guid id, Guid missId, CancellationToken cancellationToken)
    {
        var (_, problem) = await PickableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var miss = await db.ShelfMisses.AsNoTracking().SingleOrDefaultAsync(m => m.Id == missId && m.PickListId == id, cancellationToken);
        if (miss is null)
        {
            return new OperationProblem(StatusCodes.Status404NotFound, ShelfMissRules.NotFoundMessage);
        }

        return await HeldAsync(miss.BinId, ct => WithdrawAsync(miss, ct), cancellationToken) is { } refused
            ? refused
            : new PickOutcome<PickListDetail>(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>A list the caller may see and pick from; otherwise 404 or 403.</summary>
    private async Task<(PickList? List, OperationProblem? Problem)> PickableAsync(Guid id, CancellationToken cancellationToken)
    {
        var (list, problem) = await VisibleAsync(id, cancellationToken);
        return problem is null && !await access.CanOperateAsync(list!.BranchId, cancellationToken)
            ? (null, new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage))
            : (list, problem);
    }

    /// <summary>One transaction with the shelf's row held; a deadlock starts it over, with the posting engine's limit.</summary>
    private async Task<OperationProblem?> HeldAsync(Guid binId, Func<CancellationToken, Task<OperationProblem?>> write, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= StockPosting.MaxAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    await CountTaskStore.HoldShelfAsync(db, binId, cancellationToken);
                    var refused = await write(cancellationToken);
                    if (refused is null)
                    {
                        await transaction.CommitAsync(cancellationToken);
                    }

                    db.ChangeTracker.Clear();
                    return refused;
                }
                catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, CountTaskModel.MissPrimaryKey))
                {
                    // The same key for another shelf at the same moment: that one won.
                    db.ChangeTracker.Clear();
                    return KeyReused();
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception))
                {
                }
            }

            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
        }

        db.ChangeTracker.Clear();
        return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.BusyMessage);
    }

    /// <summary>The mark and, when the shelf has none, its task, with everything they depend on read under the locks.</summary>
    private async Task<OperationProblem?> WriteMissAsync(PickList list, IReadOnlyList<PickListLine> lines, ShelfMiss miss, BinKind place, CancellationToken cancellationToken)
    {
        if (await db.ShelfMisses.AsNoTracking().SingleOrDefaultAsync(m => m.Id == miss.Id, cancellationToken) is { } own)
        {
            return (own.PickListId, own.LineId, own.BinId, own.ConditionId, own.BatchId) == (miss.PickListId, miss.LineId, miss.BinId, miss.ConditionId, miss.BatchId)
                ? null
                : KeyReused();
        }

        // Shared and held, so neither a picking of the line nor the closing of the list comes between the check and the mark.
        var open = await db.Database.SqlQueryRaw<Guid>(
            "SELECT Id AS [Value] FROM inventory.PickLists WITH (REPEATABLEREAD, ROWLOCK) WHERE Id = {0} AND ClosedAt IS NULL", list.Id).ToListAsync(cancellationToken);
        if (open.Count == 0)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, PickRules.ClosedMessage, "list");
        }

        // The line's live mark in the shelf's open task is the answer, whatever is left of the line or the shelf by now (E-2).
        var task = await db.CountTasks.AsNoTracking().SingleOrDefaultAsync(t => t.BinId == miss.BinId && t.ClosedAt == null, cancellationToken);
        if (task is not null && await db.ShelfMisses.AnyAsync(m => m.TaskId == task.Id && m.LineId == miss.LineId && m.WithdrawnAt == null, cancellationToken))
        {
            return null;
        }

        var line = lines.Single(l => l.Id == miss.LineId);
        var source = (await PickSources.ReadAsync(db, [SourceOf(list)], cancellationToken)).GetValueOrDefault(SourceOf(list));
        var picked = await PickedAsync(db, [list.Id], cancellationToken);
        miss.MissingQuantity = PickRules.Remaining(line.PlannedQuantity, picked.GetValueOrDefault(line.Id), source?.Takeable.GetValueOrDefault(line.ProductId) ?? 0m);
        if (miss.MissingQuantity <= 0)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, PickRules.PickedMessage, "line");
        }

        miss.SystemQuantity = await db.StockQuants
            .Where(q => q.BinId == miss.BinId && q.ProductId == miss.ProductId && q.ConditionId == miss.ConditionId && q.DocumentKind == DocumentKind.None)
            .SumAsync(q => q.Quantity, cancellationToken);
        if (miss.SystemQuantity <= 0)
        {
            return new OperationProblem(StatusCodes.Status409Conflict, ShelfMissRules.NoStockMessage(place), "binId");
        }

        miss.PickedQuantity = ((await PartsAsync(lines, cancellationToken)).GetValueOrDefault(line.Id) ?? [])
            .Where(p => p.BinId == miss.BinId && !p.IsReversed).Sum(p => p.Quantity);
        miss.CreatedAt = clock.GetUtcNow();
        if (task is null)
        {
            task = new CountTask
            {
                Id = Guid.CreateVersion7(),
                CompanyId = list.CompanyId,
                BranchId = list.BranchId,
                BinId = miss.BinId,
                CreatedAt = miss.CreatedAt,
                CreatedBy = miss.CreatedBy,
            };
            db.CountTasks.Add(task);
        }

        miss.TaskId = task.Id;
        db.ShelfMisses.Add(miss);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private async Task<OperationProblem?> WithdrawAsync(ShelfMiss miss, CancellationToken cancellationToken)
    {
        if (await db.ShelfMisses.AnyAsync(m => m.Id == miss.Id && m.WithdrawnAt != null, cancellationToken))
        {
            return null;
        }

        if (!await db.CountTasks.AnyAsync(t => t.Id == miss.TaskId && t.ClosedAt == null, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, ShelfMissRules.TaskClosedMessage, "miss");
        }

        var now = clock.GetUtcNow();
        await db.ShelfMisses.Where(m => m.Id == miss.Id).ExecuteUpdateAsync(
            set => set.SetProperty(m => m.WithdrawnAt, now).SetProperty(m => m.WithdrawnBy, user.UserId), cancellationToken);
        if (!await db.ShelfMisses.AnyAsync(m => m.TaskId == miss.TaskId && m.WithdrawnAt == null, cancellationToken))
        {
            await CountTaskStore.CloseAsync(db, miss.BinId, CountTaskCloseKind.Withdrawn, null, user.UserId, now, cancellationToken);
        }

        return null;
    }

    private static OperationProblem KeyReused() => new(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");

    /// <summary>A live mark as it is read, with its task's state.</summary>
    private sealed record Miss(
        Guid Id, Guid LineId, Guid BinId, string BinCode, decimal Missing, decimal Picked, DateTimeOffset At, Guid? By,
        bool IsTaskOpen, CountTaskCloseKind? CloseKind, string? CountCode);

    /// <summary>The marks of these lists' lines that were not withdrawn, the oldest first.</summary>
    private async Task<List<Miss>> MissesAsync(IReadOnlyCollection<Guid> listIds, CancellationToken cancellationToken) =>
        await (
            from miss in db.ShelfMisses.AsNoTracking()
            join task in db.CountTasks on miss.TaskId equals task.Id
            join bin in db.Bins on miss.BinId equals bin.Id
            join count in db.CountSessions on task.CountId equals count.Id into counts
            from count in counts.DefaultIfEmpty()
            where listIds.Contains(miss.PickListId) && miss.WithdrawnAt == null
            orderby miss.CreatedAt, miss.Id
            select new Miss(
                miss.Id, miss.LineId, miss.BinId, bin.Code, miss.MissingQuantity, miss.PickedQuantity, miss.CreatedAt, miss.CreatedBy,
                task.ClosedAt == null, task.CloseKind, count == null ? null : count.Code))
            .ToListAsync(cancellationToken);
}
