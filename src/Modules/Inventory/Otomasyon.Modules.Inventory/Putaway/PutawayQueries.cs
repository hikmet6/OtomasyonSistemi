using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>A product in one storage condition: the key of a list line and of what Gelenler holds.</summary>
internal readonly record struct ProductCondition(Guid ProductId, Guid ConditionId);

/// <summary>Where a list looks for its goods: a location's Gelenler, all of it or only what a source document brought.</summary>
internal readonly record struct IncomingScope(Guid BranchId, DocumentRef Source);

/// <summary>A shelving of a list as the ledger has it; a reversal counts negative and names the shelf the goods left.</summary>
internal sealed record ShelvingRow(
    Guid ListId, Guid MovementId, Guid ProductId, Guid ConditionId, Guid BinId, decimal Quantity, DateTimeOffset At, Guid? By, bool IsReversal);

/// <summary>
/// The reads of the putaway lists over the ledger and the balances (T2-02, ADR 0009): what Gelenler holds, what the
/// lists shelved, where a product stands, and whether a document's goods are shelved (Raflandı, K7). Nothing is written.
/// </summary>
internal sealed class PutawayQueries(InventoryDbContext db)
{
    /// <summary>
    /// What a location's Gelenler holds per product and condition: all of it, and the part whose batch came with
    /// <paramref name="source"/> (zero without a source). Only balances tied to no document: goods held under a goods
    /// receipt lie in Hasarlı, never here.
    /// </summary>
    public async Task<Dictionary<ProductCondition, (decimal All, decimal Sourced)>> IncomingAsync(
        Guid branchId, DocumentRef source, CancellationToken cancellationToken)
    {
        var query =
            from q in db.StockQuants.AsNoTracking()
            join b in db.Batches on q.BatchId equals b.Id
            where q.BranchId == branchId && q.BinKind == BinKind.Incoming && q.Quantity > 0 && q.DocumentKind == DocumentKind.None
            select new { q.ProductId, q.ConditionId, q.Quantity, Sourced = b.SourceDocumentKind == source.Kind && b.SourceDocumentId == source.Id };
        var rows = await query
            .GroupBy(x => new { x.ProductId, x.ConditionId })
            .Select(g => new { g.Key.ProductId, g.Key.ConditionId, All = g.Sum(x => x.Quantity), Sourced = g.Sum(x => x.Sourced ? x.Quantity : 0m) })
            .ToListAsync(cancellationToken);
        return rows.ToDictionary(
            r => new ProductCondition(r.ProductId, r.ConditionId),
            r => (r.All, source.IsNone ? 0m : r.Sourced));
    }

