using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Putaway;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>Goods of a product in one document and one state; <see cref="Code"/> is null when the document is not in the books (test data only).</summary>
internal sealed record DocumentGoods(DocumentRef Document, string? Code, CountDocumentState State, Guid ProductId, decimal Quantity);

/// <summary>Goods of one movement through a counted area since its finish.</summary>
internal sealed record MovedGoods(Guid MovementId, MovementKind Kind, DateTimeOffset At, DocumentRef Document, string? Code, Guid ProductId, bool CameIn, decimal Quantity);

internal sealed partial class CountService
{
    /// <summary>
    /// What an approver of an area has to know beside the differences: the goods in documents, what moved since the finish, and
    /// the stamp that covers both, so that an approval on an older picture is refused.
    /// </summary>
    private async Task<(List<DocumentGoods> InDocuments, List<MovedGoods> Moved, string Stamp)> AroundAsync(
        CountSession count, IReadOnlyList<CountComparison> differences, string stamp, CancellationToken cancellationToken)
    {
        // A product may be short in one condition and over in another: it is looked for on both sides.
        var shortages = differences.Where(r => r.Difference < 0).Select(r => r.ProductId).ToHashSet();
        var surpluses = differences.Where(r => r.Difference > 0).Select(r => r.ProductId).ToHashSet();
        if (shortages.Count + surpluses.Count == 0)
        {
            return ([], [], stamp);
        }

        var inDocuments = await InDocumentsAsync(count, shortages, surpluses, cancellationToken);
        var moved = await MovedSinceFinishAsync(count, shortages, surpluses, cancellationToken);
        return (inDocuments, moved, CountReviewStamp.Covering(stamp, inDocuments, moved));
    }

    /// <summary>
    /// The goods of these products that are in a document or on their way at the count's location. No rule can tell which of them
    /// the counter met: some stand in Gelenler before the book has them there, some left it before the book knows. In Hasarlı only
    /// an uncontrolled receipt's goods can stand so; what receipts hold there is shown apart. The number of queries is fixed.
    /// </summary>
    private async Task<List<DocumentGoods>> InDocumentsAsync(
        CountSession count, HashSet<Guid> shortages, HashSet<Guid> surpluses, CancellationToken cancellationToken)
    {
        var products = shortages.Union(surpluses).ToList();
        var goods = await UncontrolledAsync(count.BranchId, products, cancellationToken);
        if (await db.Bins.AnyAsync(b => b.Id == count.BinId && b.Kind == BinKind.Incoming, cancellationToken))
        {
            goods.AddRange((await UnderDocumentsAsync(count.BranchId, products, cancellationToken)).Where(g => g.State != CountDocumentState.NotDispatched || surpluses.Contains(g.ProductId)));
            goods.AddRange(await TransferSurplusesAsync(count.BranchId, products, cancellationToken));
            goods.AddRange(await NotShelvedAsync(count.BranchId, [.. shortages], cancellationToken));
            goods.AddRange(await NotPickedAsync(count.BinId, [.. shortages], cancellationToken));
        }

        return goods;
    }

    /// <summary>
    /// Receipts whose control is not finished: of a line with both counts their sum (nothing when that is zero), of any other the
    /// larger of what its document says and what was entered so far, zero included, for goods of it may stand there all the same.
    /// </summary>
    private async Task<List<DocumentGoods>> UncontrolledAsync(Guid branchId, List<Guid> products, CancellationToken cancellationToken)
    {
        var rows = await (
            from l in db.GoodsReceiptLines.AsNoTracking()
            join r in db.GoodsReceipts on l.ReceiptId equals r.Id
            where r.BranchId == branchId && r.Status == ReceiptStatus.AwaitingControl && products.Contains(l.ProductId)
            let entered = (l.CountedSound ?? 0) + (l.CountedDamaged ?? 0)
            let isCounted = l.CountedSound != null && l.CountedDamaged != null
            where !isCounted || entered > 0
            group isCounted || entered > l.DocumentQuantity ? entered : l.DocumentQuantity by new { r.Id, r.Code, l.ProductId } into g
            select new { g.Key, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new DocumentGoods(
            new DocumentRef(DocumentKind.GoodsReceipt, r.Key.Id), r.Key.Code, CountDocumentState.AwaitingControl, r.Key.ProductId, r.Quantity))];
    }

