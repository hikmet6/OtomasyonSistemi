using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>
/// What an area's open time does to its count (T2-10): goods that lay there before the book knew them (a receipt whose control
/// is not finished, a transfer not taken over) are counted over, and their booking adds them; goods written down late are
/// corrected by the movement as well as by the difference. Told to the approver only, never to who counts.
/// </summary>
internal sealed partial class CountService
{
    /// <summary>
    /// The document that booked goods of one of these products since the finish though they stood at the location before it: a
    /// receipt opened before the finish whose control came after it, a transfer that had left before it. Null when there is
    /// none. All of these stand in Gelenler until they are booked, whatever place they are booked into (Hasarlı, Gidecekler of an
    /// order); in Hasarlı only what was booked there counts. Any other entry is not what was counted (F-9).
    /// </summary>
    private static Task<string?> BookedSinceAsync(
        InventoryDbContext context, CountSession count, IReadOnlyList<Guid> products, CancellationToken cancellationToken) =>
        (from l in context.StockMovementLines.AsNoTracking()
         join m in context.StockMovements on l.MovementId equals m.Id
         join target in context.Bins on l.ToBinId equals target.Id
         where products.Contains(l.ProductId) && m.CreatedAt >= count.SubmittedAt
             && (target.Id == count.BinId || (target.BranchId == count.BranchId && context.Bins.Any(b => b.Id == count.BinId && b.Kind == BinKind.Incoming)))
         let code = m.Kind == MovementKind.GoodsReceipt
             ? context.GoodsReceipts.Where(r => r.Id == m.DocumentId && r.CreatedAt < count.SubmittedAt).Select(r => r.Code).FirstOrDefault()
             : m.Kind == MovementKind.TransferReceipt
                 ? context.Set<Transfer>().Where(t => t.Id == m.DocumentId && t.DispatchedAt < count.SubmittedAt).Select(t => t.Code).FirstOrDefault()
                 : null
         where code != null
         orderby m.CreatedAt, l.LineNo
         select code).FirstOrDefaultAsync(cancellationToken);

    /// <summary>
    /// Goods of the products counted over that may have been counted before the book has them: of receipts whose control is not
    /// finished (what was counted of a line, or what its document says) and of transfers on the way here.
    /// </summary>
    private async Task<IReadOnlyList<CountUnbookedGoods>> UnbookedAsync(
        Guid branchId, IReadOnlyDictionary<Guid, CountReviewRow> surpluses, CancellationToken cancellationToken)
    {
        if (surpluses.Count == 0)
        {
            return [];
        }

        var products = surpluses.Keys.ToList();
        var receipts = await (
            from l in db.GoodsReceiptLines.AsNoTracking()
            join r in db.GoodsReceipts on l.ReceiptId equals r.Id
            where r.BranchId == branchId && r.Status == ReceiptStatus.AwaitingControl && products.Contains(l.ProductId)
            group l by new { r.Id, r.Code, l.ProductId } into g
            select new { Kind = DocumentKind.GoodsReceipt, g.Key.Id, g.Key.Code, g.Key.ProductId, Quantity = g.Sum(l => l.CountedSound == null && l.CountedDamaged == null ? l.DocumentQuantity : (l.CountedSound ?? 0) + (l.CountedDamaged ?? 0)) })
            .ToListAsync(cancellationToken);
        var transfers = await (
            from q in db.StockQuants.AsNoTracking()
            join t in db.Set<Transfer>() on q.DocumentId equals t.Id
            where q.DocumentKind == DocumentKind.Transfer && q.BinKind == BinKind.InTransit && q.Quantity > 0
                && t.TargetBranchId == branchId && products.Contains(q.ProductId)
            group q by new { t.Id, t.Code, q.ProductId } into g
            select new { Kind = DocumentKind.Transfer, g.Key.Id, g.Key.Code, g.Key.ProductId, Quantity = g.Sum(q => q.Quantity) })
            .ToListAsync(cancellationToken);
        return [.. receipts.Concat(transfers)
            .Where(g => g.Quantity > 0)
            .OrderBy(g => g.Kind == DocumentKind.Transfer).ThenBy(g => g.Code, StringComparer.Ordinal).ThenBy(g => surpluses[g.ProductId].InternalCode, StringComparer.Ordinal)
            .Select(g =>
            {
                var row = surpluses[g.ProductId];
                return new CountUnbookedGoods(new DocumentRef(g.Kind, g.Id), g.Code, g.ProductId, row.InternalCode, row.Designation, g.Quantity, row.BaseUnitName);
            })];
    }

    /// <summary>
    /// What moved since the finish in the direction of a difference: goods that left of a product counted short, goods that came
    /// of one counted over. A movement written late is among them, and no rule can tell it from one that happened late (F-9).
    /// </summary>
    private async Task<IReadOnlyList<CountMovedSince>> MovedSinceFinishAsync(
        CountSession count, IReadOnlyDictionary<Guid, CountReviewRow> shortages, IReadOnlyDictionary<Guid, CountReviewRow> surpluses, CancellationToken cancellationToken)
    {
        if (shortages.Count + surpluses.Count == 0)
        {
            return [];
        }

        var (left, came) = (shortages.Keys.ToList(), surpluses.Keys.ToList());
        var moved = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where m.CreatedAt >= count.SubmittedAt
                && ((l.FromBinId == count.BinId && left.Contains(l.ProductId)) || (l.ToBinId == count.BinId && came.Contains(l.ProductId)))
            select new
            {
                m.Id, m.Kind, m.CreatedAt, m.DocumentKind, m.DocumentId, l.ProductId, l.Quantity,
                Left = l.FromBinId == count.BinId, Came = l.ToBinId == count.BinId,
                Code = m.DocumentKind == DocumentKind.GoodsReceipt ? db.GoodsReceipts.Where(r => r.Id == m.DocumentId).Select(r => r.Code).FirstOrDefault()
                    : m.DocumentKind == DocumentKind.Transfer ? db.Set<Transfer>().Where(t => t.Id == m.DocumentId).Select(t => t.Code).FirstOrDefault()
                    : m.DocumentKind == DocumentKind.PutawayList ? db.Set<PutawayList>().Where(p => p.Id == m.DocumentId).Select(p => p.Code).FirstOrDefault()
                    : m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder
                        ? db.CustomerOrders.Where(o => o.Id == m.DocumentId).Select(o => o.Code).FirstOrDefault()
                    : null,
            })
            .ToListAsync(cancellationToken);

        // Within the area (a condition changed) goods both leave and come: once for each difference they may explain.
        return [.. moved
            .SelectMany(m => new[] { (Goods: m, CameIn: false, Shown: m.Left && shortages.ContainsKey(m.ProductId)), (Goods: m, CameIn: true, Shown: m.Came && surpluses.ContainsKey(m.ProductId)) })
            .Where(m => m.Shown)
            .GroupBy(m => (m.Goods.Id, m.Goods.ProductId, m.CameIn))
            .Select(g => (g.First().Goods, g.Key.CameIn, Quantity: g.Sum(m => m.Goods.Quantity)))
            .OrderBy(m => m.Goods.CreatedAt).ThenBy(m => m.Goods.Id)
            .Select(m =>
            {
                var row = (m.CameIn ? surpluses : shortages)[m.Goods.ProductId];
                return new CountMovedSince(
                    m.Goods.ProductId, row.InternalCode, row.Designation, m.Goods.Kind, new DocumentRef(m.Goods.DocumentKind, m.Goods.DocumentId), m.Goods.Code,
                    m.CameIn, m.Quantity, row.BaseUnitName, m.Goods.CreatedAt);
            })];
    }
}