    /// <summary>
    /// What Gelenler holds in each scope per product and condition: the location's all, or a source's goods only. One query
    /// whatever the number of scopes: the lists' screens read every open list again on each stock signal.
    /// </summary>
    public async Task<Dictionary<(IncomingScope Scope, ProductCondition Key), decimal>> InScopeAsync(
        IReadOnlyCollection<IncomingScope> scopes, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var wanted = scopes.ToHashSet();
        var branchIds = wanted.Select(s => s.BranchId).Distinct().ToList();
        var rows = await (
            from q in db.StockQuants.AsNoTracking()
            join b in db.Batches on q.BatchId equals b.Id
            where branchIds.Contains(q.BranchId) && productIds.Contains(q.ProductId)
                && q.BinKind == BinKind.Incoming && q.Quantity > 0 && q.DocumentKind == DocumentKind.None
            group q.Quantity by new { q.BranchId, b.SourceDocumentKind, b.SourceDocumentId, q.ProductId, q.ConditionId } into g
            select new { g.Key.BranchId, g.Key.SourceDocumentKind, g.Key.SourceDocumentId, g.Key.ProductId, g.Key.ConditionId, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);

        var result = new Dictionary<(IncomingScope, ProductCondition), decimal>();
        foreach (var row in rows)
        {
            // A batch of a source counts for that source's lists and, with all the others, for the location's own.
            var key = new ProductCondition(row.ProductId, row.ConditionId);
            var everything = new IncomingScope(row.BranchId, DocumentRef.None);
            var sourced = new IncomingScope(row.BranchId, new DocumentRef(row.SourceDocumentKind, row.SourceDocumentId));
            foreach (var scope in new[] { everything, sourced }.Distinct().Where(wanted.Contains))
            {
                result[(scope, key)] = result.GetValueOrDefault((scope, key)) + row.Quantity;
            }
        }

        return result;
    }

    /// <summary>
    /// The shelvings of these lists from the ledger, in the order written: the Move lines that name a list, and the
    /// reversals of them (negative). The kind of document stays a literal so the ledger's document index is used.
    /// </summary>
    public async Task<List<ShelvingRow>> ShelvingsAsync(IReadOnlyCollection<Guid> listIds, CancellationToken cancellationToken)
    {
        if (listIds.Count == 0)
        {
            return [];
        }

        var rows = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where m.DocumentKind == DocumentKind.PutawayList && listIds.Contains(m.DocumentId)
                && (m.Kind == MovementKind.Move || m.Kind == MovementKind.Reversal)
            orderby m.CreatedAt, l.LineNo
            select new { m.DocumentId, m.Id, m.Kind, m.CreatedAt, m.CreatedBy, l.ProductId, l.FromConditionId, l.ToConditionId, l.FromBinId, l.ToBinId, l.Quantity })
            .ToListAsync(cancellationToken);
        return [.. rows.Select(r =>
        {
            var reversal = r.Kind == MovementKind.Reversal;
            // A move keeps its condition; a reversal takes the goods from the shelf back to Gelenler.
            var condition = (reversal ? r.FromConditionId : r.ToConditionId) ?? r.FromConditionId ?? Guid.Empty;
            var bin = (reversal ? r.FromBinId : r.ToBinId) ?? Guid.Empty;
            return new ShelvingRow(r.DocumentId, r.Id, r.ProductId, condition, bin, reversal ? -r.Quantity : r.Quantity, r.CreatedAt, r.CreatedBy, reversal);
        })];
    }

