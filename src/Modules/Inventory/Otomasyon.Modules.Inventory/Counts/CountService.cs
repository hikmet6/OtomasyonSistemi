using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Notifications;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// Raf sayımı (issue 12, ADR 0010): a blind count of one shelf, or of Gelenler or Hasarlı (T2-10). Starting it writes the count and the shelf's lock in one
/// transaction; the counter enters lines; finishing compares them with the shelf; a difference waits for an approver, whose
/// approval writes it as one CountAdjustment movement that closes the count and lifts the lock in the same transaction.
/// </summary>
internal sealed partial class CountService(
    InventoryDbContext db,
    IStockPosting posting,
    IProductCatalog catalog,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    StockOperations operations,
    IOptionsMonitor<CountLockOptions> countLock,
    NotificationWriter notifications,
    TimeProvider clock)
{
    private const string PrimaryKey = "PK_CountSessions";

    /// <summary>How the write of a start ended: it opened the count, something else came first, or it lost every attempt to a deadlock.</summary>
    private enum StartOutcome
    {
        Started = 1,
        Lost = 2,
        Busy = 3,
    }

    /// <summary>The location of the count task this request closed, once that is committed (T2-05); null when it closed none.</summary>
    public Guid? TaskClosedAt { get; private set; }

    /// <summary>
    /// Starts a count: (1) its id from the key, so the form sent again is answered with the same count; (2) an active shelf,
    /// Gelenler or Hasarlı (T2-10, K1) at a location the caller operates at; (3) in one transaction, the shelf's lock taken only if no count holds it (the
    /// update waits for postings that hold the shelf) and the count added; the filtered unique index keeps one open count
    /// per shelf whatever races. A lost race answers with the code of the count that holds the shelf.
    /// </summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem, bool Created)> StartAsync(StartCountRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return (null, wrongKey, false);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = CountRules.IdFor(companyId, request.IdempotencyKey!);
        if (await ReplayAsync(id, request.BinId, cancellationToken) is { } replayed)
        {
            return replayed;
        }

        var bin = await db.Bins.AsNoTracking().SingleOrDefaultAsync(b => b.Id == request.BinId, cancellationToken);
        if (bin is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, "Raf bulunamadı.", "binId"), false);
        }

        if (!await access.CanOperateAsync(bin.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoOperateMessage), false);
        }

        if (!MovementRules.IsCounted(bin.Kind))
        {
            return (null, OperationProblem.Invalid("binId", CountRules.NotCountableMessage), false);
        }

        if (!bin.IsActive)
        {
            return (null, OperationProblem.Invalid("binId", CountRules.InactiveMessage), false);
        }

        // The note after the access check: a caller without access learns nothing from the form (review 12, platform N3).
        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > CountLimits.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {CountLimits.NoteLength} karakter olabilir."), false);
        }

        var outcome = await StepRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // The exclusive row lock waits for postings that share-lock the shelf (they finish first and the count sees
            // their goods), and a posting that comes after sees the lock (CheckLockedBinsAsync).
            var locked = await db.Bins
                .Where(b => b.Id == bin.Id && b.CountLockId == null && b.IsActive)
                .ExecuteUpdateAsync(set => set.SetProperty(b => b.CountLockId, id), cancellationToken);
            if (locked == 1)
            {
                // NO CACHE keeps restarts from skipping codes; a rollback below (same key or a lost race) still burns one.
                var code = await db.NextCountCodeAsync(cancellationToken);
                db.CountSessions.Add(new CountSession
                {
                    Id = id,
                    CompanyId = companyId,
                    Code = code,
                    BranchId = bin.BranchId,
                    BinId = bin.Id,
                    Status = CountStatus.Counting,
                    Note = note,
                });
                try
                {
                    await db.SaveChangesAsync(cancellationToken);
                    await transaction.CommitAsync(cancellationToken);
                    return StartOutcome.Started;
                }
                catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, PrimaryKey)
                    || ApiProblems.IsUniqueViolation(exception, InventoryDbContext.OpenCountIndex))
                {
                    await transaction.RollbackAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                }
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
            }

            return StartOutcome.Lost;
        }, StartOutcome.Busy, cancellationToken);
        if (outcome != StartOutcome.Lost)
        {
            return outcome == StartOutcome.Started ? (await DetailOfAsync(id, cancellationToken), null, true) : (null, Busy, false);
        }

        // Someone else holds the shelf, or the same key won a moment ago, or the shelf was made passive meanwhile.
        if (await ReplayAsync(id, request.BinId, cancellationToken) is { } won)
        {
            return won;
        }

        var now = await db.Bins.AsNoTracking().Where(b => b.Id == bin.Id).Select(b => new { b.IsActive, b.CountLockId }).SingleAsync(cancellationToken);
        if (!now.IsActive)
        {
            return (null, OperationProblem.Invalid("binId", CountRules.InactiveMessage), false);
        }

        var holder = await db.CountSessions.AsNoTracking()
            .Where(c => c.Id == now.CountLockId || (c.BinId == bin.Id && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval)))
            .Select(c => new { c.Code, c.Status }).FirstOrDefaultAsync(cancellationToken);
        return (null, new OperationProblem(
            StatusCodes.Status409Conflict,
            bin.Kind != BinKind.Shelf && holder?.Status == CountStatus.PendingApproval
                ? CountRules.AwaitsApprovalMessage(holder.Code, bin.Kind)
                : CountRules.InCountMessage(holder?.Code ?? "başka bir", bin.Kind),
            "binId"), false);
    }

    /// <summary>The count this key opened, if any: the same shelf answers with it (200), another shelf is a key reused (409).</summary>
    private async Task<(CountDetail?, OperationProblem?, bool)?> ReplayAsync(Guid id, Guid binId, CancellationToken cancellationToken)
    {
        var existing = await db.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.BinId, c.BranchId }).SingleOrDefaultAsync(cancellationToken);
        if (existing is null)
        {
            return null;
        }

        if (existing.BinId != binId)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey"), false);
        }

        return !await access.CanViewAsync(existing.BranchId, cancellationToken)
            ? (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage), false)
            : (await DetailOfAsync(id, cancellationToken), null, false);
    }

    /// <summary>The count (404) at a location the caller may see (403).</summary>
    private async Task<(CountSession? Value, OperationProblem? Problem)> VisibleAsync(Guid id, CancellationToken cancellationToken)
    {
        var count = await db.CountSessions.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (count is null)
        {
            return (null, new OperationProblem(StatusCodes.Status404NotFound, CountRules.NotFoundMessage));
        }

        return await access.CanViewAsync(count.BranchId, cancellationToken)
            ? (count, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoAccessMessage));
    }

    /// <summary>The count (404) at a location the caller operates at (403: may not see it, or may only look).</summary>
    private async Task<(CountSession? Value, OperationProblem? Problem)> OperableAsync(Guid id, CancellationToken cancellationToken)
    {
        var (count, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        return await access.CanOperateAsync(count!.BranchId, cancellationToken)
            ? (count, null)
            : (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoOperateMessage));
    }
}
