using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Receiving;

internal sealed partial class ReceiptService
{
    /// <summary>The movement key of a receipt's control: sent twice, the stock is written once.</summary>
    public static string ControlKey(Guid id) => $"receipt-control:{id:N}";

    /// <summary>
    /// Finishes the control (K5, K6): every line counted, the supplier still an active one, the receipt as the caller read
    /// it. Each line splits (<see cref="ReceiptSplit"/>): sound goods into Gelenler, damaged goods and the sound excess held
    /// in Hasarlı under the receipt, both in the line's one batch (arrival day, lot, supplier, the receipt, its price). One
    /// GoodsReceipt movement; in its transaction the document step marks the receipt controlled only if it is still the one
    /// read (else 409, nothing written) and opens the discrepancies; with no difference the receipt closes at once. When
    /// nothing came there is no movement and the same step is saved alone.
    /// </summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> FinishControlAsync(
        Guid id, FinishControlRequest request, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await OperableAsync(id, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        // Sent again after it went through: the controlled receipt, nothing more.
        if (receipt!.Status == ReceiptStatus.Controlled)
        {
            return (await DetailOfAsync(id, cancellationToken), null);
        }

        if (receipt.Status != ReceiptStatus.AwaitingControl)
        {
            return (null, NotAwaiting);
        }

        if (user.UserId is not { } userId)
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoOperateMessage));
        }

        if (ReceiptRules.ParseVersion(request.Version) is not { } version || !version.AsSpan().SequenceEqual(receipt.RowVersion))
        {
            return (null, Stale);
        }

        var lines = await db.GoodsReceiptLines.AsNoTracking().Where(l => l.ReceiptId == id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        if (lines.Count == 0)
        {
            return (null, OperationProblem.Invalid("lines", ReceiptRules.NoLinesMessage));
        }

        for (var i = 0; i < lines.Count; i++)
        {
            if (lines[i].CountedSound is null || lines[i].CountedDamaged is null)
            {
                return (null, OperationProblem.Invalid(
                    $"lines[{i}].{(lines[i].CountedSound is null ? "countedSound" : "countedDamaged")}", ReceiptRules.NotCountedMessage(lines[i].LineNo)));
            }
        }

        // The safety net of K3: one product and lot opens one batch, so it carries one price (the line saves keep it so).
        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (lines.Take(i).Any(o => o.ProductId == line.ProductId && o.LotNo == line.LotNo
                && (o.UnitPrice != line.UnitPrice || o.Currency != line.Currency || o.Rate != line.Rate)))
            {
                return (null, OperationProblem.Invalid($"lines[{i}].unitPrice", ReceiptRules.OnePriceMessage));
            }
        }

        if (await parties.FindAsync(receipt.SupplierId, cancellationToken) is not { IsSupplier: true, IsActive: true })
        {
            return (null, OperationProblem.Invalid("supplierId", ReceiptRules.SupplierPassiveMessage));
        }

        var areas = await db.Bins.AsNoTracking()
            .Where(b => b.BranchId == receipt.BranchId && (b.Kind == BinKind.Incoming || b.Kind == BinKind.Damaged))
            .ToDictionaryAsync(b => b.Kind, b => b.Id, cancellationToken);
        if (areas.Count < 2)
        {
            return (null, new OperationProblem(StatusCodes.Status409Conflict, "Lokasyonun Gelenler ya da Hasarlı alanı yok.", "branchId"));
        }

        var document = new DocumentRef(DocumentKind.GoodsReceipt, id);
        var now = clock.GetUtcNow();
        var splits = lines.Select(l => (Line: l, Split: ReceiptSplit.Of(l.DocumentQuantity, l.CountedSound!.Value, l.CountedDamaged!.Value))).ToList();
        DateTimeOffset? closedAt = splits.Any(s => s.Split.HasDifference) ? null : now;

        // Runs on every attempt of the posting (the context is cleared between them), so it builds its rows afresh.
        async Task<PostingFailure?> MarkControlledAsync(InventoryDbContext context, CancellationToken token)
        {
            var marked = await context.GoodsReceipts
                .Where(r => r.Id == id && r.Status == ReceiptStatus.AwaitingControl && r.RowVersion == version)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(r => r.Status, ReceiptStatus.Controlled)
                        .SetProperty(r => r.ControlledAt, now)
                        .SetProperty(r => r.ControlledBy, userId)
                        .SetProperty(r => r.ClosedAt, closedAt)
                        .SetProperty(r => r.UpdatedAt, now)
                        .SetProperty(r => r.UpdatedBy, userId),
                    token);
            if (marked == 0)
            {
                return new PostingFailure(PostingFailureCode.Conflict, ReceiptRules.StaleMessage, Field: "version");
            }

            context.GoodsReceiptDiscrepancies.AddRange(splits.SelectMany(s => Discrepancies(id, s.Line.Id, s.Split)));
            if (closedAt is null)
            {
                await notifications.AddNextAsync(NotificationKind.ReceiptDiscrepancy, receipt.BranchId, document, token);
            }

            return null;
        }

        // One receipt line can become two posting lines (Gelenler and Hasarlı) or none: the receipt line of each, for the
        // engine's refusals (review T2-01 engine M-2).
        var postingLines = new List<PostingLine>();
        var receiptLineOf = new List<int>();
        for (var index = 0; index < splits.Count; index++)
        {
            var (line, split) = splits[index];
            var batch = new NewBatch(receipt.ArrivalDate, line.LotNo, receipt.SupplierId, document);
            var price = line.UnitPrice is { } unitPrice ? new LinePrice(unitPrice, line.Currency, line.Rate) : null;
            if (split.Incoming > 0)
            {
                postingLines.Add(new PostingLine(line.ProductId, split.Incoming, To: new StockTarget(areas[BinKind.Incoming], line.ConditionId), Batch: batch, Price: price));
                receiptLineOf.Add(index);
            }

            if (split.Held > 0)
            {
                postingLines.Add(new PostingLine(
                    line.ProductId, split.Held, To: new StockTarget(areas[BinKind.Damaged], line.ConditionId, document), Batch: batch, Price: price));
                receiptLineOf.Add(index);
            }
        }

        if (postingLines.Count == 0)
        {
            return await ControlWithoutGoodsAsync(id, MarkControlledAsync, cancellationToken);
        }

        // The price on the lines was written by someone with the cost permission (K13); the one finishing keeps it.
        var outcome = await posting.PostAsync(
            new PostingRequest(
                MovementKind.GoodsReceipt, postingLines, ControlKey(id), PartyId: receipt.SupplierId, Document: document,
                NewDocument: new PostingDocumentHeader(MarkControlledAsync)),
            new PostingActor(userId, MayRecordPrice: false, MayRecordCost: true),
            cancellationToken);
        if (outcome.Failure is { } failure)
        {
            // A send of the same control won meanwhile: answer with the receipt it controlled.
            if (await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceiptStatus.Controlled, cancellationToken))
            {
                return (await DetailOfAsync(id, cancellationToken), null);
            }

            return (null, failure is { Code: PostingFailureCode.Conflict, Field: "version" }
                ? Stale
                : StockOperations.FromFailure(failure with { Field = ReceiptRules.ReceiptLineField(failure.Field, receiptLineOf) }));
        }

        return (await DetailOfAsync(id, cancellationToken), null);
    }

    /// <summary>Nothing came: no movement; the receipt is marked controlled and its shortages opened in one save.</summary>
    private async Task<(ReceiptDetail? Value, OperationProblem? Problem)> ControlWithoutGoodsAsync(
        Guid id, Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>> markControlledAsync, CancellationToken cancellationToken)
    {
        notifications.Clear();
        await using (var transaction = await db.Database.BeginTransactionAsync(cancellationToken))
        {
            if (await markControlledAsync(db, cancellationToken) is not null)
            {
                await transaction.RollbackAsync(cancellationToken);
                db.ChangeTracker.Clear();
                return await db.GoodsReceipts.AsNoTracking().AnyAsync(r => r.Id == id && r.Status == ReceiptStatus.Controlled, cancellationToken)
                    ? (await DetailOfAsync(id, cancellationToken), null)
                    : (null, Stale);
            }

            await db.SaveChangesAsync(cancellationToken);
            await notifications.SaveAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            notifications.Publish();
        }

        return (await DetailOfAsync(id, cancellationToken), null);
    }

    /// <summary>The discrepancies a line leaves (K8), each for its whole quantity.</summary>
    private static IEnumerable<GoodsReceiptDiscrepancy> Discrepancies(Guid receiptId, Guid lineId, ReceiptSplit split)
    {
        foreach (var (type, quantity) in new[] { (DiscrepancyType.Short, split.Shortage), (DiscrepancyType.Excess, split.Excess), (DiscrepancyType.Damaged, split.Damaged) })
        {
            if (quantity > 0)
            {
                yield return new GoodsReceiptDiscrepancy
                {
                    Id = Guid.CreateVersion7(),
                    ReceiptId = receiptId,
                    LineId = lineId,
                    Type = type,
                    Quantity = quantity,
                    Status = DiscrepancyStatus.Open,
                };
            }
        }
    }

    private static OperationProblem Stale => new(StatusCodes.Status409Conflict, ReceiptRules.StaleMessage, "version");
}
