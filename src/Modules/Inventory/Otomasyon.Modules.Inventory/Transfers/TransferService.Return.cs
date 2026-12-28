using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

internal sealed partial class TransferService
{
    /// <summary>
    /// Rafa geri al (K11): goods of a transfer still being prepared go from Gidecekler back to the shelf named, or to Gelenler
    /// (an Unreserve under the transfer; batch and condition stay). They are wanted again, so a pick list may take them once
    /// more. The same form sent again is answered from the movement it wrote, whatever the transfer's state is by then.
    /// </summary>
    public async Task<TransferOutcome> ReturnAsync(Guid id, ReturnTransferRequest request, CancellationToken cancellationToken)
    {
        var outcome = await TryReturnAsync(id, request, cancellationToken);
        // The same form may have won between this one's look for its key and its refusal: looked up again, it is answered from
        // what was written.
        return outcome.Problem is not null && await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken) is not null
            ? await TryReturnAsync(id, request, cancellationToken)
            : outcome;
    }

    private async Task<TransferOutcome> TryReturnAsync(Guid id, ReturnTransferRequest request, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await SentFromHereAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (string.IsNullOrWhiteSpace(request.IdempotencyKey))
        {
            return OperationProblem.Invalid("idempotencyKey", PickRules.KeyRequiredMessage);
        }

        if (request.Lines is not { Count: > 0 } || request.Lines.Any(l => l is null))
        {
            return OperationProblem.Invalid("lines", "En az bir satır girin.");
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var keyed = await operations.FindKeyedAsync(request.IdempotencyKey, cancellationToken);
        if (keyed is null && transfer!.Status != TransferStatus.Preparing)
        {
            return Conflict(NotPreparingMessage);
        }

        if (keyed is not null && (keyed.Kind != MovementKind.Unreserve || new DocumentRef(keyed.DocumentKind, keyed.DocumentId) != document))
        {
            return new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
        }

        var form = new StockOperationRequest(
            request.IdempotencyKey,
            [.. request.Lines.Select(l => new OperationLine(l.ProductId, l.Quantity, ToBinId: l.ToBinId))],
            transfer!.SourceBranchId,
            Note: request.Note);
        var prepared = await operations.PrepareAsync(OperationRules.For(StockOperation.Unreserve), form, document, cancellationToken, replaying: keyed is not null);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var posting = prepared.Value! with
        {
            Request = prepared.Value!.Request with
            {
                NewDocument = new PostingDocumentHeader(async (context, ct) =>
                    await TransferRules.LockPreparingAsync(context, id, ct) ? null : new PostingFailure(PostingFailureCode.Conflict, NotPreparingMessage)),
            },
        };
        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } refused
            ? refused
            : new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null) { Operation = outcome.Result };
    }
}
