using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.PutBacks;

/// <summary>A shelf or Gelenler, as a suggestion needs it; <paramref name="EntryLocked"/>: a count keeps goods from coming in (a setting, issue 12).</summary>
internal sealed record PutBackPlace(Guid Id, string Code, BinKind Kind, bool IsActive, bool EntryLocked)
{
    /// <summary>Why no goods are put there; null when they are. The engine would refuse them (issue 12).</summary>
    public string? Reason => EntryLocked ? $"{MovementTexts.Bin(Code, Kind)} sayımda" : IsActive ? null : $"{Code} pasif";
}

/// <summary>A part of goods and the place it was taken from last; <see cref="BinId"/> null: from none at this location.</summary>
internal readonly record struct TakenPart(Guid? BinId, DateTimeOffset At, decimal Quantity);

/// <summary>Goods taken from a shelf or Gelenler into the areas of a document, or put back from them (<paramref name="IsReturn"/>).</summary>
internal readonly record struct ShelfMove(Guid BinId, DateTimeOffset At, decimal Quantity, bool IsReturn);

/// <summary>Goods of one batch and condition in the areas of a document, with the place they came from and where to put them back.</summary>
internal sealed record HeldRow(
    Guid DocumentId, Guid ProductId, Guid BatchId, DateOnly ReceiptDate, Guid ConditionId, string ConditionName, TakenPart Taken, PutBackPlace? Previous)
{
    public decimal Quantity => Taken.Quantity;

    public PutBackPlace? Suggested { get; init; }

    public string? Reason { get; init; }
}

/// <summary>
/// Where goods in the areas of orders and transfers came from, and where to put them back (T2-09, K6): the one place that tells it, for
/// the list, the pages of both documents and a return that names no shelf. Nothing of it is stored; it is read from the movements of the
/// documents, those that were reversed left out (review 11, N6).
/// </summary>
internal static class HeldShelves
{
    private sealed record Moved(
        Guid DocumentId, MovementKind Kind, DateTimeOffset At, int LineNo, Guid ProductId, Guid BatchId, Guid? ConditionId, Guid BinId, decimal Quantity);

    /// <summary>
    /// What each document of <paramref name="branches"/> (its location by its id) holds in Gidecekler and Ayrılanlar, what was taken last
    /// first. A fixed number of queries for any count of documents, and one more per location for goods that were picked nowhere there.
    /// </summary>
    public static async Task<ILookup<Guid, HeldRow>> ReadAsync(
        InventoryDbContext db, IReadOnlyDictionary<Guid, Guid> branches, bool countLocksEntry, CancellationToken cancellationToken)
    {
        var rows = new List<HeldRow>();
        foreach (var chunk in branches.Keys.Chunk(1000))
        {
            // The kinds and "Quantity > 0" stay literals: the filtered index matches constants only.
            var held = await (
                from q in db.StockQuants.AsNoTracking()
                join b in db.Batches on q.BatchId equals b.Id
                join c in db.StorageConditions on q.ConditionId equals c.Id
                where (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder || q.DocumentKind == DocumentKind.Transfer)
                    && chunk.Contains(q.DocumentId) && q.Quantity > 0 && (q.BinKind == BinKind.Outgoing || q.BinKind == BinKind.Reserved)
                group q.Quantity by new { q.DocumentId, q.ProductId, q.BatchId, b.ReceiptDate, q.ConditionId, c.Name } into g
                select new { g.Key, Quantity = g.Sum() })
                .ToListAsync(cancellationToken);
            if (held.Count == 0)
            {
                continue;
            }

            var moves = await MovedAsync(db, [.. held.Select(h => h.Key.DocumentId).Distinct()], cancellationToken);
            var places = await PlacesAsync(db, [.. moves.Select(m => m.BinId).Distinct()], countLocksEntry, cancellationToken);
            var byGoods = moves.ToLookup(m => (m.DocumentId, m.ProductId, m.BatchId, m.ConditionId));
            foreach (var (key, quantity) in held.Select(h => (h.Key, h.Quantity)))
            {
                var own = byGoods[(key.DocumentId, key.ProductId, key.BatchId, key.ConditionId)]
                    .Select(m => new ShelfMove(m.BinId, m.At, m.Quantity, m.Kind == MovementKind.Unreserve));
                rows.AddRange(Split(quantity, own)
                    .Select(part => new HeldRow(
                        key.DocumentId, key.ProductId, key.BatchId, key.ReceiptDate, key.ConditionId, key.Name, part,
                        part.BinId is { } bin ? places.GetValueOrDefault(bin) : null)));
            }
        }

        return (await SuggestedAsync(db, branches, rows, countLocksEntry, cancellationToken))
            .OrderByDescending(r => r.Taken.At)
            .ThenBy(r => r.Previous?.Code, StringComparer.Ordinal)
            .ThenBy(r => r.ReceiptDate)
            .ThenBy(r => r.BatchId)
            .ToLookup(r => r.DocumentId);
    }

