using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// Fazla mal (T2-06, K18, owner answer S30): more arrived than was sent, or something else. The receiver reports it, which
/// moves nothing; only the sender knows whether the goods are its own, so it adds them to the transfer or rejects the report.
/// </summary>
internal sealed partial class TransferService
{
    public const string NothingSentMessage = "Fazla mal, yola çıkmış ya da teslim alınmış transfere bildirilir.";

    public const string SurplusNotFoundMessage = "Fazla mal bildirimi bulunamadı.";

    public const string SurplusResolvedMessage = "Bu fazla mal bildirimi karara bağlanmış.";

    public const string NoSurplusMessage = "Fazla mala malı gönderen lokasyon karar verir; orada yetkiniz yok.";

    /// <summary>
    /// The receiver's report. Its id is made from the form's key, so the same form sent again finds the same report; nothing
    /// shows in the receiver's stock until the sender adds the goods and they are taken over like the rest.
    /// </summary>
    public async Task<TransferOutcome> ReportSurplusAsync(Guid id, ReportSurplusRequest request, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(transfer!.TargetBranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoReceiveMessage);
        }

        if (PickListService.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > TransferLimits.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {TransferLimits.NoteLength} karakter olabilir.");
        }

        var (lines, wrong) = await ResolveLinesAsync([new TransferProduct(request.ProductId, request.Quantity, request.UnitId)], cancellationToken);
        if (wrong is not null)
        {
            // The form has one product, so its fields are its own and not a line's.
            return wrong with { Field = wrong.Field?.Replace("lines[0].", string.Empty, StringComparison.Ordinal) };
        }

        var surplus = new TransferSurplus
        {
            Id = TransferRules.SurplusIdFor(transfer.CompanyId, request.IdempotencyKey!),
            TransferId = id,
            ProductId = lines![0].ProductId,
            Quantity = lines[0].Quantity,
            Note = note,
            State = TransferSurplusState.Open,
            CreatedAt = clock.GetUtcNow(),
            CreatedBy = user.UserId,
        };
        if (await ReportedAsync(surplus, cancellationToken) is { } reported)
        {
            return reported;
        }

        if (transfer.Status is not (TransferStatus.OnTheWay or TransferStatus.Received))
        {
            return Conflict(NothingSentMessage);
        }

