using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Counts;

internal sealed partial class CountService
{
    /// <summary>
    /// Finishes counting. No line needs "Raf boş". Compared with the shelf: no difference closes the count at once (results
    /// written, Onaylandı, the lock lifted, no movement); a difference waits for an approver and the shelf stays locked. An
    /// area (Gelenler, Hasarlı) opens again even then: what was compared is kept as the count's results, in this very
    /// transaction, and the approval writes that difference later (T2-10, K2). The counter learns only which of the two happened. Finishing again answers the same; a cancelled count is closed.
    /// </summary>
    public async Task<(SubmitCountResult? Value, OperationProblem? Problem)> SubmitAsync(Guid id, SubmitCountRequest request, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        switch (count!.Status)
        {
            case CountStatus.PendingApproval or CountStatus.Approved:
                return (new SubmitCountResult(count.Status), null);
            case CountStatus.Cancelled:
                return (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.CancelledMessage, "count"));
        }

        return await StepRetry.RunAsync<(SubmitCountResult?, OperationProblem?)>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            // The shelf first, then the count (the order every count step takes): postings into it finish before the shelf
            // is compared, and none starts until this commits.
            await CountTaskStore.HoldShelfAsync(db, count.BinId, cancellationToken);
            if (!await HoldCountingAsync(id, cancellationToken))
            {
                await transaction.RollbackAsync(cancellationToken);
                var now = await db.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => c.Status).SingleAsync(cancellationToken);
                return now == CountStatus.Cancelled
                    ? (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.CancelledMessage, "count"))
                    : (new SubmitCountResult(now), null);
            }

            var isArea = await IsAreaAsync(count.BinId, cancellationToken);
            var counted = await CountedAsync(db, id, cancellationToken);
            if (counted.Count == 0 && !request.ConfirmEmpty)
            {
                await transaction.RollbackAsync(cancellationToken);
                return (null, OperationProblem.Invalid("confirmEmpty", isArea ? CountRules.ConfirmEmptyAreaMessage : CountRules.ConfirmEmptyMessage));
            }

            var rows = CountDifference.Compute(await SystemAsync(db, count.BinId, cancellationToken), counted);
            var at = clock.GetUtcNow();
            if (rows.Any(r => r.Differs))
            {
                if (isArea)
                {
                    await WriteResultsAsync(db, id, rows, cancellationToken);
                    await ReleaseAsync(db, count.BinId, id, cancellationToken);
                }

                await db.CountSessions.Where(c => c.Id == id).ExecuteUpdateAsync(
                    set => set
                        .SetProperty(c => c.Status, CountStatus.PendingApproval)
                        .SetProperty(c => c.SubmittedAt, at)
                        .SetProperty(c => c.SubmittedBy, user.UserId),
                    cancellationToken);
                notifications.Clear();
                await notifications.AddNextAsync(
                    NotificationKind.CountApproval, count.BranchId, new DocumentRef(DocumentKind.CountSession, id), cancellationToken);
                await notifications.SaveAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
                notifications.Publish();
                return (new SubmitCountResult(CountStatus.PendingApproval), null);
            }

            await db.CountSessions.Where(c => c.Id == id).ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, CountStatus.Approved)
                    .SetProperty(c => c.SubmittedAt, at)
                    .SetProperty(c => c.SubmittedBy, user.UserId)
                    .SetProperty(c => c.ReviewedAt, at)
                    .SetProperty(c => c.HadDifference, false),
                cancellationToken);
            await WriteResultsAsync(db, id, rows, cancellationToken);
            await ReleaseAsync(db, count.BinId, id, cancellationToken);
            var tasks = await CountTaskStore.CloseAsync(db, count.BinId, CountTaskCloseKind.Counted, id, user.UserId, at, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            TaskClosedAt = tasks > 0 ? count.BranchId : null;
            return (new SubmitCountResult(CountStatus.Approved), null);
        }, (null, Busy), cancellationToken);
    }

    /// <summary>
    /// What an approver sees of a count waiting for approval: the lines, per key the counted, the system's quantity (of an area,
    /// the one at the finish) and the difference (differing keys first), the stamp to send back, and goods that came in since the start.
    /// </summary>
    public async Task<(CountReview? Value, OperationProblem? Problem)> ReviewAsync(Guid id, CancellationToken cancellationToken)
    {
        var (count, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (count!.Status != CountStatus.PendingApproval)
        {
            return (null, OperationProblem.Invalid("count", count.Status == CountStatus.Counting ? CountRules.NotFinishedMessage : CountRules.NotPendingMessage));
        }

        var isArea = await IsAreaAsync(count.BinId, cancellationToken);
        var (system, counted, stamp) = await ComparedAsync(db, count, isArea, cancellationToken);
        var detail = await DetailOfAsync(id, cancellationToken);
        var products = await catalog.FindManyAsync([.. system.Select(s => s.ProductId).Union(counted.Select(c => c.ProductId))], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => new { c.Name, c.Priority }, cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var differences = CountDifference.Compute(
            system, counted, p => products.GetValueOrDefault(p)?.InternalCode, c => conditions.GetValueOrDefault(c)?.Priority ?? 0);
        var elsewhere = await ElsewhereAsync(count, [.. differences.Where(r => r.Difference > 0).Select(r => r.ProductId).Distinct()], cancellationToken);
        var rows = differences
            .OrderBy(r => r.Differs ? 0 : 1)
            .Select(r =>
            {
                var product = products.GetValueOrDefault(r.ProductId);
                var unit = product?.BaseUnitId ?? Guid.Empty;
                return new CountReviewRow(
                    r.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    r.ConditionId,
                    conditions.GetValueOrDefault(r.ConditionId)?.Name ?? string.Empty,
                    unit,
                    units.GetValueOrDefault(unit, string.Empty),
                    r.System,
                    r.Counted,
                    r.Difference)
                {
                    Elsewhere = r.Difference > 0 ? [.. elsewhere[r.ProductId]] : [],
                };
            })
            .ToList();
        var entries = await EntriesSinceStartAsync(count, isArea ? count.SubmittedAt : null, cancellationToken);
        var review = new CountReview(detail.Header, detail.Lines, rows, stamp, entries) { Held = await HeldGoodsAsync(count.BinId, cancellationToken) };
        if (!isArea)
        {
            return (review, null);
        }

        var around = await AroundAsync(count, differences, stamp, cancellationToken);
        var named = rows.DistinctBy(r => r.ProductId).ToDictionary(r => r.ProductId);
        return (review with
        {
            Stamp = around.Stamp,
            InDocuments = [.. around.InDocuments
                .Select(g => (Goods: g, Row: named[g.ProductId]))
                .OrderBy(g => g.Row.InternalCode, StringComparer.Ordinal).ThenBy(g => g.Goods.State).ThenBy(g => g.Goods.Code, StringComparer.Ordinal)
                .Select(g => new CountDocumentGoods(
                    g.Goods.Document, g.Goods.Code ?? string.Empty, g.Goods.State, g.Row.ProductId, g.Row.InternalCode, g.Row.Designation, g.Goods.Quantity, g.Row.BaseUnitName))],
            MovedSinceFinish = [.. around.Moved
                .Select(m => (Goods: m, Row: named[m.ProductId]))
                .Select(m => new CountMovedSince(
                    m.Row.ProductId, m.Row.InternalCode, m.Row.Designation, m.Goods.Kind, m.Goods.Document, m.Goods.Code, m.Goods.CameIn, m.Goods.Quantity, m.Row.BaseUnitName, m.Goods.At))],
        }, null);
    }

    /// <summary>
    /// Writes the difference (Counts.Approve): (1) a key that already wrote this approval answers with it; (2) the count
    /// waits for approval; (3) the reason of scope CountDifference, its note when it asks for one; (4) the stamp the approver
    /// saw still matches the shelf and the count, and for an area what stood beside them (<see cref="AroundAsync"/>); (5) one CountAdjustment movement carrying the count (its own lock lets it
    /// through) whose in-transaction step closes the count, checks the shelf now holds what was counted, writes the results
    /// and lifts the lock. A refusal of the engine leaves the count waiting and locked. An area is open meanwhile, so its
    /// difference is the one kept at the finish and goes onto the stock of now (T2-10, K2); the step checks instead that it is
    /// still that finish, that nobody put the same mistake right since (<see cref="CorrectedSinceAsync"/>) and that goods counted
    /// over were not booked since (<see cref="BookedSinceAsync"/>).
    /// </summary>
    public async Task<(ApproveCountResult? Value, OperationProblem? Problem)> ApproveAsync(Guid id, ApproveCountRequest request, CancellationToken cancellationToken)
    {
        if (FormRules.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return (null, wrongKey);
        }

        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        if (await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken) is { } keyed)
        {
            return keyed.Kind == MovementKind.CountAdjustment && keyed.DocumentKind == DocumentKind.CountSession && keyed.DocumentId == id
                ? (await ApprovedAgainAsync(id, keyed.Id, cancellationToken), null)
                : (null, new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey"));
        }

        switch (count!.Status)
        {
            case CountStatus.Counting:
                return (null, OperationProblem.Invalid("count", count.ReturnNote is null ? CountRules.NotFinishedMessage : CountRules.ReturnedMessage));
            case CountStatus.Approved when count.ApprovalKey == request.IdempotencyKey:
                // This approval, sent again, that wrote no movement because nothing differed any more (review 12, M-2).
                return (new ApproveCountResult(null, true, 0, 0), null);
            case CountStatus.Approved:
                return (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.ApprovedElsewhereMessage, "count"));
            case CountStatus.Cancelled:
                return (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.CancelledMessage, "count"));
        }

        if (user.UserId is not { } reviewer)
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoOperateMessage));
        }

        var reason = await db.StockReasons.AsNoTracking()
            .SingleOrDefaultAsync(r => r.Id == request.ReasonId && r.Scope == StockReasonScope.CountDifference && r.IsActive, cancellationToken);
        if (reason is null)
        {
            return (null, OperationProblem.Invalid("reasonId", StockOperations.ReasonNotFoundMessage));
        }

        if (StockReasonRules.CheckNote(reason.RequiresNote, reason.Name, request.Note) is { } wrongNote)
        {
            return (null, OperationProblem.Invalid(wrongNote));
        }

        var isArea = await IsAreaAsync(count.BinId, cancellationToken);
        var (system, counted, stamp) = await ComparedAsync(db, count, isArea, cancellationToken);
        var rows = CountDifference.Compute(system, counted);
        // An area's approver judged by the goods in documents and what moved since, too. Checked here only: what matters of it is
        // looked at again inside the posting.
        var seen = isArea ? (await AroundAsync(count, rows, stamp, cancellationToken)).Stamp : stamp;
        if (!string.Equals(seen, request.Stamp, StringComparison.OrdinalIgnoreCase))
        {
            return await ClosedMeanwhileAsync(id, request.IdempotencyKey!, cancellationToken)
                ?? (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.StampMessageOf(isArea), "stamp"));
        }

        if (await ConditionGoneAsync(rows, cancellationToken) is { } gone)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.ConditionGoneMessage(gone)));
        }

        var text = StockReasonRules.Text(reason.Name, request.Note);
        var document = new DocumentRef(DocumentKind.CountSession, id);
        var lines = rows.Where(r => r.Differs).Select(r => r.Difference < 0
                ? new PostingLine(r.ProductId, -r.Difference, From: new StockSource(BinId: count.BinId, ConditionId: r.ConditionId))
                : new PostingLine(r.ProductId, r.Difference, To: new StockTarget(count.BinId, r.ConditionId), Batch: new NewBatch(SourceDocument: document)))
            .ToList();
        var (shortages, surpluses) = (rows.Count(r => r.Difference < 0), rows.Count(r => r.Difference > 0));
        var tasks = 0; // closed by the attempt that is committed
        var key = request.IdempotencyKey;
        var countedTotals = CountDifference.Totals(counted);

        // The count closes with its movement: the step runs in the posting's transaction just before the movement is
        // written, after the balances changed, and its refusal rolls the whole posting back.
        async Task<PostingFailure?> CloseAsync(InventoryDbContext context, CancellationToken ct)
        {
            var at = clock.GetUtcNow();
            var closed = await context.CountSessions.Where(c => c.Id == id && c.Status == CountStatus.PendingApproval).ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, CountStatus.Approved)
                    .SetProperty(c => c.ReviewedAt, at)
                    .SetProperty(c => c.ReviewedBy, reviewer)
                    .SetProperty(c => c.ReasonId, reason.Id)
                    .SetProperty(c => c.ReasonText, text)
                    .SetProperty(c => c.ApprovalKey, key)
                    .SetProperty(c => c.HadDifference, lines.Count > 0),
                ct);
            if (closed == 0)
            {
                var state = await context.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => c.Status).SingleAsync(ct);
                return new PostingFailure(
                    PostingFailureCode.Conflict,
                    state == CountStatus.Approved ? CountRules.ApprovedElsewhereMessage : CountRules.MovedOnMessage(state),
                    Field: "count");
            }

            if (isArea)
            {
                // The engine holds the area's row exclusively for its own count, so nothing passes the area while this looks.
                var finish = await context.CountSessions.AsNoTracking().SingleAsync(c => c.Id == id, ct);
                if (!string.Equals((await ComparedAsync(context, finish, isArea: true, ct)).Stamp, stamp, StringComparison.OrdinalIgnoreCase))
                {
                    return new PostingFailure(PostingFailureCode.Conflict, CountRules.StampMessageOf(isArea: true), Field: "stamp");
                }

                if (await CorrectedSinceAsync(context, count.BinId, finish.SubmittedAt!.Value, [.. lines.Select(l => l.ProductId).Distinct()], ct))
                {
                    return new PostingFailure(PostingFailureCode.Conflict, CountRules.CorrectedSinceMessage);
                }

                if (await BookedSinceAsync(context, finish, [.. rows.Where(r => r.Difference > 0).Select(r => r.ProductId).Distinct()], ct) is { } booked)
                {
                    return new PostingFailure(PostingFailureCode.Conflict, CountRules.BookedSinceMessage(booked));
                }

                tasks = await CountTaskStore.CloseAsync(context, count.BinId, CountTaskCloseKind.Counted, id, reviewer, at, ct, answeredUntil: finish.SubmittedAt);
                return null;
            }

            // The shelf must now hold what was counted, key by key: anything else means it changed since the stamp.
            var after = CountDifference.Totals(await SystemAsync(context, count.BinId, ct));
            if (after.Count != countedTotals.Count(t => t.Value != 0)
                || after.Any(a => countedTotals.GetValueOrDefault(a.Key) != a.Value))
            {
                return new PostingFailure(PostingFailureCode.Conflict, CountRules.StampMessage, Field: "stamp");
            }

            await WriteResultsAsync(context, id, rows, ct);
            // Lifting the lock takes the shelf's row exclusively, so no mark is under way while its task closes (T2-05, K5).
            await ReleaseAsync(context, count.BinId, id, ct);
            tasks = await CountTaskStore.CloseAsync(context, count.BinId, CountTaskCloseKind.Counted, id, reviewer, at, ct);
            return null;
        }

        if (lines.Count == 0)
        {
            // Nothing differs any more (goods came in meanwhile while entries were allowed): close without a movement.
            return await StepRetry.RunAsync<(ApproveCountResult?, OperationProblem?)>(db, async () =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                await CountTaskStore.HoldShelfAsync(db, count.BinId, cancellationToken);
                if (await CloseAsync(db, cancellationToken) is { } refused)
                {
                    await transaction.RollbackAsync(cancellationToken);
                    return await ClosedMeanwhileAsync(id, request.IdempotencyKey!, cancellationToken) ?? (null, StockOperations.FromFailure(refused));
                }

                await transaction.CommitAsync(cancellationToken);
                TaskClosedAt = tasks > 0 ? count.BranchId : null;
                return (new ApproveCountResult(null, false, 0, 0), null);
            }, (null, Busy), cancellationToken);
        }

        var outcome = await posting.PostAsync(
            new PostingRequest(MovementKind.CountAdjustment, lines, request.IdempotencyKey, text, Document: document,
                NewDocument: new PostingDocumentHeader(CloseAsync)),
            new PostingActor(reviewer),
            cancellationToken);
        if (outcome.Failure is { } failure)
        {
            if (await ClosedMeanwhileAsync(id, request.IdempotencyKey!, cancellationToken) is { } closed)
            {
                return closed;
            }

            return (null, isArea && failure.Code == PostingFailureCode.InsufficientStock
                ? await ShortOfGoodsAsync(id, stamp, lines, cancellationToken)
                : StockOperations.FromFailure(failure));
        }

        TaskClosedAt = tasks > 0 ? count.BranchId : null;
        return (new ApproveCountResult(outcome.Posted!.MovementId, outcome.Posted.AlreadyPosted, shortages, surpluses), null);
    }

    /// <summary>
    /// Sends a count back to counting ("Yeniden say"); the note goes to the counter. A shelf stayed locked and keeps its lines. An
    /// area was open meanwhile, so its lines say nothing any more: it is locked again and counted from the start, and what its
    /// finish compared goes with that finish (T2-10, K2). The bin's row is taken first, as every count step does, so no goods
    /// pass between the two.
    /// </summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> ReturnAsync(Guid id, ReturnCountRequest request, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var note = request.Note?.Trim();
        if (string.IsNullOrEmpty(note))
        {
            return (null, OperationProblem.Invalid("note", CountRules.ReturnNoteMessage));
        }

        if (note.Length > CountLimits.NoteLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {CountLimits.NoteLength} karakter olabilir."));
        }

        var isArea = await IsAreaAsync(count!.BinId, cancellationToken);
        var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await CountTaskStore.HoldShelfAsync(db, count.BinId, cancellationToken);
            var returned = await db.CountSessions.Where(c => c.Id == id && c.Status == CountStatus.PendingApproval).ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, CountStatus.Counting)
                    .SetProperty(c => c.ReturnNote, note)
                    .SetProperty(c => c.SubmittedAt, (DateTimeOffset?)null)
                    .SetProperty(c => c.SubmittedBy, (Guid?)null)
                    .SetProperty(c => c.ReviewedAt, c => isArea ? clock.GetUtcNow() : c.ReviewedAt)
                    .SetProperty(c => c.UpdatedAt, clock.GetUtcNow())
                    .SetProperty(c => c.UpdatedBy, user.UserId),
                cancellationToken);
            if (returned == 1)
            {
                await db.CountResults.Where(r => r.SessionId == id).ExecuteDeleteAsync(cancellationToken);
                if (isArea)
                {
                    await db.CountLines.Where(l => l.SessionId == id).ExecuteDeleteAsync(cancellationToken);
                }

                var locked = await db.Bins.Where(b => b.Id == count.BinId && (b.CountLockId == null || b.CountLockId == id))
                    .ExecuteUpdateAsync(set => set.SetProperty(b => b.CountLockId, id), cancellationToken);
                if (locked == 0)
                {
                    throw new InvalidOperationException($"Count {id} went back to counting, but another count holds its bin {count.BinId}.");
                }

                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                await transaction.RollbackAsync(cancellationToken);
                var now = await db.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.Status, c.ReturnNote }).SingleAsync(cancellationToken);
                // Sent back already with this note (a repeated tap) is answered the same.
                if (now.Status != CountStatus.Counting || now.ReturnNote != note)
                {
                    return OperationProblem.Invalid("count", CountRules.NotPendingMessage);
                }
            }

            return null;
        }, Busy, cancellationToken);

        return refused is null ? (await DetailOfAsync(id, cancellationToken), null) : (null, refused);
    }

    /// <summary>
    /// Cancels an open count: nothing is written to stock, the lines stay for the record, the lock is lifted, what an area's
    /// finish compared is dropped (T2-10). A counting
    /// count by one who counts or approves; a count waiting for approval only by an approver. Cancelling again answers the same.
    /// </summary>
    public async Task<(CountDetail? Value, OperationProblem? Problem)> CancelAsync(Guid id, CancelCountRequest request, CancellationToken cancellationToken)
    {
        var (count, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > MovementRules.ReasonLength)
        {
            return (null, OperationProblem.Invalid("note", $"Not en çok {MovementRules.ReasonLength} karakter olabilir."));
        }

        switch (count!.Status)
        {
            case CountStatus.Cancelled:
                return (await DetailOfAsync(id, cancellationToken), null);
            case CountStatus.Approved:
                return (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.ApprovedMessage, "count"));
            case CountStatus.PendingApproval when !await operations.MayAsync(InventoryPermissions.CountsApprove):
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.CancelPendingMessage));
            case CountStatus.Counting when !await operations.MayAsync(InventoryPermissions.CountsPerform) && !await operations.MayAsync(InventoryPermissions.CountsApprove):
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, CountRules.NoOperateMessage));
        }

        var refused = await StepRetry.RunAsync<OperationProblem?>(db, async () =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            await CountTaskStore.HoldShelfAsync(db, count.BinId, cancellationToken);
            // Only the state it was in when the caller's right was checked: a count that moved on meanwhile is read again.
            var cancelled = await db.CountSessions.Where(c => c.Id == id && c.Status == count.Status).ExecuteUpdateAsync(
                set => set
                    .SetProperty(c => c.Status, CountStatus.Cancelled)
                    .SetProperty(c => c.ReviewedAt, clock.GetUtcNow())
                    .SetProperty(c => c.ReviewedBy, user.UserId)
                    .SetProperty(c => c.ReasonText, note),
                cancellationToken);
            if (cancelled == 0)
            {
                await transaction.RollbackAsync(cancellationToken);
                var now = await db.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => c.Status).SingleAsync(cancellationToken);
                // Lost to another step: say what the count became (finished, sent back or approved; review 12, M-4).
                return now == CountStatus.Cancelled
                    ? null
                    : new OperationProblem(StatusCodes.Status409Conflict, CountRules.MovedOnMessage(now), "count");
            }

            await db.CountResults.Where(r => r.SessionId == id).ExecuteDeleteAsync(cancellationToken);
            await ReleaseAsync(db, count.BinId, id, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return null;
        }, Busy, cancellationToken);

        return refused is null ? (await DetailOfAsync(id, cancellationToken), null) : (null, refused);
    }

    /// <summary>
    /// An approval that lost to another step on the same count (it read the shelf or posted after the other closed it or
    /// sent it back): the answer of the count's state, the first answer when that step was this same approval, or null
    /// while the count is still waiting.
    /// </summary>
    private async Task<(ApproveCountResult? Value, OperationProblem? Problem)?> ClosedMeanwhileAsync(Guid id, string key, CancellationToken cancellationToken)
    {
        var now = await db.CountSessions.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.Status, c.ApprovalKey }).SingleAsync(cancellationToken);
        if (now.Status == CountStatus.Approved && now.ApprovalKey == key)
        {
            return await operations.FindKeyedAsync(key, cancellationToken) is { } keyed && keyed.DocumentKind == DocumentKind.CountSession && keyed.DocumentId == id
                ? (await ApprovedAgainAsync(id, keyed.Id, cancellationToken), null)
                : (new ApproveCountResult(null, true, 0, 0), null);
        }

        return now.Status switch
        {
            CountStatus.PendingApproval => null,
            CountStatus.Approved => (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.ApprovedElsewhereMessage, "count")),
            _ => (null, new OperationProblem(StatusCodes.Status409Conflict, CountRules.MovedOnMessage(now.Status), "count")),
        };
    }

    /// <summary>
    /// The code of a card whose surplus cannot be written in the condition it was counted in any more: the condition was made
    /// passive, or the card's category stopped tracking conditions, after counting (review 12, M-3). The engine would refuse
    /// it with a message about a line; the approver needs to know to send the count back. Null when every surplus fits.
    /// </summary>
    private async Task<string?> ConditionGoneAsync(IReadOnlyList<CountComparison> rows, CancellationToken cancellationToken)
    {
        var surpluses = rows.Where(r => r.Difference > 0).ToList();
        if (surpluses.Count == 0)
        {
            return null;
        }

        var products = await catalog.FindManyAsync([.. surpluses.Select(r => r.ProductId).Distinct()], cancellationToken);
        var conditions = (await db.StorageConditions.AsNoTracking().ToListAsync(cancellationToken)).Select(StorageConditionWriter.ToInfo).ToList();
        return surpluses
            .Where(r => products.TryGetValue(r.ProductId, out var product)
                && StorageConditionRules.ForEntry(product.TracksStorageCondition, r.ConditionId, conditions).Problem is not null)
            .Select(r => products[r.ProductId].InternalCode)
            .FirstOrDefault();
    }

    /// <summary>An approval answered again from what it wrote: the movement, and the shortages and surpluses of the results.</summary>
    private async Task<ApproveCountResult> ApprovedAgainAsync(Guid id, Guid movementId, CancellationToken cancellationToken)
    {
        var results = await db.CountResults.AsNoTracking().Where(r => r.SessionId == id).Select(r => r.CountedQuantity - r.SystemQuantity).ToListAsync(cancellationToken);
        return new ApproveCountResult(movementId, true, results.Count(d => d < 0), results.Count(d => d > 0));
    }

    /// <summary>Whether an area is counted (Gelenler, Hasarlı), not a shelf: it is locked only while it is counted (T2-10, K2).</summary>
    private Task<bool> IsAreaAsync(Guid binId, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().AnyAsync(b => b.Id == binId && b.Kind != BinKind.Shelf, cancellationToken);

    private async Task<string> LinesFullAsync(Guid binId, CancellationToken cancellationToken) =>
        await IsAreaAsync(binId, cancellationToken) ? CountRules.LinesFullAreaMessage : CountRules.LinesFullMessage;

    /// <summary>
    /// What a finished count compares and the stamp of it: a shelf, which is still locked, as it stands; an area as it stood at
    /// the finish. An area's stamp carries the finish too: one sent back and finished again is another one, even with the same numbers.
    /// </summary>
    private static async Task<(List<CountKeyQuantity> System, List<CountKeyQuantity> Counted, string Stamp)> ComparedAsync(
        InventoryDbContext context, CountSession count, bool isArea, CancellationToken cancellationToken)
    {
        var counted = await CountedAsync(context, count.Id, cancellationToken);
        var system = !isArea
            ? await SystemAsync(context, count.BinId, cancellationToken)
            : await context.CountResults.AsNoTracking()
                .Where(r => r.SessionId == count.Id && r.SystemQuantity > 0)
                .Select(r => new CountKeyQuantity(r.ProductId, r.ConditionId, r.SystemQuantity))
                .ToListAsync(cancellationToken);
        return (system, counted, CountReviewStamp.Compute(system, counted, isArea ? count.SubmittedAt : null));
    }

    /// <summary>
    /// Whether the record of any of these products in the area was put right since the count was finished: a movement from before
    /// it was undone, or a correction or a condition change was written. No goods moved then, so the mistake the count found may
    /// be gone from the book already, and its difference would write it a second time. What came, went or was undone after the
    /// finish alone changes nothing the counter saw.
    /// </summary>
    private static Task<bool> CorrectedSinceAsync(
        InventoryDbContext context, Guid binId, DateTimeOffset finishedAt, IReadOnlyList<Guid> products, CancellationToken cancellationToken) =>
        (from l in context.StockMovementLines.AsNoTracking()
         join m in context.StockMovements on l.MovementId equals m.Id
         where products.Contains(l.ProductId) && m.CreatedAt >= finishedAt
             && (l.FromBinId == binId || l.ToBinId == binId)
             && (m.Kind == MovementKind.Correction || m.Kind == MovementKind.ConditionChange
                 || (m.Kind == MovementKind.Reversal && context.StockMovements.Any(o => o.Id == m.ReversesMovementId && o.CreatedAt < finishedAt)))
         select l.Id).AnyAsync(cancellationToken);

    /// <summary>
    /// What an area's approval answers when it finds less free goods than its shortage: another finish came meanwhile; or the
    /// rest lies there still but waits for a decision (T2-10, K5); or the goods left since the finish.
    /// </summary>
    private async Task<OperationProblem> ShortOfGoodsAsync(Guid id, string stamp, IReadOnlyList<PostingLine> lines, CancellationToken cancellationToken)
    {
        var now = await db.CountSessions.AsNoTracking().SingleAsync(c => c.Id == id, cancellationToken);
        if (!string.Equals((await ComparedAsync(db, now, isArea: true, cancellationToken)).Stamp, stamp, StringComparison.OrdinalIgnoreCase))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, CountRules.StampMessageOf(isArea: true), "stamp");
        }

        var place = await db.Bins.AsNoTracking().Where(b => b.Id == now.BinId).Select(b => b.Kind).SingleAsync(cancellationToken);
        var there = CountDifference.Totals(await SystemAsync(db, now.BinId, cancellationToken));
        return new OperationProblem(StatusCodes.Status409Conflict, CountRules.ShortOfGoodsMessage(
            place, lines.All(l => l.From is not { ConditionId: { } condition } || there.GetValueOrDefault((l.ProductId, condition)) >= l.Quantity)));
    }

    /// <summary>The goods of receipts that wait in Hasarlı for a decision, by receipt, the oldest first (T2-10, K5); for the approver only.</summary>
    private async Task<IReadOnlyList<CountHeldGoods>> HeldGoodsAsync(Guid binId, CancellationToken cancellationToken)
    {
        var held = await (
            from q in db.StockQuants.AsNoTracking()
            join r in db.GoodsReceipts on q.DocumentId equals r.Id
            join c in db.StorageConditions on q.ConditionId equals c.Id
            where q.BinId == binId && q.Quantity > 0 && q.BinKind == BinKind.Damaged && q.DocumentKind == DocumentKind.GoodsReceipt
            group q.Quantity by new { r.Id, r.Code, q.ProductId, c.Name } into g
            orderby g.Key.Code
            select new { g.Key, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. held.Select(h => h.Key.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        return [.. held.Select(h =>
        {
            var product = products.GetValueOrDefault(h.Key.ProductId);
            return new CountHeldGoods(
                h.Key.Id, h.Key.Code, h.Key.ProductId, product?.InternalCode ?? string.Empty, product?.Designation ?? string.Empty, h.Key.Name, h.Quantity,
                units.GetValueOrDefault(product?.BaseUnitId ?? Guid.Empty, string.Empty));
        })];
    }

    /// <summary>
    /// What the shelf holds per key: its balances outside any document (a shelf holds none), over zero; in Hasarlı the goods that
    /// wait for a decision too, which who counts cannot tell from the others (T2-10, K5). Called with the posting's context
    /// inside its transaction, it sees the balances the movement just changed.
    /// </summary>
    private static async Task<List<CountKeyQuantity>> SystemAsync(InventoryDbContext context, Guid binId, CancellationToken cancellationToken) =>
        await context.StockQuants.AsNoTracking()
            .Where(q => q.BinId == binId && q.Quantity > 0
                && (q.DocumentKind == DocumentKind.None || (q.BinKind == BinKind.Damaged && q.DocumentKind == DocumentKind.GoodsReceipt)))
            .GroupBy(q => new { q.ProductId, q.ConditionId })
            .Select(g => new CountKeyQuantity(g.Key.ProductId, g.Key.ConditionId, g.Sum(q => q.Quantity)))
            .ToListAsync(cancellationToken);

    private static async Task<List<CountKeyQuantity>> CountedAsync(InventoryDbContext context, Guid id, CancellationToken cancellationToken) =>
        await context.CountLines.AsNoTracking()
            .Where(l => l.SessionId == id)
            .Select(l => new CountKeyQuantity(l.ProductId, l.ConditionId, l.Quantity))
            .ToListAsync(cancellationToken);

    /// <summary>
    /// Goods put on the shelf since the count started by anything but the count itself (only while entries are let in). What came
    /// into an area after <paramref name="until"/>, its finish, has no part in the difference, nor what came before it was last
    /// sent back: it was counted from the start then. An entry cannot be undone in between, for nothing leaves a place that is counted.
    /// </summary>
    private async Task<List<CountEntrySinceStart>> EntriesSinceStartAsync(CountSession count, DateTimeOffset? until, CancellationToken cancellationToken)
    {
        var since = until is null ? count.CreatedAt : count.ReviewedAt ?? count.CreatedAt;
        var entries = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where l.ToBinId == count.BinId && m.CreatedAt >= since && (until == null || m.CreatedAt < until)
                && !(m.DocumentKind == DocumentKind.CountSession && m.DocumentId == count.Id)
            orderby m.CreatedAt, l.LineNo
            select new { l.ProductId, l.Quantity, m.CreatedAt })
            .ToListAsync(cancellationToken);
        if (entries.Count == 0)
        {
            return [];
        }

        var products = await catalog.FindManyAsync([.. entries.Select(e => e.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        return [.. entries.Select(e =>
        {
            var product = products.GetValueOrDefault(e.ProductId);
            return new CountEntrySinceStart(
                e.ProductId,
                product?.InternalCode ?? string.Empty,
                product?.Designation ?? string.Empty,
                e.Quantity,
                units.GetValueOrDefault(product?.BaseUnitId ?? Guid.Empty, string.Empty),
                e.CreatedAt);
        })];
    }

    /// <summary>What a count compared, per key that is not zero on both sides: with the close of a shelf's, with the finish of an area's.</summary>
    private static async Task WriteResultsAsync(InventoryDbContext context, Guid id, IReadOnlyList<CountComparison> rows, CancellationToken cancellationToken)
    {
        context.CountResults.AddRange(rows.Select(r => new CountResult
        {
            SessionId = id,
            ProductId = r.ProductId,
            ConditionId = r.ConditionId,
            SystemQuantity = r.System,
            CountedQuantity = r.Counted,
        }));
        await context.SaveChangesAsync(cancellationToken);
    }

    /// <summary>Lifts the shelf's lock, only if this count holds it.</summary>
    private static Task<int> ReleaseAsync(InventoryDbContext context, Guid binId, Guid id, CancellationToken cancellationToken) =>
        context.Bins.Where(b => b.Id == binId && b.CountLockId == id).ExecuteUpdateAsync(set => set.SetProperty(b => b.CountLockId, (Guid?)null), cancellationToken);
}
