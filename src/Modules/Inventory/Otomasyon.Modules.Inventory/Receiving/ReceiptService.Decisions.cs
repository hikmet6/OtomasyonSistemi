using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Receiving;

internal sealed partial class ReceiptService
{
    /// <summary>
    /// The movement key of a decision: the discrepancy and the version it was decided from. Sent twice, one movement; after
    /// an undo the discrepancy has a new version, so a new decision has a new key.
    /// </summary>
    public static string DecisionKey(Guid discrepancyId, byte[] version) => $"rd:{discrepancyId:N}:{Convert.ToBase64String(version)}";

    /// <summary>
    /// Decides a discrepancy for its whole quantity (K8). A shortage is accepted with no movement; held goods are released
    /// (ReceiptRelease: excess into Gelenler, damaged goods into Hasarlı without the receipt) or wait to be returned (no
    /// movement, S3). The decision and its movement are one transaction; the receipt closes with its last decision.
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> DecideAsync(
        Guid id, Guid discrepancyId, DecideDiscrepancyRequest request, CancellationToken cancellationToken)
    {
        var (receipt, discrepancy, problem) = await DecidableAsync(id, discrepancyId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (!Enum.IsDefined(request.Decision))
        {
            return (null, OperationProblem.Invalid("decision", "Karar Onayla ya da İade edilecek olmalı."));
        }

        if (discrepancy!.Type == DiscrepancyType.Short && request.Decision == DiscrepancyDecision.Return)
        {
            return (null, OperationProblem.Invalid("decision", ReceiptRules.ShortReturnMessage));
        }

        var target = request.Decision == DiscrepancyDecision.Accept ? DiscrepancyStatus.Accepted : DiscrepancyStatus.ReturnPending;
        if (discrepancy.Status != DiscrepancyStatus.Open)
        {
            // The same decision sent again answers with the receipt; another one waits for the first to be undone.
            return discrepancy.Status == target
                ? (await DetailOfAsync(id, cancellationToken), null)
                : (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.DecidedMessage, "discrepancy"));
        }

        var (version, userId, note, invalid) = CheckStep(discrepancy, request.Version, request.Note);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var now = clock.GetUtcNow();
        async Task<PostingFailure?> DecideStepAsync(InventoryDbContext context, Guid? movementId, CancellationToken token)
        {
            if (await HoldControlledAsync(context, id, now, token) is { } gone)
            {
                return gone;
            }

            var decided = await context.GoodsReceiptDiscrepancies
                .Where(d => d.Id == discrepancyId && d.Status == DiscrepancyStatus.Open && d.RowVersion == version)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(d => d.Status, target)
                        .SetProperty(d => d.DecidedAt, now)
                        .SetProperty(d => d.DecidedBy, userId)
                        .SetProperty(d => d.Note, note)
                        .SetProperty(d => d.MovementId, movementId),
                    token);
            if (decided == 0)
            {
                return new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.DiscrepancyChangedMessage, Field: "version");
            }