    /// <summary>The balances that belong to a document: held at the location or on the road from it, and those of a transfer that comes to it.</summary>
    private async Task<List<DocumentGoods>> UnderDocumentsAsync(Guid branchId, List<Guid> products, CancellationToken cancellationToken)
    {
        var rows = await (
            from q in db.StockQuants.AsNoTracking()
            where products.Contains(q.ProductId) && q.Quantity > 0 && q.DocumentKind != DocumentKind.None
                && (q.BranchId == branchId
                    ? q.BinKind == BinKind.Damaged || q.BinKind == BinKind.Outgoing || q.BinKind == BinKind.Reserved || q.BinKind == BinKind.InTransit
                    : q.DocumentKind == DocumentKind.Transfer && (q.BinKind == BinKind.InTransit || q.BinKind == BinKind.Outgoing)
                        && db.Set<Transfer>().Any(t => t.Id == q.DocumentId && t.TargetBranchId == branchId))
            group q.Quantity by new { q.DocumentKind, q.DocumentId, IsHere = q.BranchId == branchId, q.BinKind, q.ProductId } into g
            select new
            {
                g.Key, Quantity = g.Sum(),
                Code = g.Key.DocumentKind == DocumentKind.GoodsReceipt ? db.GoodsReceipts.Where(r => r.Id == g.Key.DocumentId).Select(r => r.Code).FirstOrDefault()
                    : g.Key.DocumentKind == DocumentKind.Transfer ? db.Set<Transfer>().Where(t => t.Id == g.Key.DocumentId).Select(t => t.Code).FirstOrDefault()
                    : db.CustomerOrders.Where(o => o.Id == g.Key.DocumentId).Select(o => o.Code).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new DocumentGoods(
            new DocumentRef(r.Key.DocumentKind, r.Key.DocumentId),
            r.Code,
            (r.Key.IsHere, r.Key.BinKind) switch
            {
                (true, BinKind.Damaged) => CountDocumentState.HeldInDamaged,
                (true, BinKind.Outgoing) => CountDocumentState.InOutgoing,
                (true, BinKind.Reserved) => CountDocumentState.InReserved,
                (true, _) => CountDocumentState.SentFromHere,
                (false, BinKind.InTransit) => CountDocumentState.ComingHere,
                (false, _) => CountDocumentState.NotDispatched,
            },
            r.Key.ProductId,
            r.Quantity))];
    }

    /// <summary>Goods a transfer brought too many of, reported here or about a transfer from here, and not answered yet.</summary>
    private async Task<List<DocumentGoods>> TransferSurplusesAsync(Guid branchId, List<Guid> products, CancellationToken cancellationToken)
    {
        var rows = await (
            from s in db.Set<TransferSurplus>().AsNoTracking()
            join t in db.Set<Transfer>() on s.TransferId equals t.Id
            where s.State == TransferSurplusState.Open && products.Contains(s.ProductId) && (t.TargetBranchId == branchId || t.SourceBranchId == branchId)
            group s.Quantity by new { t.Id, t.Code, IsHere = t.TargetBranchId == branchId, s.ProductId } into g
            select new { g.Key, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new DocumentGoods(
            new DocumentRef(DocumentKind.Transfer, r.Key.Id), r.Key.Code, r.Key.IsHere ? CountDocumentState.SurplusHere : CountDocumentState.SurplusFromHere, r.Key.ProductId, r.Quantity))];
    }

    /// <summary>What the location's open putaway lists still plan: goods that may stand on their shelf already, unconfirmed.</summary>
    private async Task<List<DocumentGoods>> NotShelvedAsync(Guid branchId, List<Guid> products, CancellationToken cancellationToken)
    {
        var lines = await (
            from line in db.Set<PutawayListLine>().AsNoTracking()
            join list in db.Set<PutawayList>() on line.ListId equals list.Id
            where list.BranchId == branchId && list.ClosedAt == null && products.Contains(line.ProductId)
            select new { list.Id, list.Code, line.ProductId, line.ConditionId, line.PlannedQuantity })
            .ToListAsync(cancellationToken);
        var shelved = await new PutawayQueries(db).ShelvedAsync([.. lines.Select(l => l.Id).Distinct()], cancellationToken);
        return [.. lines
            .GroupBy(l => (l.Id, l.Code, l.ProductId))
            .Select(g => new DocumentGoods(
                new DocumentRef(DocumentKind.PutawayList, g.Key.Id), g.Key.Code, CountDocumentState.NotShelved, g.Key.ProductId,
                g.Sum(l => PutawayRules.Left(l.PlannedQuantity, shelved.GetValueOrDefault((l.Id, new ProductCondition(l.ProductId, l.ConditionId)))))))
            .Where(g => g.Quantity > 0)];
    }

    /// <summary>
    /// What open pick lists still take from the area: goods that may have left it already, unconfirmed. Named with the order or
    /// transfer they are picked for, which leads to the list.
    /// </summary>
    private async Task<List<DocumentGoods>> NotPickedAsync(Guid binId, List<Guid> products, CancellationToken cancellationToken)
    {
        var rows = await (
            from line in db.Set<PickListLine>().AsNoTracking()
            join list in db.Set<PickList>() on line.ListId equals list.Id
            where list.ClosedAt == null && line.SuggestedBinId == binId && products.Contains(line.ProductId)
            select new
            {
                list.SourceDocumentKind, list.SourceDocumentId, line.ProductId, line.PlannedQuantity,
                Picked = db.Set<PickListPick>().Where(p => p.LineId == line.Id && !db.StockMovements.Any(m => m.ReversesMovementId == p.MovementId)).Sum(p => p.Quantity),
                Code = list.SourceDocumentKind == DocumentKind.Transfer
                    ? db.Set<Transfer>().Where(t => t.Id == list.SourceDocumentId).Select(t => t.Code).FirstOrDefault()
                    : db.CustomerOrders.Where(o => o.Id == list.SourceDocumentId).Select(o => o.Code).FirstOrDefault(),
            })
            .ToListAsync(cancellationToken);
        return [.. rows
            .Where(r => r.PlannedQuantity > r.Picked)
            .GroupBy(r => (new DocumentRef(r.SourceDocumentKind, r.SourceDocumentId), r.Code, r.ProductId))
            .Select(g => new DocumentGoods(g.Key.Item1, g.Key.Code, CountDocumentState.NotPicked, g.Key.ProductId, g.Sum(r => r.PlannedQuantity - r.Picked)))];
    }
}
