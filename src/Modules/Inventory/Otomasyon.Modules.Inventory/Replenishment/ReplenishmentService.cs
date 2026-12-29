using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Replenishment;

/// <summary>
/// What the min and max of the cards say about the locations (T2-07): worked out on every read from the levels of the catalog,
/// the stock and the open transfers. It writes nothing; a transfer is opened by <see cref="TransferService"/>.
/// </summary>
internal sealed partial class ReplenishmentService(
    InventoryDbContext db, InventoryExportSnapshot snapshot, StockAvailability stock, TransferService transfers, IProductCatalog catalog, IBranchDirectory branches,
    BinAccess access)
{
    public const string NoTargetMessage = "Teslim alan lokasyona erişiminiz yok.";

    public const string ShortTextMessage = "Aramak için en az 2 karakter yazın.";

    private const int MinTextLength = 2;

    /// <summary>
    /// İkmal Önerisi (K6): the active cards the receiving location is short of and the sending one has free, by internal code.
    /// The caller works at the sender, as for opening the transfer, and sees the stock of the receiver.
    /// </summary>
    public async Task<(ReplenishmentList? Value, OperationProblem? Problem)> SuggestAsync(
        Guid sourceBranchId, Guid targetBranchId, string? q, CancellationToken cancellationToken)
    {
        if (CheckText(q) is { } shortText)
        {
            return (null, shortText);
        }

        if (await transfers.CheckBranchesAsync(sourceBranchId, targetBranchId, cancellationToken) is { } wrongBranch)
        {
            return (null, wrongBranch);
        }

        if (!await access.CanViewAsync(targetBranchId, cancellationToken))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, NoTargetMessage));
        }

        return (await snapshot.ReadAsync(() => ReadSuggestionsAsync(sourceBranchId, targetBranchId, q, cancellationToken), cancellationToken), null);
    }

    private async Task<ReplenishmentList> ReadSuggestionsAsync(Guid sourceBranchId, Guid targetBranchId, string? q, CancellationToken cancellationToken)
    {
        var needy = (await HoldingsAsync([targetBranchId], q, cancellationToken)).Where(h => h.IsBelowMin).ToList();
        var cards = await catalog.FindManyAsync([.. needy.Select(h => h.Level.ProductId)], cancellationToken);
        needy.RemoveAll(h => !cards.TryGetValue(h.Level.ProductId, out var card) || !card.IsActive || card.TrackingType == TrackingType.Serial);
        var free = await FreeAsync(sourceBranchId, [.. needy.Select(h => h.Level.ProductId)], cancellationToken);
        var suggested = needy
            .Select(h => (Holding: h, Card: cards[h.Level.ProductId], Free: free.GetValueOrDefault(h.Level.ProductId)))
            .Select(x => (x.Holding, x.Card, x.Free, Quantity: ReplenishmentRules.Suggested(x.Holding, x.Free, x.Card.BaseUnitAllowsFraction)))
            .Where(x => x.Quantity > 0)
            .OrderBy(x => x.Card.InternalCode, StringComparer.Ordinal)
            .ToList();

        var page = suggested.Take(TransferLimits.MaxLines).ToList();
        var units = await catalog.GetUnitNamesAsync([.. page.Select(x => x.Card.BaseUnitId).Distinct()], cancellationToken);
        var brands = await catalog.GetBrandNamesAsync([.. page.Select(x => x.Card.BrandId).Distinct()], cancellationToken);
        return new ReplenishmentList(
            [.. page.Select(x => new ReplenishmentItem(
                x.Card.Id,
                x.Card.InternalCode,
                x.Card.Designation,
                brands.GetValueOrDefault(x.Card.BrandId, string.Empty),
                units.GetValueOrDefault(x.Card.BaseUnitId, string.Empty),
                x.Card.BaseUnitAllowsFraction,
                x.Holding.Available,
                x.Holding.OnTheWay,
                x.Holding.Requested,
                x.Holding.Level.Min!.Value,
                x.Holding.Level.Max,
                x.Free,
                x.Quantity))],
            suggested.Count,
            needy.Count - suggested.Count);
    }

    private static OperationProblem? CheckText(string? text) =>
        text?.Trim().Length is > 0 and < MinTextLength ? OperationProblem.Invalid("q", ShortTextMessage) : null;

    /// <summary>
    /// Every card with a level at these locations, with what each of them has of it; passive cards too. Read it in a snapshot:
    /// goods taken over between its queries would be missing from both.
    /// </summary>
    private async Task<List<LocationHolding>> HoldingsAsync(IReadOnlyList<Guid> branchIds, string? text, CancellationToken cancellationToken)
    {
        var levels = await catalog.ListLocationLevelsAsync(branchIds, text, cancellationToken);
        if (levels.Count == 0)
        {
            return [];
        }

        var held = await stock.LevelsAsync([.. levels.Select(l => l.ProductId).Distinct()], branchIds, cancellationToken);
        var coming = await ComingAsync(branchIds, cancellationToken);
        return [.. levels.Select(level =>
        {
            var there = held.GetValueOrDefault(level.ProductId)?.Branches.FirstOrDefault(b => b.BranchId == level.BranchId);
            var (onTheWay, requested) = coming.GetValueOrDefault((level.ProductId, level.BranchId));
            return new LocationHolding(level, there?.Available ?? 0m, onTheWay, requested);
        })];
    }

    /// <summary>
    /// What open transfers bring to these locations (K3): the goods in Yoldaki of those that left (missing and added ones too,
    /// until they are taken over or decided on) and all that those being prepared ask for. A transfer leaves with everything it
    /// has in Gidecekler and is not picked for again, so each is one or the other; one query, so that none is caught as both.
    /// Goods bound to an order are the customer's: of those only what the order no longer wants comes to the location (T2-08, K8).
    /// </summary>
    private async Task<Dictionary<(Guid ProductId, Guid BranchId), (decimal OnTheWay, decimal Requested)>> ComingAsync(
        IReadOnlyList<Guid> branchIds, CancellationToken cancellationToken)
    {
        // Named here: an expression cannot use the context's own names for the transfer tables.
        IQueryable<Transfer> arriving = db.Transfers.Where(t => branchIds.Contains(t.TargetBranchId) && t.OrderId == null);
        IQueryable<TransferLine> lines = db.TransferLines;
        var onTheWay =
            from q in db.StockQuants
            where q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0 && q.BinKind == BinKind.InTransit
            join t in arriving on q.DocumentId equals t.Id
            where t.Status == TransferStatus.OnTheWay
            select new { q.ProductId, BranchId = t.TargetBranchId, OnTheWay = q.Quantity, Requested = 0m };
        var requested =
            from l in lines
            join t in arriving on l.TransferId equals t.Id
            where t.Status == TransferStatus.Preparing
            select new { l.ProductId, BranchId = t.TargetBranchId, OnTheWay = 0m, Requested = l.Quantity };
        var coming = await onTheWay.Concat(requested)
            .GroupBy(x => new { x.ProductId, x.BranchId })
            .Select(g => new { g.Key.ProductId, g.Key.BranchId, OnTheWay = g.Sum(x => x.OnTheWay), Requested = g.Sum(x => x.Requested) })
            .ToDictionaryAsync(x => (x.ProductId, x.BranchId), x => (x.OnTheWay, x.Requested), cancellationToken);
        foreach (var (key, unwanted) in await UnwantedAsync(branchIds, cancellationToken))
        {
            var others = coming.GetValueOrDefault(key);
            coming[key] = (others.OnTheWay + unwanted.OnTheWay, others.Requested + unwanted.Requested);
        }

        return coming;
    }

    /// <summary>
    /// What transfers bound to orders bring beyond what the orders still need (K8): taken over, it goes to Gelenler. An order's
    /// need is met first by what is on the way, which arrives first, so what is over is of what is still being prepared. Of a
    /// delivered order what nobody picked does not come: the sender is told to cancel it.
    /// </summary>
    private async Task<Dictionary<(Guid ProductId, Guid BranchId), (decimal OnTheWay, decimal Requested)>> UnwantedAsync(
        IReadOnlyList<Guid> branchIds, CancellationToken cancellationToken)
    {
        // Named here: an expression cannot use the context's own names for the transfer and order tables.
        IQueryable<Transfer> transfers = db.Transfers;
        IQueryable<CustomerOrderLine> orderLines = db.OrderLines;
        var bound = await (
            from t in transfers
            join o in db.CustomerOrders on t.OrderId equals (Guid?)o.Id
            // What is picked for a cancelled order goes back to a shelf at the sender: "Araç çıktı" refuses it (K7).
            where branchIds.Contains(t.TargetBranchId) && (t.Status == TransferStatus.OnTheWay || (t.Status == TransferStatus.Preparing && o.CancelledAt == null))
            select new { t.Id, OrderId = o.Id, t.TargetBranchId, IsOnTheWay = t.Status == TransferStatus.OnTheWay, IsCancelled = o.CancelledAt != null, IsClosed = o.ClosedAt != null })
            .ToDictionaryAsync(t => t.Id, cancellationToken);
        if (bound.Count == 0)
        {
            return [];
        }

        var orderIds = bound.Values.Select(t => t.OrderId).Distinct().ToList();
        var goods = await OrderGoods.ReadAsync(db, orderIds, cancellationToken);
        var wanted = await orderLines.AsNoTracking().Where(l => orderIds.Contains(l.OrderId))
            .ToDictionaryAsync(l => (l.OrderId, l.ProductId), l => l.Quantity, cancellationToken);
        var unwanted = new Dictionary<(Guid, Guid), (decimal OnTheWay, decimal Requested)>();
        foreach (var product in (await OrderGoods.ComingAsync(db, orderIds, cancellationToken)).Where(c => bound.TryGetValue(c.TransferId, out var transfer) && !(c.IsAllocated && transfer.IsClosed)).GroupBy(c => (c.OrderId, c.ProductId)))
        {
            var there = goods.GetValueOrDefault(product.Key);
            var need = OrderRules.Takeable(wanted.GetValueOrDefault(product.Key), there.Delivered, there.Held, bound[product.First().TransferId].IsCancelled);
            var sent = product.Where(c => bound[c.TransferId].IsOnTheWay).Sum(c => c.Quantity);
            var over = Math.Max(0m, sent - need);
            var asked = Math.Max(0m, product.Sum(c => c.Quantity) - need) - over;
            if (over + asked > 0)
            {
                var key = (product.Key.ProductId, bound[product.First().TransferId].TargetBranchId);
                var others = unwanted.GetValueOrDefault(key);
                unwanted[key] = (others.OnTheWay + over, others.Requested + asked);
            }
        }

        return unwanted;
    }

    /// <summary>
    /// Boşta (K4): Satılabilir of the sending location less what other transfers being prepared there still have to pick. What
    /// was picked for them has left Satılabilir already, and so has all that a transfer bound to an order asks for: it is
    /// allocated (T2-08, K8). The location's own min is not kept back.
    /// </summary>
    private async Task<Dictionary<Guid, decimal>> FreeAsync(Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var held = await stock.LevelsAsync(productIds, [branchId], cancellationToken);
        if (held.Count == 0)
        {
            return [];
        }

        IQueryable<Transfer> preparing = db.Transfers.Where(t => t.SourceBranchId == branchId && t.Status == TransferStatus.Preparing && t.OrderId == null);
        IQueryable<TransferLine> lines = db.TransferLines;
        var goods = db.StockQuants.Where(q => q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0 && q.BinKind == BinKind.Outgoing);
        var open = await (
            from l in lines
            join t in preparing on l.TransferId equals t.Id
            select new
            {
                l.ProductId,
                l.Quantity,
                Picked = goods.Where(q => q.DocumentId == t.Id && q.ProductId == l.ProductId).Sum(q => q.Quantity),
            }).ToListAsync(cancellationToken);
        var unpicked = open.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => TransferRules.Unpicked(l.Quantity, l.Picked)));
        return held.ToDictionary(
            p => p.Key, p => Math.Max(0m, p.Value.Branches.Sum(b => b.Available) - unpicked.GetValueOrDefault(p.Key)));
    }
}
