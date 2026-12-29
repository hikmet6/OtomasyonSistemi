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
    /// (an Unreserve under the transfer; the batch stays, and the condition unless the line names the one the goods came back in, T2-09). They are wanted again: the open pick list closes with the
    /// movement, and a new one plans what is left. The same form sent again is answered from the movement it wrote, whatever the transfer's state is by then.
    /// </summary>
    public Task<TransferOutcome> ReturnAsync(Guid id, ReturnTransferRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryReturnAsync(id, request, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TryReturnAsync(Guid id, ReturnTransferRequest request, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await SentFromHereAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var (replaying, wrong) = await CheckStepAsync(id, request.IdempotencyKey, request.Lines, MovementKind.Unreserve, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (!replaying && transfer!.Status != TransferStatus.Preparing)
        {
            return Conflict(NotPreparingMessage);
        }

        var form = new StockOperationRequest(
            request.IdempotencyKey,
            [.. request.Lines!.Select(l => new OperationLine(
                l.ProductId, l.Quantity, ToBinId: l.ToBinId, FromBatchId: l.FromBatchId, FromConditionId: l.FromConditionId, ToConditionId: l.ToConditionId))],
            transfer!.SourceBranchId,
            Note: request.Note);
        var prepared = await operations.PrepareAsync(
            OperationRules.For(StockOperation.Unreserve), form, new DocumentRef(DocumentKind.Transfer, id), cancellationToken, replaying);
        if (prepared.Problem is { } invalid)
        {
            return invalid;
        }

        var posting = prepared.Value! with
        {
            Request = prepared.Value!.Request with
            {
                NewDocument = new PostingDocumentHeader(async (context, ct) =>
                {
                    if (!await TransferRules.LockPreparingAsync(context, id, ct))
                    {
                        return new PostingFailure(PostingFailureCode.Conflict, NotPreparingMessage);
                    }

                    await PickSources.CloseReturnedAsync(context, new DocumentRef(DocumentKind.Transfer, id), user.UserId, clock.GetUtcNow(), ct);
                    return null;
                }),
            },
        };
        var outcome = await operations.PostAsync(posting, cancellationToken);
        return outcome.Problem is { } refused
            ? refused
            : new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null) { Operation = outcome.Result };
    }
}