    /// <summary>What one document holds, for its page; the goods of a product the catalog no longer finds are left out, like its lines.</summary>
    public static async Task<IReadOnlyList<PutBackRow>> OfDocumentAsync(
        InventoryDbContext db, IProductCatalog catalog, Guid documentId, Guid branchId, bool countLocksEntry, CancellationToken cancellationToken)
    {
        var held = (await ReadAsync(db, new Dictionary<Guid, Guid> { [documentId] = branchId }, countLocksEntry, cancellationToken))[documentId].ToList();
        if (held.Count == 0)
        {
            return [];
        }

        var rows = await RowsAsync(catalog, held, cancellationToken);
        return [.. held.SelectMany(h => rows[h])];
    }

    /// <summary>The rows as a screen shows them, by the held row.</summary>
    public static async Task<ILookup<HeldRow, PutBackRow>> RowsAsync(IProductCatalog catalog, IReadOnlyCollection<HeldRow> held, CancellationToken cancellationToken)
    {
        var products = await catalog.FindManyAsync([.. held.Select(h => h.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        return held.Where(h => products.ContainsKey(h.ProductId)).ToLookup(h => h, h =>
        {
            var product = products[h.ProductId];
            return new PutBackRow(
                h.ProductId, product.InternalCode, product.Designation, units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty, product.BaseUnitAllowsFraction,
                h.Quantity, h.BatchId, h.ReceiptDate, h.ConditionId, h.ConditionName, product.TracksStorageCondition)
            {
                PreviousBinId = h.Previous?.Id,
                PreviousBinCode = h.Previous?.Code,
                SuggestedBinId = h.Suggested?.Id,
                SuggestedBinCode = h.Suggested?.Code,
                SuggestedBlocked = h.Suggested?.Reason is not null,
                Reason = h.Reason,
            };
        });
    }

    /// <summary>
    /// Which part of the goods came from which place, what was taken last first. The <paramref name="moves"/> are walked as they happened: a
    /// return takes only off what was picked before it, first off the place it went to, the rest off the last ones, for whoever works down
    /// the list put those away first. Of what is left then the last <paramref name="held"/> are still here, the others were delivered; goods
    /// beyond it came from another location.
    /// </summary>
    internal static IReadOnlyList<TakenPart> Split(decimal held, IEnumerable<ShelfMove> moves)
    {
        // Taken last at the end.
        var places = new List<TakenPart>();
        foreach (var move in moves)
        {
            var same = places.FindIndex(p => p.BinId == move.BinId);
            if (!move.IsReturn)
            {
                var there = same < 0 ? 0m : places[same].Quantity;
                if (same >= 0)
                {
                    places.RemoveAt(same);
                }

                places.Add(new TakenPart(move.BinId, move.At, there + move.Quantity));
                continue;
            }

            var back = same < 0 ? move.Quantity : TakeOff(same, move.Quantity);
            for (var i = places.Count - 1; i >= 0; i--)
            {
                back = TakeOff(i, back);
            }
        }

        var parts = new List<TakenPart>();
        for (var i = places.Count - 1; i >= 0; i--)
        {
            var part = Math.Min(places[i].Quantity, held);
            held -= part;
            if (part > 0)
            {
                parts.Add(places[i] with { Quantity = part });
            }
        }

        return held > 0 ? [.. parts, new TakenPart(null, default, held)] : parts;

        // Takes what there is off a place and answers what is left of the quantity.
        decimal TakeOff(int place, decimal quantity)
        {
            var off = Math.Min(places[place].Quantity, quantity);
            places[place] = places[place] with { Quantity = places[place].Quantity - off };
            return quantity - off;
        }
    }

    /// <summary>What was taken from shelves and Gelenler into the areas of the documents and what went back, as it happened.</summary>
    private static async Task<List<Moved>> MovedAsync(InventoryDbContext db, List<Guid> documentIds, CancellationToken cancellationToken)
    {
        var reversals = db.StockMovements;
        var taken = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            join b in db.Bins on l.FromBinId equals b.Id
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder || m.DocumentKind == DocumentKind.Transfer)
                && documentIds.Contains(m.DocumentId) && (m.Kind == MovementKind.Reserve || m.Kind == MovementKind.Pick)
                && (b.Kind == BinKind.Shelf || b.Kind == BinKind.Incoming) && !reversals.Any(r => r.ReversesMovementId == m.Id)
            select new Moved(m.DocumentId, m.Kind, m.CreatedAt, l.LineNo, l.ProductId, l.BatchId, l.ToConditionId, b.Id, l.Quantity))
            .ToListAsync(cancellationToken);
        var returned = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder || m.DocumentKind == DocumentKind.Transfer)
                && documentIds.Contains(m.DocumentId) && m.Kind == MovementKind.Unreserve && l.ToBinId != null && !reversals.Any(r => r.ReversesMovementId == m.Id)
            select new Moved(m.DocumentId, m.Kind, m.CreatedAt, l.LineNo, l.ProductId, l.BatchId, l.FromConditionId, l.ToBinId!.Value, l.Quantity))
            .ToListAsync(cancellationToken);
        return [.. taken.Concat(returned).OrderBy(m => m.At).ThenBy(m => m.LineNo)];
    }

    /// <summary>
    /// The place to put each row back: the one it came from; when that takes no goods Gelenler, with why. Goods picked nowhere here go
    /// where the product lies now (the first of the pick order that takes goods), or to Gelenler. A row led to Gelenler while that is
    /// counted says so too (T2-10): it waits, or its user names another shelf. A count that lets goods in stands in nobody's way.
    /// </summary>
    private static async Task<IReadOnlyList<HeldRow>> SuggestedAsync(
        InventoryDbContext db, IReadOnlyDictionary<Guid, Guid> branches, List<HeldRow> rows, bool countLocksEntry, CancellationToken cancellationToken)
    {
        var incoming = rows.Count == 0 ? [] : await IncomingAsync(db, [.. rows.Select(r => branches[r.DocumentId]).Distinct()], countLocksEntry, cancellationToken);
        var lies = new Dictionary<(Guid BranchId, Guid ProductId), PutBackPlace>();
        foreach (var branch in rows.Where(r => r.Previous is null).GroupBy(r => branches[r.DocumentId], r => r.ProductId))
        {
            var goods = await new StockPicker(db).OnShelvesAsync(branch.Key, [.. branch.Distinct()], cancellationToken);
            var candidates = goods.SelectMany(g => g).Select(g => g.Candidate).Where(c => c.BinKind == BinKind.Shelf).ToList();
            var places = await PlacesAsync(db, [.. candidates.Select(c => c.BinId).Distinct()], countLocksEntry, cancellationToken);
            foreach (var product in candidates.Where(c => places[c.BinId].Reason is null).GroupBy(c => c.ProductId))
            {
                lies[(branch.Key, product.Key)] = places[PickOrder.Sort(product, branch.Key)[0].BinId];
            }
        }

        return [.. rows.Select(r =>
        {
            var branch = branches[r.DocumentId];
            var reason = r.Previous?.Reason;
            var suggested = (reason is null ? r.Previous ?? lies.GetValueOrDefault((branch, r.ProductId)) : null) ?? incoming.GetValueOrDefault(branch);
            string[] reasons = [.. new[] { reason, suggested?.Reason }.OfType<string>().Distinct()];
            return r with { Reason = reasons.Length == 0 ? null : string.Join(", ", reasons), Suggested = suggested };
        })];
    }

    private static Task<Dictionary<Guid, PutBackPlace>> PlacesAsync(
        InventoryDbContext db, List<Guid> binIds, bool countLocksEntry, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).Select(b => new PutBackPlace(b.Id, b.Code, b.Kind, b.IsActive, countLocksEntry && b.CountLockId != null))
            .ToDictionaryAsync(b => b.Id, cancellationToken);

    /// <summary>Gelenler by location.</summary>
    private static Task<Dictionary<Guid, PutBackPlace>> IncomingAsync(
        InventoryDbContext db, List<Guid> branchIds, bool countLocksEntry, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().Where(b => branchIds.Contains(b.BranchId) && b.Kind == BinKind.Incoming)
            .Select(b => new { b.BranchId, Place = new PutBackPlace(b.Id, b.Code, b.Kind, b.IsActive, countLocksEntry && b.CountLockId != null) })
            .ToDictionaryAsync(b => b.BranchId, b => b.Place, cancellationToken);
}