        db.TransferSurpluses.Add(surplus);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, TransferModel.SurplusPrimaryKey))
        {
            // The same form, sent twice at once: the other one won.
            db.ChangeTracker.Clear();
            return (await ReportedAsync(surplus, cancellationToken))!;
        }

        db.ChangeTracker.Clear();
        return new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>What a key already reported: answered as the transfer stands, or 409 when the form is another one; null for a new key.</summary>
    private async Task<TransferOutcome?> ReportedAsync(TransferSurplus form, CancellationToken cancellationToken)
    {
        var written = await db.TransferSurpluses.AsNoTracking().SingleOrDefaultAsync(s => s.Id == form.Id, cancellationToken);
        return written is null ? null
            : (written.TransferId, written.ProductId, written.Quantity, written.Note) == (form.TransferId, form.ProductId, form.Quantity, form.Note)
                ? new TransferOutcome(await ReadDetailAsync(form.TransferId, cancellationToken), null)
                : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
    }

    /// <summary>
    /// Sevke ekle: the reported goods left with the vehicle, so they go from a shelf or Gelenler of the sender to its Yoldaki
    /// with a slip of their own (S31), held to allocations and to counts in progress like every exit; a transfer that was
    /// closed is on the way again, and the receiver takes them over as usual.
    /// </summary>
    public Task<TransferOutcome> AddSurplusAsync(Guid id, Guid surplusId, AddSurplusRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryAddSurplusAsync(id, surplusId, request, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TryAddSurplusAsync(Guid id, Guid surplusId, AddSurplusRequest request, CancellationToken cancellationToken)
    {
        var (transfer, surplus, problem) = await DecidedHereAsync(id, surplusId, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var (replaying, wrong) = await CheckStepAsync(id, request.IdempotencyKey, [surplus!], MovementKind.TransferDispatch, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (!replaying && surplus!.State != TransferSurplusState.Open)
        {
            return Conflict(SurplusResolvedMessage);
        }

        var mayOverride = request.OverrideAllocation && await operations.MayAsync(InventoryPermissions.AllocationOverride);
        if (request.OverrideAllocation && !mayOverride)
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, StockPosting.OverrideMessage);
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var onTheWay = await AreaAsync(transfer!.SourceBranchId, BinKind.InTransit, cancellationToken);
        var writeSlip = WriteSlip(transfer);
        var posting = new PostingRequest(
            MovementKind.TransferDispatch,
            [new PostingLine(
                surplus!.ProductId, surplus.Quantity,
                From: new StockSource(transfer.SourceBranchId, BinId: request.FromBinId),
                To: new StockTarget(onTheWay, Document: document))],
            request.IdempotencyKey,
            Document: document,
            Fingerprint: StockOperations.Fingerprint("surplus:" + surplusId.ToString("N")),
            NewDocument: new PostingDocumentHeader((context, ct) => AddToWayAsync(context, id, surplusId, ct))
            {
                FinishAsync = async (context, movementId, ct) =>
                {
                    await writeSlip(context, movementId, ct);
                    // The row is this step's own since it was taken; only now there is a movement to name.
                    await context.TransferSurpluses.Where(s => s.Id == surplusId)
                        .ExecuteUpdateAsync(set => set.SetProperty(s => s.MovementId, movementId), ct);
                },
            },
            OverrideAllocation: request.OverrideAllocation);
        var outcome = await PostStepAsync(id, posting, cancellationToken, _ => null, mayOverride);
        return outcome.Operation is { } written ? outcome with { Slip = await SlipOfAsync(written.MovementId, cancellationToken) } : outcome;
    }

    /// <summary>The document step of "Sevke ekle" (K6, K7): the header, which is the lock, is on the way again; then the report, which is added once.</summary>
    private async Task<PostingFailure?> AddToWayAsync(InventoryDbContext context, Guid id, Guid surplusId, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var sent = await context.Transfers
            .Where(t => t.Id == id && (t.Status == TransferStatus.OnTheWay || t.Status == TransferStatus.Received))
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(t => t.Status, TransferStatus.OnTheWay)
                    .SetProperty(t => t.ReceivedAt, (DateTimeOffset?)null)
                    .SetProperty(t => t.UpdatedAt, now)
                    .SetProperty(t => t.UpdatedBy, user.UserId),
                cancellationToken);
        return sent == 0 ? new PostingFailure(PostingFailureCode.Conflict, NothingSentMessage)
            : await ResolveAsync(context, surplusId, TransferSurplusState.Added, null, cancellationToken) ? null
            : new PostingFailure(PostingFailureCode.Conflict, SurplusResolvedMessage);
    }

    /// <summary>
    /// Reddet: the goods are not the sender's to add; the reason goes back to the receiver. The same rejection sent again is
    /// answered as it stands, like a cancelling.
    /// </summary>
    public async Task<TransferOutcome> RejectSurplusAsync(Guid id, Guid surplusId, RejectSurplusRequest request, CancellationToken cancellationToken)
    {
        var (_, _, problem) = await DecidedHereAsync(id, surplusId, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var reason = request.Reason?.Trim();
        if (string.IsNullOrEmpty(reason))
        {
            return OperationProblem.Invalid("reason", "Ret gerekçesini yazın.");
        }

        if (reason.Length > TransferLimits.ReasonLength)
        {
            return OperationProblem.Invalid("reason", $"Gerekçe en çok {TransferLimits.ReasonLength} karakter olabilir.");
        }

        if (!await ResolveAsync(db, surplusId, TransferSurplusState.Rejected, reason, cancellationToken))
        {
            var stands = await db.TransferSurpluses.AsNoTracking().SingleAsync(s => s.Id == surplusId, cancellationToken);
            if ((stands.State, stands.ResolveReason, stands.ResolvedBy) != (TransferSurplusState.Rejected, reason, user.UserId))
            {
                return Conflict(SurplusResolvedMessage);
            }
        }

        return new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null);
    }

    /// <summary>Takes an open report for one decision; false when another one was first.</summary>
    private async Task<bool> ResolveAsync(InventoryDbContext context, Guid surplusId, TransferSurplusState state, string? reason, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return await context.TransferSurpluses
            .Where(s => s.Id == surplusId && s.State == TransferSurplusState.Open)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(s => s.State, state)
                    .SetProperty(s => s.ResolvedAt, now)
                    .SetProperty(s => s.ResolvedBy, user.UserId)
                    .SetProperty(s => s.ResolveReason, reason),
                cancellationToken) == 1;
    }

    /// <summary>A report on this transfer for a decision of its sender: the caller works at the sending location.</summary>
    private async Task<(Transfer? Transfer, TransferSurplus? Surplus, OperationProblem? Problem)> DecidedHereAsync(
        Guid id, Guid surplusId, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, null, problem);
        }

        if (!await access.CanOperateAsync(transfer!.SourceBranchId, cancellationToken))
        {
            return (null, null, new OperationProblem(StatusCodes.Status403Forbidden, NoSurplusMessage));
        }

        return await db.TransferSurpluses.AsNoTracking().SingleOrDefaultAsync(s => s.Id == surplusId && s.TransferId == id, cancellationToken) is { } surplus
            ? (transfer, surplus, null)
            : (null, null, new OperationProblem(StatusCodes.Status404NotFound, SurplusNotFoundMessage));
    }

    /// <summary>The reports on a transfer, the newest first, for both sides: neither a shelf nor a stock figure of the sender is among them (K15).</summary>
    private async Task<IReadOnlyList<TransferSurplusInfo>> SurplusesAsync(
        IReadOnlyList<TransferSurplus> surpluses, IReadOnlyDictionary<Guid, ProductInfo> products, IReadOnlyDictionary<Guid, string> units,
        IReadOnlyDictionary<Guid, string> slips, CancellationToken cancellationToken)
    {
        var names = await users.FindManyAsync([.. surpluses.SelectMany(s => new[] { s.CreatedBy, s.ResolvedBy }).OfType<Guid>().Distinct()], cancellationToken);
        string? Name(Guid? id) => id is { } by ? names.GetValueOrDefault(by)?.FullName : null;
        return [.. surpluses.Where(s => products.ContainsKey(s.ProductId)).Select(s => new TransferSurplusInfo(
            s.Id,
            s.ProductId,
            products[s.ProductId].InternalCode,
            products[s.ProductId].Designation,
            units.GetValueOrDefault(products[s.ProductId].BaseUnitId) ?? string.Empty,
            s.Quantity,
            s.Note,
            s.CreatedAt,
            Name(s.CreatedBy),
            s.State,
            s.ResolvedAt,
            Name(s.ResolvedBy),
            s.ResolveReason,
            s.MovementId is { } movement ? slips.GetValueOrDefault(movement) : null))];
    }
}