    /// <summary>What each line of these lists shelved (signed sum of its shelvings).</summary>
    public async Task<Dictionary<(Guid ListId, ProductCondition Key), decimal>> ShelvedAsync(IReadOnlyCollection<Guid> listIds, CancellationToken cancellationToken) =>
        (await ShelvingsAsync(listIds, cancellationToken))
            .GroupBy(r => (r.ListId, new ProductCondition(r.ProductId, r.ConditionId)))
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity));

    /// <summary>
    /// What the open lists of a location still plan per product and condition (planned less shelved, never below zero);
    /// with a source, only the open lists of that source.
    /// </summary>
    public async Task<Dictionary<ProductCondition, decimal>> OpenPlannedAsync(Guid branchId, DocumentRef? source, CancellationToken cancellationToken)
    {
        var lists = db.PutawayLists.AsNoTracking().Where(l => l.BranchId == branchId && l.ClosedAt == null);
        if (source is { } s)
        {
            lists = lists.Where(l => l.SourceDocumentKind == s.Kind && l.SourceDocumentId == s.Id);
        }

        var lines = await (
            from line in db.PutawayListLines.AsNoTracking()
            join list in lists on line.ListId equals list.Id
            select new { line.ListId, line.ProductId, line.ConditionId, line.PlannedQuantity })
            .ToListAsync(cancellationToken);
        var shelved = await ShelvedAsync([.. lines.Select(l => l.ListId).Distinct()], cancellationToken);
        return lines
            .GroupBy(l => new ProductCondition(l.ProductId, l.ConditionId))
            .ToDictionary(
                g => g.Key,
                g => g.Sum(l => PutawayRules.Left(l.PlannedQuantity, shelved.GetValueOrDefault((l.ListId, g.Key)))));
    }

    /// <summary>The balances of these products on the location's shelves (one row per bin and condition), for the suggestion.</summary>
    public async Task<ILookup<Guid, ShelfHolding>> HoldingsAsync(Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        if (productIds.Count == 0)
        {
            return Array.Empty<ShelfHolding>().ToLookup(h => h.BinId);
        }

        var rows = await (
            from q in db.StockQuants.AsNoTracking()
            join b in db.Bins on q.BinId equals b.Id
            where productIds.Contains(q.ProductId) && q.BranchId == branchId && q.BinKind == BinKind.Shelf && q.Quantity > 0
                && q.DocumentKind == DocumentKind.None
            group q.Quantity by new { q.ProductId, q.BinId, b.Code, b.SortKey, b.Kind, b.IsActive, Locked = b.CountLockId != null, q.ConditionId } into g
            select new { g.Key.ProductId, g.Key.BinId, g.Key.Code, g.Key.SortKey, g.Key.Kind, g.Key.IsActive, g.Key.Locked, g.Key.ConditionId, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);
        return rows.ToLookup(
            r => r.ProductId,
            r => new ShelfHolding(r.BinId, r.Code, r.SortKey, r.Kind, r.IsActive, r.Locked, r.ConditionId, r.Quantity));
    }

    /// <summary>
    /// Raflandı (K7) of each document at the location it belongs to: whether its batches ever brought goods into Gelenler
    /// there (by movements that stand: a reversed one and a reversal do not count) and whether any of them is still there.
    /// A transfer takes the same batch into another location's Gelenler, which is that location's to shelve (T2-06, D-7).
    /// Derived, so a shelving reversed or goods released into Gelenler later make the document wait again by themselves.
    /// </summary>
    public async Task<IReadOnlyDictionary<DocumentRef, ShelvingState>> ShelvingStateAsync(IReadOnlyCollection<IncomingScope> documents, CancellationToken cancellationToken)
    {
        var branchOf = documents.Distinct().ToDictionary(d => d.Source, d => d.BranchId);
        var branchIds = branchOf.Values.Distinct().ToList();
        var result = branchOf.Keys.ToDictionary(d => d, _ => ShelvingState.NothingToShelve);
        var batches = new List<(Guid Id, Guid ProductId, DocumentRef Document)>();
        foreach (var kind in result.Keys.Where(d => !d.IsNone).GroupBy(d => d.Kind))
        {
            var ids = kind.Select(d => d.Id).ToList();
            var documentKind = kind.Key;
            // The kind as a literal: a parameter cannot be matched to the filter of IX_Batches_SourceDocument.
            var found = await db.Batches.AsNoTracking()
                .Where(b => b.SourceDocumentKind == EF.Constant(documentKind) && ids.Contains(b.SourceDocumentId))
                .Select(b => new { b.Id, b.ProductId, b.SourceDocumentId })
                .ToListAsync(cancellationToken);
            batches.AddRange(found.Select(b => (b.Id, b.ProductId, new DocumentRef(kind.Key, b.SourceDocumentId))));
        }

        if (batches.Count == 0)
        {
            return result;
        }

        var batchIds = batches.Select(b => b.Id).ToList();
        var productIds = batches.Select(b => b.ProductId).Distinct().ToList();
        var held = await db.StockQuants.AsNoTracking()
            .Where(q => branchIds.Contains(q.BranchId) && productIds.Contains(q.ProductId) && batchIds.Contains(q.BatchId)
                && q.BinKind == BinKind.Incoming && q.Quantity > 0)
            .GroupBy(q => new { q.BatchId, q.BranchId })
            .Select(g => new { g.Key.BatchId, g.Key.BranchId, Quantity = g.Sum(q => q.Quantity) })
            .ToDictionaryAsync(g => (g.BatchId, g.BranchId), g => g.Quantity, cancellationToken);
        var entered = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            join b in db.Bins on l.ToBinId equals b.Id
            where productIds.Contains(l.ProductId) && batchIds.Contains(l.BatchId) && b.Kind == BinKind.Incoming && branchIds.Contains(b.BranchId)
                && m.Kind != MovementKind.Reversal && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
            group l.Quantity by new { l.BatchId, b.BranchId } into g
            select new { g.Key.BatchId, g.Key.BranchId, Quantity = g.Sum() })
            .ToDictionaryAsync(g => (g.BatchId, g.BranchId), g => g.Quantity, cancellationToken);

        foreach (var document in batches.GroupBy(b => b.Document))
        {
            var branchId = branchOf[document.Key];
            result[document.Key] = PutawayRules.StateOf(
                document.Sum(b => entered.GetValueOrDefault((b.Id, branchId))), document.Sum(b => held.GetValueOrDefault((b.Id, branchId))));
        }

        return result;
    }
}
