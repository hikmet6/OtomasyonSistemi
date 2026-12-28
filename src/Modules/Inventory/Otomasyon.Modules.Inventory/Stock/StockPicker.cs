using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>A suggested place to take goods from (the smart pick): what is there and how much to take.</summary>
internal sealed record PickSuggestion(
    Guid BranchId, Guid BinId, string BinCode, BinKind BinKind, Guid BatchId, Guid ConditionId, DateOnly ReceiptDate, decimal Take, decimal Available);

/// <summary>Goods on a shelf or in Gelenler and whether the place is in a count, when nothing may be taken from it.</summary>
internal sealed record ShelfGoods(PickCandidate Candidate, bool InCount);

/// <summary>What the candidates of a source are filtered by; an empty dimension is not filtered.</summary>
internal sealed record CandidateFilter(
    Guid ProductId,
    IReadOnlyCollection<Guid> BranchIds,
    IReadOnlyCollection<BinKind> Kinds,
    DocumentRef Document,
    Guid? BinId = null,
    Guid? BatchId = null,
    Guid? ConditionId = null,
    Guid? ExcludeBinId = null,
    bool SkipCountLocked = false,
    DocumentRef BroughtBy = default);

/// <summary>
/// Reads the balances goods can be taken from, each with whether its shelf waits for a count (read without a lock: it only
/// orders, T2-05), and orders them with <see cref="PickOrder"/>: the posting uses it for a
/// source that leaves dimensions open, and <see cref="SuggestAsync"/> shows the same order to a screen (issue 11),
/// where the worker may pick another place.
/// </summary>
internal sealed class StockPicker(InventoryDbContext db)
{
    public async Task<List<PickCandidate>> CandidatesAsync(CandidateFilter filter, CancellationToken cancellationToken)
    {
        var query =
            from q in db.StockQuants.AsNoTracking()
            join b in db.Bins on q.BinId equals b.Id
            join bt in db.Batches on q.BatchId equals bt.Id
            join c in db.StorageConditions on q.ConditionId equals c.Id
            where q.ProductId == filter.ProductId && q.Quantity > 0
                && filter.BranchIds.Contains(q.BranchId)
                && q.DocumentKind == filter.Document.Kind && q.DocumentId == filter.Document.Id
            select new { q, b, bt, c };

        if (filter.BinId is { } binId)
        {
            query = query.Where(x => x.q.BinId == binId);
        }
        else
        {
            query = query.Where(x => filter.Kinds.Contains(x.q.BinKind));
        }

        if (filter.BatchId is { } batchId)
        {
            query = query.Where(x => x.q.BatchId == batchId);
        }

        if (!filter.BroughtBy.IsNone)
        {
            query = query.Where(x => x.bt.SourceDocumentKind == filter.BroughtBy.Kind && x.bt.SourceDocumentId == filter.BroughtBy.Id);
        }

        if (filter.ConditionId is { } conditionId)
        {
            query = query.Where(x => x.q.ConditionId == conditionId);
        }

        if (filter.ExcludeBinId is { } excluded)
        {
            query = query.Where(x => x.q.BinId != excluded);
        }

        if (filter.SkipCountLocked)
        {
            query = query.Where(x => x.b.CountLockId == null);
        }

        var tasks = db.CountTasks;
        var rows = await query
            .Select(x => new
            {
                CountPending = tasks.Any(t => t.BinId == x.b.Id && t.ClosedAt == null),
                x.q.Id, x.q.ProductId, x.q.BranchId, x.q.BinId, x.q.BinKind, x.b.SortKey, x.b.Code, x.q.BatchId, x.bt.ReceiptDate,
                x.q.ConditionId, x.c.Priority, x.q.Quantity, x.q.DocumentKind, x.q.DocumentId,
            })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r => new PickCandidate(
            r.Id, r.ProductId, r.BranchId, r.BinId, r.BinKind, r.SortKey, r.Code, r.BatchId, r.ReceiptDate, r.ConditionId, r.Priority, r.Quantity,
            new DocumentRef(r.DocumentKind, r.DocumentId), r.CountPending))];
    }

    /// <summary>
    /// The free goods of many products on the shelves and in Gelenler of one location, read in one query (a pick list may have
    /// 500 products), each with whether its place is in a count.
    /// </summary>
    public async Task<ILookup<Guid, ShelfGoods>> OnShelvesAsync(Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var tasks = db.CountTasks;
        var rows = await (
            from q in db.StockQuants.AsNoTracking()
            join b in db.Bins on q.BinId equals b.Id
            join bt in db.Batches on q.BatchId equals bt.Id
            join c in db.StorageConditions on q.ConditionId equals c.Id
            where productIds.Contains(q.ProductId) && q.Quantity > 0 && q.BranchId == branchId
                && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming)
                && q.DocumentKind == DocumentRef.None.Kind && q.DocumentId == DocumentRef.None.Id
            select new
            {
                q.Id, q.ProductId, q.BinId, q.BinKind, b.SortKey, b.Code, q.BatchId, bt.ReceiptDate, q.ConditionId, c.Priority, q.Quantity,
                InCount = b.CountLockId != null, CountPending = tasks.Any(t => t.BinId == b.Id && t.ClosedAt == null),
            }).ToListAsync(cancellationToken);
        return rows.ToLookup(r => r.ProductId, r => new ShelfGoods(
            new PickCandidate(
                r.Id, r.ProductId, branchId, r.BinId, r.BinKind, r.SortKey, r.Code, r.BatchId, r.ReceiptDate, r.ConditionId, r.Priority, r.Quantity,
                DocumentRef.None, r.CountPending),
            r.InCount));
    }

    /// <summary>
    /// Where to take <paramref name="quantity"/> base units of a product from, read-only: shelves and Gelenler of the
    /// allowed locations, the preferred location first, then the pick order. Count-locked bins are left out. When there is
    /// not enough, the suggestion covers what there is.
    /// </summary>
    public async Task<IReadOnlyList<PickSuggestion>> SuggestAsync(
        Guid productId, decimal quantity, Guid? preferredBranchId, IReadOnlyCollection<Guid> allowedBranchIds, CancellationToken cancellationToken)
    {
        if (allowedBranchIds.Count == 0 || quantity <= 0)
        {
            return [];
        }

        var candidates = await CandidatesAsync(
            new CandidateFilter(productId, allowedBranchIds, [BinKind.Shelf, BinKind.Incoming], DocumentRef.None, SkipCountLocked: true),
            cancellationToken);
        return [.. PickOrder.Allocate(PickOrder.Sort(candidates, preferredBranchId), quantity).Select(p => new PickSuggestion(
            p.Candidate.BranchId, p.Candidate.BinId, p.Candidate.BinCode, p.Candidate.BinKind, p.Candidate.BatchId, p.Candidate.ConditionId,
            p.Candidate.ReceiptDate, p.Take, p.Candidate.Quantity))];
    }
}
