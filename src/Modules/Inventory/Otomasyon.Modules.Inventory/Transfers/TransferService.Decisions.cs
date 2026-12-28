using Microsoft.AspNetCore.Http;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// What becomes of goods that did not arrive (T2-06, K17): they stayed at the sender, or are lost. Both take goods off the way
/// as "Teslim al" does, under the same lock, so the same goods are never taken over and written off as well. The third answer,
/// "bulundu", is a later "Teslim al". Neither can be undone, so each says why.
/// </summary>
internal sealed partial class TransferService
{
    /// <summary>Gönderende kalmış: goods on the way go to a shelf or Gelenler of the sending location; batch and condition stay.</summary>
    public Task<TransferOutcome> KeepAsync(Guid id, KeepTransferRequest request, CancellationToken cancellationToken) =>
        DecideAsync(
            id, MovementKind.TransferReturn, request.IdempotencyKey, request.Reason, request.Lines,
            (line, onTheWay) => new PostingLine(line.ProductId, line.Quantity, From: onTheWay with { ConditionId = line.ConditionId }, To: new StockTarget(line.ToBinId)),
            cancellationToken);

    /// <summary>Kayıp: goods on the way leave the stock.</summary>
    public Task<TransferOutcome> LoseAsync(Guid id, LoseTransferRequest request, CancellationToken cancellationToken) =>
        DecideAsync(
            id, MovementKind.TransferLoss, request.IdempotencyKey, request.Reason, request.Lines,
            (line, onTheWay) => new PostingLine(line.ProductId, line.Quantity, From: onTheWay with { ConditionId = line.ConditionId }),
            cancellationToken);

    private Task<TransferOutcome> DecideAsync<T>(
        Guid id, MovementKind kind, string? key, string? reason, IReadOnlyList<T>? lines, Func<T, StockSource, PostingLine> toLine, CancellationToken cancellationToken)
        where T : class =>
        AnsweredOnceAsync(key, () => TryDecideAsync(id, kind, key, reason, lines, toLine, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TryDecideAsync<T>(
        Guid id, MovementKind kind, string? key, string? reason, IReadOnlyList<T>? lines, Func<T, StockSource, PostingLine> toLine, CancellationToken cancellationToken)
        where T : class
    {
        var (transfer, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(transfer!.SourceBranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoResolveMessage);
        }

        var (replaying, wrong) = await CheckStepAsync(id, key, lines, kind, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (!replaying && transfer.Status != TransferStatus.OnTheWay)
        {
            return Conflict(NothingOnTheWayMessage);
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var onTheWay = new StockSource(transfer.SourceBranchId, Document: document);
        var posting = new PostingRequest(
            kind,
            [.. lines!.Select(l => toLine(l, onTheWay))],
            key,
            Reason: reason,
            Document: document,
            NewDocument: new PostingDocumentHeader((context, ct) => TakeOffTheWayAsync(context, transfer, ct)));
        return await PostStepAsync(id, posting, cancellationToken, NotOnTheWay);
    }
}