            await CloseIfSettledAsync(context, id, now, token);
            return null;
        }

        if (discrepancy.Type == DiscrepancyType.Short || target == DiscrepancyStatus.ReturnPending)
        {
            return await StepWithoutMovementAsync(id, discrepancyId, target, (context, token) => DecideStepAsync(context, null, token), cancellationToken);
        }

        var (line, source) = await HeldSourceAsync(receipt!, discrepancy, cancellationToken);
        var area = discrepancy.Type == DiscrepancyType.Excess ? BinKind.Incoming : BinKind.Damaged;
        var to = await db.Bins.AsNoTracking().Where(b => b.BranchId == receipt!.BranchId && b.Kind == area).Select(b => b.Id).SingleAsync(cancellationToken);
        var outcome = await posting.PostAsync(
            new PostingRequest(
                MovementKind.ReceiptRelease,
                [new PostingLine(line.ProductId, discrepancy.Quantity, From: source, To: new StockTarget(to))],
                DecisionKey(discrepancyId, version!),
                Document: new DocumentRef(DocumentKind.GoodsReceipt, id),
                NewDocument: PostingDocumentHeader.ForMovement((context, movementId, token) => DecideStepAsync(context, movementId, token))),
            new PostingActor(userId),
            cancellationToken);
        return await AnsweredAsync(id, discrepancyId, target, outcome.Failure, cancellationToken);
    }

    /// <summary>Tedarikçiye verildi (K8, S3): the goods waiting to be returned leave the stock today (SupplierReturn to the supplier).</summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> ReturnedAsync(
        Guid id, Guid discrepancyId, DiscrepancyStepRequest request, CancellationToken cancellationToken)
    {
        var (receipt, discrepancy, problem) = await DecidableAsync(id, discrepancyId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (discrepancy!.Status != DiscrepancyStatus.ReturnPending)
        {
            return discrepancy.Status == DiscrepancyStatus.Returned
                ? (await DetailOfAsync(id, cancellationToken), null)
                : (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.NotReturnPendingMessage, "discrepancy"));
        }

        var (version, userId, note, invalid) = CheckStep(discrepancy, request.Version, request.Note);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var now = clock.GetUtcNow();
        var (line, source) = await HeldSourceAsync(receipt!, discrepancy, cancellationToken);
        var outcome = await posting.PostAsync(
            new PostingRequest(
                MovementKind.SupplierReturn,
                [new PostingLine(line.ProductId, discrepancy.Quantity, From: source)],
                DecisionKey(discrepancyId, version!),
                PartyId: receipt!.SupplierId,
                Document: new DocumentRef(DocumentKind.GoodsReceipt, id),
                Note: note,
                NewDocument: PostingDocumentHeader.ForMovement(async (context, movementId, token) =>
                {
                    if (await HoldControlledAsync(context, id, now, token) is { } gone)
                    {
                        return gone;
                    }

                    var returned = await context.GoodsReceiptDiscrepancies
                        .Where(d => d.Id == discrepancyId && d.Status == DiscrepancyStatus.ReturnPending && d.RowVersion == version)
                        .ExecuteUpdateAsync(
                            set => set
                                .SetProperty(d => d.Status, DiscrepancyStatus.Returned)
                                .SetProperty(d => d.ReturnedAt, now)
                                .SetProperty(d => d.ReturnedBy, userId)
                                .SetProperty(d => d.MovementId, movementId),
                            token);
                    if (returned == 0)
                    {
                        return new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.DiscrepancyChangedMessage, Field: "version");
                    }

                    await CloseIfSettledAsync(context, id, now, token);
                    return null;
                })),
            new PostingActor(userId),
            cancellationToken);
        return await AnsweredAsync(id, discrepancyId, DiscrepancyStatus.Returned, outcome.Failure, cancellationToken);
    }

    /// <summary>Vazgeç (K8): goods waiting to be returned are not returned after all; the discrepancy opens again.</summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> WithdrawAsync(
        Guid id, Guid discrepancyId, DiscrepancyStepRequest request, CancellationToken cancellationToken)
    {
        var (_, discrepancy, problem) = await DecidableAsync(id, discrepancyId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (discrepancy!.Status != DiscrepancyStatus.ReturnPending)
        {
            return discrepancy.Status == DiscrepancyStatus.Open
                ? (await DetailOfAsync(id, cancellationToken), null)
                : (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.NotReturnPendingMessage, "discrepancy"));
        }

        var (version, _, _, invalid) = CheckStep(discrepancy, request.Version, null);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        return await StepWithoutMovementAsync(id, discrepancyId, DiscrepancyStatus.Open, async (context, token) =>
            ReopenFailure(await Reopen(context, id, discrepancyId, DiscrepancyStatus.ReturnPending, version!, clock.GetUtcNow(), token)),
            cancellationToken);
    }

    /// <summary>
    /// Kararı geri al (K9) with a reason of the reversal list: the decision's movement (a release or a return) is reversed
    /// and the discrepancy opens again in the same transaction, the receipt with it; an accepted shortage only opens again.
    /// When the goods have moved on, the engine refuses with its shortfall.
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> UndoAsync(
        Guid id, Guid discrepancyId, UndoDiscrepancyRequest request, CancellationToken cancellationToken)
    {
        var (_, discrepancy, problem) = await DecidableAsync(id, discrepancyId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (discrepancy!.Status is not (DiscrepancyStatus.Accepted or DiscrepancyStatus.Returned))
        {
            return discrepancy.Status == DiscrepancyStatus.Open
                ? (await DetailOfAsync(id, cancellationToken), null)
                : (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.NothingToUndoMessage, "discrepancy"));
        }

        var (version, userId, _, invalid) = CheckStep(discrepancy, request.Version, null);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var (reason, badReason) = await ReasonAsync(
            new CancelReceiptRequest(request.ReasonId, request.Note), ReceiptRules.UndoReasonRequiredMessage, cancellationToken);
        if (badReason is not null)
        {
            return (null, badReason);
        }

        var current = discrepancy.Status;
        async Task<PostingFailure?> UndoStepAsync(InventoryDbContext context, CancellationToken token) =>
            ReopenFailure(await Reopen(context, id, discrepancyId, current, version!, clock.GetUtcNow(), token));

        if (discrepancy.MovementId is not { } movementId)
        {
            return await StepWithoutMovementAsync(id, discrepancyId, DiscrepancyStatus.Open, UndoStepAsync, cancellationToken);
        }

        var outcome = await posting.ReverseAsync(movementId, reason, new PostingActor(userId), cancellationToken, new PostingDocumentHeader(UndoStepAsync));
        return await AnsweredAsync(id, discrepancyId, DiscrepancyStatus.Open, outcome.Failure, cancellationToken);
    }

    /// <summary>
    /// Mal kabulü iptal et (K9), the person in charge's: while every discrepancy is open, the control's movement is reversed
    /// and in the same transaction the receipt is cancelled and its discrepancies made void. A receipt where nothing came
    /// has no movement; it is cancelled alone.
    /// </summary>
    private async Task<(ReceiptDetail? Value, OperationProblem? Problem)> CancelControlledAsync(
        GoodsReceipt receipt, CancelReceiptRequest request, CancellationToken cancellationToken)
    {
        if (!await operations.MayAsync(InventoryPermissions.ReceivingApprove))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoApproveMessage));
        }

        if (user.UserId is not { } userId)
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoApproveMessage));
        }

        var (reason, invalid) = await ReasonAsync(request, ReceiptRules.ReasonRequiredMessage, cancellationToken);
        if (invalid is not null)
        {
            return (null, invalid);
        }

        var id = receipt.Id;
        var total = await db.GoodsReceiptDiscrepancies.CountAsync(d => d.ReceiptId == id, cancellationToken);
        // Void is no decision: another cancel wrote it since the receipt was read, and the step below finds the receipt cancelled.
        if (await db.GoodsReceiptDiscrepancies.AnyAsync(
            d => d.ReceiptId == id && d.Status != DiscrepancyStatus.Open && d.Status != DiscrepancyStatus.Void, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.DecisionsFirstMessage, "receipt"));
        }

        var now = clock.GetUtcNow();
        var read = receipt.RowVersion;
        async Task<PostingFailure?> CancelStepAsync(InventoryDbContext context, CancellationToken token)
        {
            var cancelled = await context.GoodsReceipts
                .Where(r => r.Id == id && r.Status == ReceiptStatus.Controlled && r.RowVersion == read)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(r => r.Status, ReceiptStatus.Cancelled)
                        .SetProperty(r => r.CancelledAt, now)
                        .SetProperty(r => r.CancelledBy, userId)
                        .SetProperty(r => r.CancelReason, reason)
                        .SetProperty(r => r.ClosedAt, (DateTimeOffset?)null)
                        .SetProperty(r => r.UpdatedAt, now)
                        .SetProperty(r => r.UpdatedBy, userId),
                    token);
            var voided = cancelled == 0 ? 0 : await context.GoodsReceiptDiscrepancies
                .Where(d => d.ReceiptId == id && d.Status == DiscrepancyStatus.Open)
                .ExecuteUpdateAsync(set => set.SetProperty(d => d.Status, DiscrepancyStatus.Void), token);
            return cancelled == 0 || voided != total
                ? new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.StaleMessage, Field: "version")
                : null;
        }

        var control = await db.StockMovements.AsNoTracking()
            .Where(m => m.Kind == MovementKind.GoodsReceipt && m.DocumentKind == DocumentKind.GoodsReceipt && m.DocumentId == id)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(cancellationToken);
        PostingFailure? refusal;
        if (control is { } movementId)
        {
            refusal = (await posting.ReverseAsync(movementId, reason, new PostingActor(userId), cancellationToken, new PostingDocumentHeader(CancelStepAsync))).Failure;
        }
        else
        {
            refusal = await WithoutMovementAsync(CancelStepAsync, cancellationToken);
        }

        // Cancelled by another send meanwhile: that is what this one asked for.
        if (refusal is { } failure)
        {
            return await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceiptStatus.Cancelled, cancellationToken)
                ? (await DetailOfAsync(id, cancellationToken), null)
                : (null, Refused(failure));
        }

        return (await DetailOfAsync(id, cancellationToken), null);
    }

    /// <summary>The controlled receipt (404, 403 for a caller who may not operate there, 409 when it is not controlled) and its discrepancy (404).</summary>
    private async Task<(GoodsReceipt? Receipt, GoodsReceiptDiscrepancy? Discrepancy, OperationProblem? Problem)> DecidableAsync(
        Guid id, Guid discrepancyId, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, null, problem);
        }

        var discrepancy = await db.GoodsReceiptDiscrepancies.AsNoTracking()
            .SingleOrDefaultAsync(d => d.Id == discrepancyId && d.ReceiptId == id, cancellationToken);
        if (discrepancy is null)
        {
            return (null, null, new OperationProblem(StatusCodes.Status404NotFound, ReceiptRules.DiscrepancyNotFoundMessage));
        }

        return receipt!.Status != ReceiptStatus.Controlled
            ? (null, null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.NotControlledMessage, "receipt"))
            : (receipt, discrepancy, null);
    }

    /// <summary>The version read (409 when it is not the discrepancy's any more), the caller, the note within its length.</summary>
    private (byte[]? Version, Guid UserId, string? Note, OperationProblem? Problem) CheckStep(GoodsReceiptDiscrepancy discrepancy, string? version, string? note)
    {
        if (ReceiptRules.ParseVersion(version) is not { } read || !read.AsSpan().SequenceEqual(discrepancy.RowVersion))
        {
            return (null, Guid.Empty, null, new OperationProblem(StatusCodes.Status409Conflict, ReceiptRules.DiscrepancyChangedMessage, "version"));
        }

        if (user.UserId is not { } userId)
        {
            return (null, Guid.Empty, null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoOperateMessage));
        }

        var text = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        return text?.Length > MovementRules.ReasonLength
            ? (null, Guid.Empty, null, OperationProblem.Invalid("note", $"Not en çok {MovementRules.ReasonLength} karakter olabilir."))
            : (read, userId, text, null);
    }

    /// <summary>
    /// Where the held goods of a discrepancy stand: Hasarlı under the receipt, in its line's batch and condition. The batch
    /// is named when the receipt opened one for the line's product and lot; otherwise the pick finds it by the receipt.
    /// </summary>
    private async Task<(GoodsReceiptLine Line, StockSource Source)> HeldSourceAsync(
        GoodsReceipt receipt, GoodsReceiptDiscrepancy discrepancy, CancellationToken cancellationToken)
    {
        var line = await db.GoodsReceiptLines.AsNoTracking().SingleAsync(l => l.Id == discrepancy.LineId, cancellationToken);
        var batches = await db.Batches.AsNoTracking()
            .Where(b => b.SourceDocumentKind == DocumentKind.GoodsReceipt && b.SourceDocumentId == receipt.Id && b.ProductId == line.ProductId && b.LotNo == line.LotNo)
            .Select(b => b.Id)
            .ToListAsync(cancellationToken);
        // Hasarlı is named: while it is counted the step is told so, not that there are no goods (T2-10, K4).
        var damaged = await db.Bins.AsNoTracking().Where(b => b.BranchId == receipt.BranchId && b.Kind == BinKind.Damaged).Select(b => b.Id).SingleAsync(cancellationToken);
        return (line, new StockSource(
            BinId: damaged, BatchId: batches.Count == 1 ? batches[0] : null, ConditionId: line.ConditionId,
            Document: new DocumentRef(DocumentKind.GoodsReceipt, receipt.Id)));
    }

    /// <summary>A step with no movement (a shortage accepted, a return decided or given up, a shortage undone), in its own transaction.</summary>
    private async Task<(ReceiptDetail? Value, OperationProblem? Problem)> StepWithoutMovementAsync(
        Guid id, Guid discrepancyId, DiscrepancyStatus target, Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>> stepAsync,
        CancellationToken cancellationToken)
    {
        var refusal = await WithoutMovementAsync(stepAsync, cancellationToken);
        return await AnsweredAsync(id, discrepancyId, target, refusal, cancellationToken);
    }

    /// <summary>The step in a transaction of its own; a deadlock starts it over, and one that loses every time is refused as the posting engine would.</summary>
    private Task<PostingFailure?> WithoutMovementAsync(
        Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>> stepAsync, CancellationToken cancellationToken) =>
        StepRetry.RunAsync(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            var refusal = await stepAsync(db, cancellationToken);
            await (refusal is null ? transaction.CommitAsync(cancellationToken) : transaction.RollbackAsync(cancellationToken));
            return refusal;
        }, new PostingFailure(PostingFailureCode.Conflict, StockPosting.BusyMessage), cancellationToken);

    /// <summary>
    /// The answer of a step: the receipt when it went through, or when a send of the same step won meanwhile (the
    /// discrepancy stands where this one would have put it); otherwise the refusal.
    /// </summary>
    private async Task<(ReceiptDetail? Value, OperationProblem? Problem)> AnsweredAsync(
        Guid id, Guid discrepancyId, DiscrepancyStatus target, PostingFailure? failure, CancellationToken cancellationToken)
    {
        if (failure is null
            || await db.GoodsReceiptDiscrepancies.AsNoTracking().AnyAsync(d => d.Id == discrepancyId && d.Status == target, cancellationToken))
        {
            return (await DetailOfAsync(id, cancellationToken), null);
        }

        return (null, Refused(failure));
    }

    /// <summary>The engine's refusal of a step: a version moved or goods that moved on are conflicts, in the engine's words.</summary>
    private static OperationProblem Refused(PostingFailure failure) => failure switch
    {
        { Code: PostingFailureCode.Conflict, Field: "version" } => new OperationProblem(StatusCodes.Status409Conflict, failure.Message, "version"),
        { Code: PostingFailureCode.InsufficientStock } => new OperationProblem(StatusCodes.Status409Conflict, failure.Message),
        { Code: PostingFailureCode.Invalid, Field: { } field } when field.StartsWith("lines[", StringComparison.Ordinal) =>
            new OperationProblem(StatusCodes.Status409Conflict, failure.Message),
        _ => StockOperations.FromFailure(failure),
    };

    /// <summary>
    /// Opens a discrepancy again from <paramref name="from"/> (its decision and return forgotten) and the receipt with it;
    /// 1 when it did, 0 when the discrepancy changed, -1 when the receipt is no longer controlled.
    /// </summary>
    private async Task<int> Reopen(
        InventoryDbContext context, Guid receiptId, Guid discrepancyId, DiscrepancyStatus from, byte[] version, DateTimeOffset now, CancellationToken token)
    {
        if (await HoldControlledAsync(context, receiptId, now, token) is not null)
        {
            return -1;
        }

        var opened = await context.GoodsReceiptDiscrepancies
            .Where(d => d.Id == discrepancyId && d.Status == from && d.RowVersion == version)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(d => d.Status, DiscrepancyStatus.Open)
                    .SetProperty(d => d.DecidedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.DecidedBy, (Guid?)null)
                    .SetProperty(d => d.ReturnedAt, (DateTimeOffset?)null)
                    .SetProperty(d => d.ReturnedBy, (Guid?)null)
                    .SetProperty(d => d.Note, (string?)null)
                    .SetProperty(d => d.MovementId, (Guid?)null),
                token);
        if (opened == 1)
        {
            await context.GoodsReceipts.Where(r => r.Id == receiptId && r.ClosedAt != null)
                .ExecuteUpdateAsync(set => set.SetProperty(r => r.ClosedAt, (DateTimeOffset?)null), token);
        }

        return opened;
    }

    private static PostingFailure? ReopenFailure(int reopened) => reopened switch
    {
        1 => null,
        -1 => new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.NotControlledMessage, Field: "receipt"),
        _ => new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.DiscrepancyChangedMessage, Field: "version"),
    };

    /// <summary>
    /// The first write of every discrepancy step (review T2-01 engine M-1): the receipt row, still controlled, so steps on one
    /// receipt queue up behind each other instead of locking two discrepancies crosswise and deadlocking; a cancel takes
    /// the same row first too.
    /// </summary>
    private async Task<PostingFailure?> HoldControlledAsync(InventoryDbContext context, Guid id, DateTimeOffset now, CancellationToken token) =>
        await context.GoodsReceipts.Where(r => r.Id == id && r.Status == ReceiptStatus.Controlled)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.UpdatedAt, now).SetProperty(r => r.UpdatedBy, user.UserId), token) == 0
            ? new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.NotControlledMessage, Field: "receipt")
            : null;

    /// <summary>Closes the receipt when no discrepancy is open or waiting to be returned (K2).</summary>
    private static Task<int> CloseIfSettledAsync(InventoryDbContext context, Guid id, DateTimeOffset now, CancellationToken token) =>
        context.GoodsReceipts
            .Where(r => r.Id == id && r.Status == ReceiptStatus.Controlled && r.ClosedAt == null
                && !context.GoodsReceiptDiscrepancies.Any(d => d.ReceiptId == id && (d.Status == DiscrepancyStatus.Open || d.Status == DiscrepancyStatus.ReturnPending)))
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ClosedAt, now), token);
}
