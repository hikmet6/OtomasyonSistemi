using System.Globalization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>Araç çıktı and Teslim al (K12, K13), and what the stock steps of a transfer share.</summary>
internal sealed partial class TransferService
{
    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>
    /// Araç çıktı (K12): all of the transfer's goods in Gidecekler go to the sender's Yoldaki, the transfer is on the way and
    /// its open pick list closes, and the vehicle's dispatch slip gets its number (S31), together. The form names what the screen showed (K8); when Gidecekler holds less, or
    /// anything is left there, nothing is written.
    /// </summary>
    public Task<TransferOutcome> DispatchAsync(Guid id, DispatchTransferRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryDispatchAsync(id, request, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TryDispatchAsync(Guid id, DispatchTransferRequest request, CancellationToken cancellationToken)
    {
        var (transfer, problem) = await SentFromHereAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        var (replaying, wrong) = await CheckStepAsync(id, request.IdempotencyKey, request.Lines, MovementKind.TransferDispatch, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (!replaying && transfer!.Status != TransferStatus.Preparing)
        {
            return Conflict(AlreadyLeftMessage);
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var onTheWay = await AreaAsync(transfer!.SourceBranchId, BinKind.InTransit, cancellationToken);
        var posting = new PostingRequest(
            MovementKind.TransferDispatch,
            [.. request.Lines!.Select(l => new PostingLine(
                l.ProductId, l.Quantity,
                From: new StockSource(transfer.SourceBranchId, ConditionId: l.ConditionId, Document: document),
                To: new StockTarget(onTheWay, Document: document)))],
            request.IdempotencyKey,
            Document: document,
            NewDocument: new PostingDocumentHeader((context, ct) => LeaveAsync(context, transfer, ct)) { FinishAsync = WriteSlip(transfer) });
        var outcome = await PostStepAsync(
            id, posting, cancellationToken,
            failure => failure.Code == PostingFailureCode.InsufficientStock ? Conflict(OutgoingChangedMessage) : null);
        return outcome.Operation is { } written ? outcome with { Slip = await SlipOfAsync(written.MovementId, cancellationToken) } : outcome;
    }

    /// <summary>
    /// The document step of "Araç çıktı" (K7): the header, which is the lock, then the order of a bound transfer, then the pick
    /// list, then what is left in Gidecekler. Goods picked for an order that was cancelled since stay here (T2-08, K7).
    /// </summary>
    private async Task<PostingFailure?> LeaveAsync(InventoryDbContext context, Transfer transfer, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var left = await context.Transfers
            .Where(t => t.Id == transfer.Id && t.Status == TransferStatus.Preparing)
            .ExecuteUpdateAsync(
                set => set
                    .SetProperty(t => t.Status, TransferStatus.OnTheWay)
                    .SetProperty(t => t.DispatchedAt, now)
                    .SetProperty(t => t.UpdatedAt, now)
                    .SetProperty(t => t.UpdatedBy, user.UserId),
                cancellationToken);
        if (left == 0)
        {
            return new PostingFailure(PostingFailureCode.Conflict, AlreadyLeftMessage);
        }

        if (transfer.OrderId is { } orderId)
        {
            var order = (await AllocationStore.LockOrderAsync(context, orderId, cancellationToken))!;
            if (order.CancelledAt is not null)
            {
                return new PostingFailure(PostingFailureCode.Conflict, OrderCancelledMessage);
            }

            await ReleaseUnsentAsync(context, transfer, order, TransferRules.NotSentWord, now, cancellationToken);
        }

        await PickSources.CloseListsAsync(context, new DocumentRef(DocumentKind.Transfer, transfer.Id), now, cancellationToken);
        return await HoldsAsync(context, transfer.Id, BinKind.Outgoing, cancellationToken)
            ? new PostingFailure(PostingFailureCode.Conflict, OutgoingChangedMessage)
            : null;
    }

    /// <summary>
    /// Teslim al (K13): goods out of the sender's Yoldaki into the receiver's Gelenler, under no document there, so the
    /// receiver's putaway lists take them. Batch and condition stay; the smart pick's order chooses the batch. What did not
    /// come stays on the way and is taken over by the same step when it is found; the transfer closes when nothing is left.
    /// Goods fetched for an order go into its Gidecekler as far as it still needs them (T2-08, K5), only the rest to Gelenler.
    /// </summary>
    public Task<TransferOutcome> ReceiveAsync(Guid id, ReceiveTransferRequest request, CancellationToken cancellationToken) =>
        AnsweredOnceAsync(request.IdempotencyKey, () => TryReceiveAsync(id, request, cancellationToken), cancellationToken);

    private async Task<TransferOutcome> TryReceiveAsync(Guid id, ReceiveTransferRequest request, CancellationToken cancellationToken)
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

        var (replaying, wrong) = await CheckStepAsync(id, request.IdempotencyKey, request.Lines, MovementKind.TransferReceipt, cancellationToken);
        if (wrong is not null)
        {
            return wrong;
        }

        if (!replaying && transfer.Status != TransferStatus.OnTheWay)
        {
            return Conflict(NothingOnTheWayMessage);
        }

        var document = new DocumentRef(DocumentKind.Transfer, id);
        var incoming = new StockTarget(await AreaAsync(transfer.TargetBranchId, BinKind.Incoming, cancellationToken));
        for (var again = false; ; again = true)
        {
            // Split by what the order needs now, before any lock: the engine holds it to that under the order's lock.
            var (ofOrder, needs) = await NeedsAsync(transfer, replaying ? request.IdempotencyKey : null, cancellationToken);
            var parts = TransferRules.SplitArrival([.. request.Lines!.Select(l => (l.ProductId, l.Quantity))], needs);
            var posting = new PostingRequest(
                MovementKind.TransferReceipt,
                [.. parts.Select(p => new PostingLine(
                    request.Lines![p.Line].ProductId, p.Quantity,
                    From: new StockSource(transfer.SourceBranchId, ConditionId: request.Lines[p.Line].ConditionId, Document: document),
                    To: p.ForOrder ? ofOrder : incoming))],
                request.IdempotencyKey,
                Document: document,
                NewDocument: new PostingDocumentHeader((context, ct) => TakeOffTheWayAsync(context, transfer, ct)));
            var needChanged = false;
            var outcome = await PostStepAsync(id, posting, cancellationToken, failure =>
            {
                needChanged = failure.Message == StockPosting.OrderNeedChangedMessage;
                var line = OfTheForm(failure, parts);
                return NotOnTheWay(line) ?? StockOperations.FromFailure(line);
            });
            if (needChanged && !again)
            {
                continue;
            }

            // Where the goods lay at the sender is not the receiver's to know (K15).
            return outcome.Operation is { } written
                ? outcome with
                {
                    Operation = written with { Lines = [.. written.Lines.Select(l => l with { FromBinId = null })] },
                    ForOrder = await ForOrderAsync(written.MovementId, cancellationToken),
                }
                : outcome;
        }
    }

    /// <summary>A refusal of a part of a line, on the line of the form it came from; what the line's earlier part took is there too.</summary>
    private static PostingFailure OfTheForm(PostingFailure failure, List<TransferRules.ArrivalPart> parts) =>
        failure.LineIndex is not { } index || index < 0 || index >= parts.Count ? failure
        : failure with
        {
            LineIndex = parts[index].Line,
            Field = failure.Field?.Replace($"lines[{index}]", $"lines[{parts[index].Line}]", StringComparison.Ordinal),
            Available = failure.Available + parts[index].Before,
        };

    /// <summary>More than is on the way, in the words of a step that takes goods off it.</summary>
    private static OperationProblem? NotOnTheWay(PostingFailure failure) =>
        failure is { Code: PostingFailureCode.InsufficientStock, Available: { } there }
            ? StockOperations.FromFailure(failure with { Message = $"En çok {there.ToString("0.###", Turkish)} yolda." })
            : null;

    /// <summary>
    /// The document step of "Teslim al" and of a decision on what did not arrive (K7): the header is locked while the transfer
    /// is on the way; under that lock the balances every such step before this one left are seen, so the one that takes the
    /// last goods closes the transfer.
    /// </summary>
    private async Task<PostingFailure?> TakeOffTheWayAsync(InventoryDbContext context, Transfer transfer, CancellationToken cancellationToken)
    {
        var (id, now) = (transfer.Id, clock.GetUtcNow());
        var transfers = context.Transfers.Where(t => t.Id == id && t.Status == TransferStatus.OnTheWay);
        var locked = await transfers.ExecuteUpdateAsync(
            set => set.SetProperty(t => t.UpdatedAt, now).SetProperty(t => t.UpdatedBy, user.UserId), cancellationToken);
        if (locked == 0)
        {
            return new PostingFailure(PostingFailureCode.Conflict, NothingOnTheWayMessage);
        }

        if (transfer.OrderId is { } orderId)
        {
            await AllocationStore.LockOrderAsync(context, orderId, cancellationToken);
        }

        if (!await HoldsAsync(context, id, BinKind.InTransit, cancellationToken))
        {
            await transfers.ExecuteUpdateAsync(
                set => set.SetProperty(t => t.Status, TransferStatus.Received).SetProperty(t => t.ReceivedAt, now), cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// The same form may have won between this one's look for its key and its refusal: its key looked up again, the refused one
    /// is tried once more and answered from what was written.
    /// </summary>
    private async Task<TransferOutcome> AnsweredOnceAsync(string? key, Func<Task<TransferOutcome>> attempt, CancellationToken cancellationToken)
    {
        var outcome = await attempt();
        return outcome.Problem is not null && await operations.FindKeyedAsync(key, cancellationToken) is not null ? await attempt() : outcome;
    }

    /// <summary>
    /// What every stock step asks of its form: a key, and at least one line. A key that wrote this step of this transfer
    /// already is a replay, which the engine answers whatever the transfer's state is by now; one that wrote anything else is
    /// a conflict.
    /// </summary>
    private async Task<(bool Replaying, OperationProblem? Problem)> CheckStepAsync<T>(
        Guid id, string? key, IReadOnlyList<T>? lines, MovementKind kind, CancellationToken cancellationToken)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(key))
        {
            return (false, OperationProblem.Invalid("idempotencyKey", PickRules.KeyRequiredMessage));
        }

        if (lines is not { Count: > 0 } || lines.Any(l => l is null))
        {
            return (false, OperationProblem.Invalid("lines", "En az bir satır girin."));
        }

        var keyed = await operations.FindKeyedAsync(key, cancellationToken);
        return keyed is null || (keyed.Kind == kind && keyed.DocumentKind == DocumentKind.Transfer && keyed.DocumentId == id)
            ? (keyed is not null, null)
            : (false, new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey"));
    }

    /// <summary>Posts a step and answers with the transfer as it stands; <paramref name="reword"/> puts a refusal in the step's own words.</summary>
    private async Task<TransferOutcome> PostStepAsync(
        Guid id, PostingRequest request, CancellationToken cancellationToken, Func<PostingFailure, OperationProblem?> reword, bool mayOverrideAllocation = false)
    {
        if (user.UserId is not { } userId)
        {
            return new OperationProblem(StatusCodes.Status401Unauthorized, "Oturum gerekli.");
        }

        var outcome = await stock.PostAsync(request, new PostingActor(userId, MayOverrideAllocation: mayOverrideAllocation), cancellationToken);
        return outcome.Failure is { } failure
            ? reword(failure) ?? StockOperations.FromFailure(failure)
            : new TransferOutcome(await ReadDetailAsync(id, cancellationToken), null) { Operation = StockOperations.ToResult(outcome.Posted!) };
    }

    private Task<Guid> AreaAsync(Guid branchId, BinKind kind, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().Where(b => b.BranchId == branchId && b.Kind == kind).Select(b => b.Id).SingleAsync(cancellationToken);

    /// <summary>Whether the transfer has goods in this area of its sender.</summary>
    private static Task<bool> HoldsAsync(InventoryDbContext context, Guid id, BinKind area, CancellationToken cancellationToken) =>
        context.StockQuants.AnyAsync(
            q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == id && q.BinKind == area && q.Quantity > 0, cancellationToken);
}
