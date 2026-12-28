using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Costs;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Putaway;

namespace Otomasyon.Modules.Inventory.Receiving;

internal sealed partial class ReceiptService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    private static readonly string[] States = ["open", "awaiting", "discrepancy", "closed", "cancelled", "all"];

    /// <summary>
    /// A page of the receipts at the locations the caller may see, the latest first: open ones by default (waiting for their
    /// control or not closed yet). Filters: location, state, supplier, arrival days, a product on a line, the code or the
    /// supplier's document number.
    /// </summary>
    public async Task<(ReceiptList? Value, OperationProblem? Problem)> ListAsync(
        Guid? branchId, string? state, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, string? q, int? skip, int? take,
        CancellationToken cancellationToken)
    {
        if (CheckPage(skip, take) is { } paging)
        {
            return (null, paging);
        }

        var (query, problem) = await FilterAsync(branchId, state, supplierId, from, to, productId, q, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var total = await query!.CountAsync(cancellationToken);
        var page = await query!
            .OrderByDescending(r => r.CreatedAt)
            .ThenBy(r => r.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .Select(r => new
            {
                Receipt = r,
                Lines = db.GoodsReceiptLines.Count(l => l.ReceiptId == r.Id),
                Open = db.GoodsReceiptDiscrepancies.Count(d => d.ReceiptId == r.Id && d.Status == DiscrepancyStatus.Open),
                Returning = db.GoodsReceiptDiscrepancies.Count(d => d.ReceiptId == r.Id && d.Status == DiscrepancyStatus.ReturnPending),
            })
            .ToListAsync(cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var suppliers = await parties.FindManyAsync([.. page.Select(p => p.Receipt.SupplierId).Distinct()], cancellationToken);
        var shelving = await putaway.ShelvingStateAsync(
            [.. page.Select(p => new IncomingScope(p.Receipt.BranchId, new DocumentRef(DocumentKind.GoodsReceipt, p.Receipt.Id)))], cancellationToken);
        return (new ReceiptList(
            [.. page.Select(p => new ReceiptRow(
                p.Receipt.Id,
                p.Receipt.Code,
                p.Receipt.BranchId,
                codes.GetValueOrDefault(p.Receipt.BranchId, string.Empty),
                p.Receipt.SupplierId,
                suppliers.TryGetValue(p.Receipt.SupplierId, out var party) ? party.Name : string.Empty,
                p.Receipt.ExternalNo,
                p.Receipt.ArrivalDate,
                p.Receipt.Status,
                ReceiptTexts.State(p.Receipt.Status, p.Receipt.ClosedAt, p.Open > 0, p.Returning > 0),
                p.Lines,
                p.Open + p.Returning,
                p.Receipt.CreatedAt,
                p.Receipt.ClosedAt)
            {
                Shelving = shelving[new DocumentRef(DocumentKind.GoodsReceipt, p.Receipt.Id)],
            })],
            total), null);
    }

    /// <summary>The paging of a list: no negative skip, 1..<see cref="MaxTake"/> rows.</summary>
    private static OperationProblem? CheckPage(int? skip, int? take) =>
        skip < 0 ? OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz.")
        : take is < 1 or > MaxTake ? OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir.")
        : null;

    /// <summary>
    /// The receipts the list's filters keep at the locations the caller may see (403 for a location they may not): open
    /// ones by default (waiting for their control or not closed yet).
    /// </summary>
    private async Task<(IQueryable<GoodsReceipt>? Query, OperationProblem? Problem)> FilterAsync(
        Guid? branchId, string? state, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, string? q, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, awaiting, discrepancy, closed, cancelled ya da all olmalı."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(StatusCodes.Status403Forbidden, ReceiptRules.NoAccessMessage));
        }

        var query = db.GoodsReceipts.AsNoTracking().Where(r => visible.Contains(r.BranchId));
        if (branchId is { } branch)
        {
            query = query.Where(r => r.BranchId == branch);
        }

        if (supplierId is { } supplier)
        {
            query = query.Where(r => r.SupplierId == supplier);
        }

        if (from is { } first)
        {
            query = query.Where(r => r.ArrivalDate >= first);
        }

        if (to is { } last)
        {
            query = query.Where(r => r.ArrivalDate <= last);
        }

        if (productId is { } product)
        {
            query = query.Where(r => db.GoodsReceiptLines.Any(l => l.ReceiptId == r.Id && l.ProductId == product));
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var text = q.Trim().ToUpperInvariant();
            query = query.Where(r => r.Code.Contains(text) || (r.ExternalNo != null && r.ExternalNo.Contains(q.Trim())));
        }

        query = wanted switch
        {
            "open" => query.Where(r => r.Status == ReceiptStatus.AwaitingControl || (r.Status == ReceiptStatus.Controlled && r.ClosedAt == null)),
            "awaiting" => query.Where(r => r.Status == ReceiptStatus.AwaitingControl),
            "discrepancy" => query.Where(r => r.Status == ReceiptStatus.Controlled && r.ClosedAt == null),
            "closed" => query.Where(r => r.Status == ReceiptStatus.Controlled && r.ClosedAt != null),
            "cancelled" => query.Where(r => r.Status == ReceiptStatus.Cancelled),
            _ => query,
        };

        return (query, null);
    }

    /// <summary>A receipt at a location the caller may see (403), with its lines and discrepancies; the price only with the cost permission.</summary>
    public async Task<(ReceiptDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var (receipt, problem) = await VisibleAsync(id, cancellationToken);
        return problem is not null ? (null, problem) : (await DetailOfAsync(receipt!.Id, cancellationToken), null);
    }

    /// <summary>A receipt read again by id (it exists): cards, conditions, units, the supplier and the names in one call each.</summary>
    private async Task<ReceiptDetail> DetailOfAsync(Guid id, CancellationToken cancellationToken)
    {
        var receipt = await db.GoodsReceipts.AsNoTracking().SingleAsync(r => r.Id == id, cancellationToken);
        var lines = await db.GoodsReceiptLines.AsNoTracking().Where(l => l.ReceiptId == id).OrderBy(l => l.LineNo).ToListAsync(cancellationToken);
        var discrepancies = await db.GoodsReceiptDiscrepancies.AsNoTracking().Where(d => d.ReceiptId == id)
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var branch = await branches.FindAsync(receipt.BranchId, cancellationToken);
        var supplier = await parties.FindAsync(receipt.SupplierId, cancellationToken);
        var people = new[] { receipt.CreatedBy, receipt.ControlledBy, receipt.CancelledBy }
            .Concat(discrepancies.SelectMany(d => new[] { d.DecidedBy, d.ReturnedBy }))
            .OfType<Guid>().Distinct().ToList();
        var names = await users.FindManyAsync(people, cancellationToken);
        string? Name(Guid? by) => by is { } userId && names.TryGetValue(userId, out var found) ? found.FullName : null;

        var showsPrice = await operations.MayAsync(InventoryPermissions.CostView);
        var operate = await access.CanOperateAsync(receipt.BranchId, cancellationToken);
        var canPerform = operate && await operations.MayAsync(InventoryPermissions.ReceivingPerform);
        var canApprove = operate && await operations.MayAsync(InventoryPermissions.ReceivingApprove);
        var byLine = lines.ToDictionary(l => l.Id);
        var batches = receipt.Status == ReceiptStatus.AwaitingControl ? [] : await db.Batches.AsNoTracking()
            .Where(b => b.SourceDocumentKind == DocumentKind.GoodsReceipt && b.SourceDocumentId == id)
            .Select(b => new { b.Id, b.ProductId, b.LotNo, b.UnitCost, b.CostCurrency, b.CostRate })
            .ToListAsync(cancellationToken);

        // After the control the price lives on the batch (K10): the page shows the one that stands, corrections included.
        var costs = new Dictionary<Guid, BatchCostRules.Cost>();
        if (showsPrice && batches.Count > 0)
        {
            var batchIds = batches.Select(b => b.Id).ToList();
            var corrections = await db.BatchCostCorrections.AsNoTracking()
                .Where(c => batchIds.Contains(c.BatchId))
                .Select(c => new { c.BatchId, Cost = new BatchCostRules.Cost(c.UnitCost, c.Currency, c.Rate, c.Sequence) })
                .ToListAsync(cancellationToken);
            foreach (var batch in batches)
            {
                costs[batch.Id] = BatchCostRules.Current(
                    batch.UnitCost, batch.CostCurrency, batch.CostRate, [.. corrections.Where(c => c.BatchId == batch.Id).Select(c => c.Cost)]);
            }
        }

        var source = new DocumentRef(DocumentKind.GoodsReceipt, id);
        var controlMovement = await db.StockMovements.AsNoTracking()
            .Where(m => m.Kind == MovementKind.GoodsReceipt && m.DocumentKind == DocumentKind.GoodsReceipt && m.DocumentId == id)
            .Select(m => (Guid?)m.Id)
            .FirstOrDefaultAsync(cancellationToken);
        var shelving = await putaway.ShelvingStateAsync([new IncomingScope(receipt.BranchId, source)], cancellationToken);
        var waitingOrders = receipt.Status != ReceiptStatus.Cancelled && await operations.MayAsync(InventoryPermissions.ReservationsView)
            ? await WaitingOrdersAsync(receipt.BranchId, [.. lines.Select(l => l.ProductId).Distinct()], cancellationToken)
            : [];

        return new ReceiptDetail(
            receipt.Id,
            receipt.Code,
            receipt.BranchId,
            branch?.Code ?? string.Empty,
            receipt.SupplierId,
            supplier?.Name ?? string.Empty,
            receipt.ExternalNo,
            receipt.ArrivalDate,
            receipt.Note,
            receipt.Status,
            ReceiptTexts.State(
                receipt.Status,
                receipt.ClosedAt,
                discrepancies.Any(d => d.Status == DiscrepancyStatus.Open),
                discrepancies.Any(d => d.Status == DiscrepancyStatus.ReturnPending)),
            receipt.ControlledAt,
            Name(receipt.ControlledBy),
            receipt.ClosedAt,
            receipt.CancelledAt,
            Name(receipt.CancelledBy),
            receipt.CancelReason,
            receipt.CreatedAt,
            Name(receipt.CreatedBy),
            ReceiptRules.Version(receipt.RowVersion),
            canPerform,
            canApprove,
            showsPrice,
            [.. lines.Select(l =>
            {
                var product = products.GetValueOrDefault(l.ProductId);
                var batchId = batches.FirstOrDefault(b => b.ProductId == l.ProductId && b.LotNo == l.LotNo)?.Id;
                var current = batchId is { } batch && costs.TryGetValue(batch, out var cost) ? cost : null;
                return new ReceiptLineDetail(
                    l.Id,
                    l.LineNo,
                    l.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product is null ? null : units.GetValueOrDefault(product.BaseUnitId),
                    product?.BaseUnitAllowsFraction ?? false,
                    l.ConditionId,
                    l.ConditionId is { } condition ? conditions.GetValueOrDefault(condition) : null,
                    l.LotNo,
                    l.DocumentQuantity,
                    l.CountedSound,
                    l.CountedDamaged,
                    ReceiptRules.Version(l.RowVersion))
                {
                    UnitPrice = !showsPrice ? null : current is null ? l.UnitPrice : current.UnitCost,
                    Currency = !showsPrice ? null : current is null ? l.Currency : current.UnitCost is null ? null : current.Currency ?? CurrencyRules.Default,
                    Rate = !showsPrice ? null : current is null ? l.Rate : current.Rate,
                    BatchId = batchId,
                };
            })],
            [.. discrepancies
                .OrderBy(d => byLine.TryGetValue(d.LineId, out var line) ? line.LineNo : int.MaxValue)
                .ThenBy(d => d.Type)
                .Select(d =>
                {
                    var product = byLine.TryGetValue(d.LineId, out var line) ? products.GetValueOrDefault(line.ProductId) : null;
                    return new ReceiptDiscrepancyDetail(
                        d.Id,
                        d.LineId,
                        line?.ProductId ?? Guid.Empty,
                        product?.InternalCode ?? string.Empty,
                        product?.Designation ?? string.Empty,
                        d.Type,
                        d.Quantity,
                        d.Status,
                        d.DecidedAt,
                        Name(d.DecidedBy),
                        d.ReturnedAt,
                        Name(d.ReturnedBy),
                        d.Note,
                        d.MovementId,
                        ReceiptRules.Version(d.RowVersion));
                })])
        {
            ControlMovementId = controlMovement,
            Shelving = shelving[source],
            WaitingOrders = waitingOrders,
        };
    }

    /// <summary>The open orders at the location that wait for one of these products: the urgent first, then by delivery date.</summary>
    private async Task<IReadOnlyList<ReceiptWaitingOrder>> WaitingOrdersAsync(Guid branchId, IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken)
    {
        var waiting = (await OrderWaiting.ReadAsync(db, db.CustomerOrders.Where(o => o.BranchId == branchId), arrivedOnly: false, cancellationToken, productIds))
            .Select(w => w.OrderId).Distinct().ToList();
        return waiting.Count == 0 ? [] : await db.CustomerOrders.AsNoTracking()
            .Where(o => waiting.Contains(o.Id))
            .OrderBy(o => o.Priority == OrderPriority.Urgent ? 0 : 1).ThenBy(o => o.DeliveryDate ?? DateOnly.MaxValue).ThenBy(o => o.Code)
            .Select(o => new ReceiptWaitingOrder(o.Id, o.Code, o.Priority))
            .ToListAsync(cancellationToken);
    }
}
