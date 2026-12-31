using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.Modules.Inventory.Receiving;

internal sealed partial class ReceiptService
{
    private static readonly string[] DiscrepancyStates = ["open", "decided", "all"];

    /// <summary>Mal Kabul, Ayrıntılı Liste (K16): the lines of the receipts the list's filters keep, latest receipt first.</summary>
    public async Task<(ReceiptLineList? Value, OperationProblem? Problem)> LinesAsync(
        Guid? branchId, string? state, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, string? q, int? skip, int? take,
        CancellationToken cancellationToken)
    {
        if (FormRules.CheckPage(skip, take, MaxTake) is { } paging)
        {
            return (null, paging);
        }

        var (receipts, problem) = await FilterAsync(branchId, state, supplierId, from, to, productId, q, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var lines = db.GoodsReceiptLines.AsNoTracking()
            .Join(receipts!, l => l.ReceiptId, r => r.Id, (l, r) => new { Line = l, Receipt = r })
            .Where(x => productId == null || x.Line.ProductId == productId);
        var total = await lines.CountAsync(cancellationToken);
        var page = await lines
            .OrderByDescending(x => x.Receipt.CreatedAt)
            .ThenBy(x => x.Receipt.Code)
            .ThenBy(x => x.Line.LineNo)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .Select(x => new
            {
                x.Line,
                x.Receipt,
                Open = db.GoodsReceiptDiscrepancies.Any(d => d.ReceiptId == x.Receipt.Id && d.Status == DiscrepancyStatus.Open),
                Returning = db.GoodsReceiptDiscrepancies.Any(d => d.ReceiptId == x.Receipt.Id && d.Status == DiscrepancyStatus.ReturnPending),
            })
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. page.Select(p => p.Line.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var suppliers = await parties.FindManyAsync([.. page.Select(p => p.Receipt.SupplierId).Distinct()], cancellationToken);
        return (new ReceiptLineList(
            [.. page.Select(p =>
            {
                var product = products.GetValueOrDefault(p.Line.ProductId);
                return new ReceiptLineRow(
                    p.Receipt.Id,
                    p.Receipt.Code,
                    p.Receipt.BranchId,
                    codes.GetValueOrDefault(p.Receipt.BranchId, string.Empty),
                    suppliers.TryGetValue(p.Receipt.SupplierId, out var party) ? party.Name : string.Empty,
                    p.Receipt.ExternalNo,
                    p.Receipt.ArrivalDate,
                    ReceiptTexts.State(p.Receipt.Status, p.Receipt.ClosedAt, p.Open, p.Returning),
                    p.Line.LineNo,
                    p.Line.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product is null ? null : units.GetValueOrDefault(product.BaseUnitId),
                    p.Line.ConditionId is { } condition ? conditions.GetValueOrDefault(condition) : null,
                    p.Line.LotNo,
                    p.Line.DocumentQuantity,
                    p.Line.CountedSound,
                    p.Line.CountedDamaged);
            })],
            total), null);
    }

    /// <summary>
    /// Uyuşmazlıklar (K16): the discrepancies of controlled receipts at the locations the caller may see, latest receipt
    /// first. <paramref name="state"/>: open (open or waiting to be returned, the default), decided, all. Filters: location,
    /// type, supplier, arrival days, product. Read from the Inventory tables (no report view, Çelişki 9).
    /// </summary>
    public async Task<(DiscrepancyList? Value, OperationProblem? Problem)> DiscrepanciesAsync(
        Guid? branchId, string? state, DiscrepancyType? type, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, int? skip, int? take,
        CancellationToken cancellationToken)
    {
        if (FormRules.CheckPage(skip, take, MaxTake) is { } paging)
        {
            return (null, paging);
        }

        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!DiscrepancyStates.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, decided ya da all olmalı."));
        }

        var (receipts, problem) = await FilterAsync(branchId, "all", supplierId, from, to, null, null, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var query = db.GoodsReceiptDiscrepancies.AsNoTracking()
            .Join(receipts!, d => d.ReceiptId, r => r.Id, (d, r) => new { Discrepancy = d, Receipt = r })
            .Join(db.GoodsReceiptLines, x => x.Discrepancy.LineId, l => l.Id, (x, l) => new { x.Discrepancy, x.Receipt, l.ProductId });
        query = wanted switch
        {
            "open" => query.Where(x => x.Discrepancy.Status == DiscrepancyStatus.Open || x.Discrepancy.Status == DiscrepancyStatus.ReturnPending),
            "decided" => query.Where(x => x.Discrepancy.Status == DiscrepancyStatus.Accepted || x.Discrepancy.Status == DiscrepancyStatus.Returned),
            _ => query,
        };
        if (type is { } kind)
        {
            query = query.Where(x => x.Discrepancy.Type == kind);
        }

        if (productId is { } product)
        {
            query = query.Where(x => x.ProductId == product);
        }

        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderByDescending(x => x.Receipt.CreatedAt)
            .ThenBy(x => x.Receipt.Code)
            .ThenBy(x => x.Discrepancy.Type)
            .ThenBy(x => x.Discrepancy.Id)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var products = await catalog.FindManyAsync([.. page.Select(p => p.ProductId).Distinct()], cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var suppliers = await parties.FindManyAsync([.. page.Select(p => p.Receipt.SupplierId).Distinct()], cancellationToken);
        var names = await users.FindManyAsync([.. page.Select(p => p.Discrepancy.DecidedBy).OfType<Guid>().Distinct()], cancellationToken);
        return (new DiscrepancyList(
            [.. page.Select(p =>
            {
                var card = products.GetValueOrDefault(p.ProductId);
                var d = p.Discrepancy;
                return new DiscrepancyRow(
                    d.Id,
                    p.Receipt.Id,
                    p.Receipt.Code,
                    p.Receipt.BranchId,
                    codes.GetValueOrDefault(p.Receipt.BranchId, string.Empty),
                    p.Receipt.SupplierId,
                    suppliers.TryGetValue(p.Receipt.SupplierId, out var party) ? party.Name : string.Empty,
                    p.Receipt.ArrivalDate,
                    p.ProductId,
                    card?.InternalCode ?? string.Empty,
                    card?.Designation ?? string.Empty,
                    d.Type,
                    ReceiptTexts.TypeName(d.Type),
                    d.Quantity,
                    d.Status,
                    ReceiptTexts.StatusName(d.Status),
                    d.DecidedAt,
                    d.DecidedBy is { } by && names.TryGetValue(by, out var person) ? person.FullName : null,
                    d.ReturnedAt,
                    d.Note);
            })],
            total), null);
    }

    /// <summary>What waits at the visible locations, or at one of them (K15): receipts to control, discrepancies to decide or return.</summary>
    public async Task<(ReceiptSummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var (receipts, problem) = await FilterAsync(branchId, "all", null, null, null, null, null, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var awaiting = await receipts!.CountAsync(r => r.Status == ReceiptStatus.AwaitingControl, cancellationToken);
        var open = await ToDecide(db, receipts!).CountAsync(cancellationToken);
        return (new ReceiptSummary(awaiting, open), null);
    }

    /// <summary>The discrepancies of the receipts somebody still has to decide on, or to give the goods back for.</summary>
    internal static IQueryable<GoodsReceiptDiscrepancy> ToDecide(InventoryDbContext db, IQueryable<GoodsReceipt> receipts) =>
        db.GoodsReceiptDiscrepancies.AsNoTracking()
            .Where(d => (d.Status == DiscrepancyStatus.Open || d.Status == DiscrepancyStatus.ReturnPending)
                && receipts.Any(r => r.Id == d.ReceiptId && r.Status == ReceiptStatus.Controlled));
}
