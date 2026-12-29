using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.PutBacks;

/// <summary>A shelf or Gelenler, as a suggestion needs it.</summary>
internal sealed record PutBackPlace(Guid Id, string Code, bool IsActive, bool InCount)
{
    /// <summary>Why no goods are put there; null when they are. The engine would refuse them (issue 12).</summary>
    public string? Reason => InCount ? $"{Code} sayımda" : IsActive ? null : $"{Code} pasif";
}

/// <summary>A part of goods and the place it was taken from last; <see cref="BinId"/> null: from none at this location.</summary>
internal readonly record struct TakenPart(Guid? BinId, DateTimeOffset At, decimal Quantity);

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
        InventoryDbContext db, IReadOnlyDictionary<Guid, Guid> branches, CancellationToken cancellationToken)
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
            var places = await PlacesAsync(db, [.. moves.Select(m => m.BinId).Distinct()], cancellationToken);
            var byGoods = moves.ToLookup(m => (m.DocumentId, m.ProductId, m.BatchId, m.ConditionId));
            foreach (var (key, quantity) in held.Select(h => (h.Key, h.Quantity)))
            {
                var own = byGoods[(key.DocumentId, key.ProductId, key.BatchId, key.ConditionId)].ToLookup(m => m.Kind == MovementKind.Unreserve);
                rows.AddRange(Split(quantity, [.. own[false].Select(m => new TakenPart(m.BinId, m.At, m.Quantity))], own[true].Select(m => (m.BinId, m.Quantity)))
                    .Select(part => new HeldRow(
                        key.DocumentId, key.ProductId, key.BatchId, key.ReceiptDate, key.ConditionId, key.Name, part,
                        part.BinId is { } bin ? places.GetValueOrDefault(bin) : null)));
            }
        }

        return (await SuggestedAsync(db, branches, rows, cancellationToken))
            .OrderByDescending(r => r.Taken.At)
            .ThenBy(r => r.Previous?.Code, StringComparer.Ordinal)
            .ThenBy(r => r.ReceiptDate)
            .ThenBy(r => r.BatchId)
            .ToLookup(r => r.DocumentId);
    }

    /// <summary>What one document holds, for its page; the goods of a product the catalog no longer finds are left out, like its lines.</summary>
    public static async Task<IReadOnlyList<PutBackRow>> OfDocumentAsync(
        InventoryDbContext db, IProductCatalog catalog, Guid documentId, Guid branchId, CancellationToken cancellationToken)
    {
        var held = (await ReadAsync(db, new Dictionary<Guid, Guid> { [documentId] = branchId }, cancellationToken))[documentId].ToList();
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
                Reason = h.Reason,
            };
        });
    }

    /// <summary>
    /// For a return that names neither shelf nor goods: where each product was last taken from for the document (T2-04, K12), Gelenler when
    /// that shelf takes no goods; a product that is not in the answer goes to <c>Incoming</c>. What went back since does not change it, so
    /// the same form sent again finds the same shelf.
    /// </summary>
    public static async Task<(IReadOnlyDictionary<Guid, PutBackPlace> Shelves, PutBackPlace? Incoming)> LastAsync(
        InventoryDbContext db, Guid documentId, Guid branchId, CancellationToken cancellationToken)
    {
        var last = (await MovedAsync(db, [documentId], cancellationToken)).Where(m => m.Kind != MovementKind.Unreserve)
            .GroupBy(m => m.ProductId).ToDictionary(g => g.Key, g => g.First().BinId);
        var places = await PlacesAsync(db, [.. last.Values.Distinct()], cancellationToken);
        return (
            last.Where(l => places[l.Value].Reason is null).ToDictionary(l => l.Key, l => places[l.Value]),
            (await IncomingAsync(db, [branchId], cancellationToken)).GetValueOrDefault(branchId));
    }

    /// <summary>
    /// Which part of the goods came from which place: filled from the one goods were taken from last (<paramref name="taken"/> is sorted so).
    /// What went back to such a place is off it already, and what went elsewhere is off the last ones: whoever works down the list put those
    /// away first. What is left came from another location.
    /// </summary>
    internal static IReadOnlyList<TakenPart> Split(decimal held, IReadOnlyList<TakenPart> taken, IEnumerable<(Guid BinId, decimal Quantity)> returned)
    {
        var places = taken.GroupBy(t => t.BinId).Select(g => g.First() with { Quantity = g.Sum(t => t.Quantity) }).ToList();
        var elsewhere = 0m;
        foreach (var back in returned.GroupBy(r => r.BinId, r => r.Quantity))
        {
            var place = places.FindIndex(p => p.BinId == back.Key);
            elsewhere += place < 0 ? back.Sum() : TakeOff(place, back.Sum());
        }

        for (var i = 0; i < places.Count; i++)
        {
            elsewhere = TakeOff(i, elsewhere);
        }

        var parts = new List<TakenPart>();
        foreach (var place in places)
        {
            var part = Math.Min(place.Quantity, held);
            held -= part;
            if (part > 0)
            {
                parts.Add(place with { Quantity = part });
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

    /// <summary>What was taken from shelves and Gelenler into the areas of the documents and what went back, the last first.</summary>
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
        return [.. taken.Concat(returned).OrderByDescending(m => m.At).ThenByDescending(m => m.LineNo)];
    }

    /// <summary>
    /// The place to put each row back: the one it came from; when that takes no goods Gelenler, with why. Goods picked nowhere here go
    /// where the product lies now (the first of the pick order that takes goods), or to Gelenler.
    /// </summary>
    private static async Task<IReadOnlyList<HeldRow>> SuggestedAsync(
        InventoryDbContext db, IReadOnlyDictionary<Guid, Guid> branches, List<HeldRow> rows, CancellationToken cancellationToken)
    {
        var incoming = rows.Count == 0 ? [] : await IncomingAsync(db, [.. rows.Select(r => branches[r.DocumentId]).Distinct()], cancellationToken);
        var lies = new Dictionary<(Guid BranchId, Guid ProductId), PutBackPlace>();
        foreach (var branch in rows.Where(r => r.Previous is null).GroupBy(r => branches[r.DocumentId], r => r.ProductId))
        {
            var goods = await new StockPicker(db).OnShelvesAsync(branch.Key, [.. branch.Distinct()], cancellationToken);
            var candidates = goods.SelectMany(g => g).Select(g => g.Candidate).Where(c => c.BinKind == BinKind.Shelf).ToList();
            var places = await PlacesAsync(db, [.. candidates.Select(c => c.BinId).Distinct()], cancellationToken);
            foreach (var product in candidates.Where(c => places[c.BinId].Reason is null).GroupBy(c => c.ProductId))
            {
                lies[(branch.Key, product.Key)] = places[PickOrder.Sort(product, branch.Key)[0].BinId];
            }
        }

        return [.. rows.Select(r =>
        {
            var branch = branches[r.DocumentId];
            var reason = r.Previous?.Reason;
            return r with
            {
                Reason = reason,
                Suggested = (reason is null ? r.Previous ?? lies.GetValueOrDefault((branch, r.ProductId)) : null) ?? incoming.GetValueOrDefault(branch),
            };
        })];
    }

    private static Task<Dictionary<Guid, PutBackPlace>> PlacesAsync(InventoryDbContext db, List<Guid> binIds, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().Where(b => binIds.Contains(b.Id)).Select(b => new PutBackPlace(b.Id, b.Code, b.IsActive, b.CountLockId != null))
            .ToDictionaryAsync(b => b.Id, cancellationToken);

    /// <summary>Gelenler by location.</summary>
    private static Task<Dictionary<Guid, PutBackPlace>> IncomingAsync(InventoryDbContext db, List<Guid> branchIds, CancellationToken cancellationToken) =>
        db.Bins.AsNoTracking().Where(b => branchIds.Contains(b.BranchId) && b.Kind == BinKind.Incoming)
            .Select(b => new { b.BranchId, Place = new PutBackPlace(b.Id, b.Code, b.IsActive, b.CountLockId != null) })
            .ToDictionaryAsync(b => b.BranchId, b => b.Place, cancellationToken);
}
