using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// Depoya gönder (T2-06, K19): goods that arrived at the wrong location go on without being put on a shelf first. The transfer
/// is opened and its goods are written from Gelenler to Gidecekler in one transaction, without a pick list; the vehicle leaves
/// by "Araç çıktı" as always.
/// </summary>
internal sealed partial class TransferService
{
    public Task<TransferOutcome> SendIncomingAsync(SendIncomingRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TrySendIncomingAsync(request, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TrySendIncomingAsync(SendIncomingRequest request, CancellationToken cancellationToken)
    {
        if (PickListService.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        var note = string.IsNullOrWhiteSpace(request.Note) ? null : request.Note.Trim();
        if (note?.Length > TransferLimits.NoteLength)
        {
            return OperationProblem.Invalid("note", $"Not en çok {TransferLimits.NoteLength} karakter olabilir.");
        }

        var source = request.SourceDocument ?? DocumentRef.None;
        if (!source.IsNone && (source.Id == Guid.Empty || source.Kind is DocumentKind.None or DocumentKind.PutawayList || !Enum.IsDefined(source.Kind)))
        {
            return OperationProblem.Invalid("sourceDocument", PutawayService.SourceMessage);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var id = TransferRules.IdFor(companyId, request.IdempotencyKey!);
        var (replaying, wrong) = await CheckStepAsync(id, request.IdempotencyKey, request.Lines, MovementKind.Pick, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        var refused = replaying
            ? (await VisibleAsync(id, cancellationToken)).Problem
            : await CheckBranchesAsync(request.SourceBranchId, request.TargetBranchId, cancellationToken);
        if (refused is not null)
        {
            return refused;
        }

        // A transfer under this key is another form's when it was opened without goods (the same form's own is answered by its
        // movement) or from another location, whose areas would be looked for in vain.
        var opened = await db.Transfers.AsNoTracking().Where(t => t.Id == id).Select(t => (Guid?)t.SourceBranchId).SingleOrDefaultAsync(cancellationToken);
        if (opened is { } from && (!replaying || from != request.SourceBranchId))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        var (lines, wrongLine) = await ResolveLinesAsync([.. request.Lines!.Select(l => new TransferProduct(l.ProductId, l.Quantity, l.UnitId))], cancellationToken);
        if (wrongLine is not null)
        {
            return wrongLine;
        }

        var mayOverride = request.OverrideAllocation && await operations.MayAsync(InventoryPermissions.AllocationOverride);
        if (request.OverrideAllocation && !mayOverride)
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, StockPosting.OverrideMessage);
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var incoming = await AreaAsync(request.SourceBranchId, BinKind.Incoming, cancellationToken);
        var outgoing = await AreaAsync(request.SourceBranchId, BinKind.Outgoing, cancellationToken);

        // The header stands only with its goods (like a reservation's, ADR 0009), and its number is drawn once nothing can
        // refuse the posting any more; a deadlock retry keeps it.
        string? code = null;
        var posting = new PostingRequest(
            MovementKind.Pick,
            [.. request.Lines!.Select(l => new PostingLine(
                l.ProductId, l.Quantity, l.UnitId,
                From: new StockSource(BinId: incoming, ConditionId: l.ConditionId, BroughtBy: source),
                To: new StockTarget(outgoing, Document: document)))],
            request.IdempotencyKey,
            Document: document,
            Fingerprint: StockOperations.Fingerprint("incoming", request.TargetBranchId.ToString("N"), note),
            NewDocument: PostingDocumentHeader.Adding(
                async (context, _, ct) =>
                {
                    code ??= await context.NextTransferCodeAsync(ct);
                    AddOpened(context, id, companyId, code, request.SourceBranchId, request.TargetBranchId, note, lines!);
                },
                TransferModel.PrimaryKey),
            OverrideAllocation: request.OverrideAllocation);
        return await PostStepAsync(id, posting, cancellationToken, _ => null, mayOverride);
    }
}
