using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Reporting.Idle;

/// <summary>The filters of Hareketsiz Stok: which stock (location, brand, category, text), and for how many days nobody asked for it.</summary>
internal sealed record IdleFilter(StockFilter Stock, int Days)
{
    public const int DefaultDays = 180;

    public const int MaxDays = 3650;

    public const string DaysMessage = "Gün sayısı 1 ile 3650 arasında olmalı.";

    public static IdleFilter Read(ReportQuery query) => new(StockFilter.ReadCards(query), query.Integer("days", 1, MaxDays, DaysMessage) ?? DefaultDays);
}

/// <summary>An idle card: how much of it the filters keep, and when the oldest of it was received.</summary>
internal sealed record IdleCard(Guid ProductId, string InternalCode, decimal Quantity, DateOnly OldestReceipt);

/// <summary>
/// Hareketsiz Stok (T2-11): the cards whose oldest goods to sell came at least so many days ago and that had no Satış, Teslim
/// or İç kullanım since the start of the Istanbul day that many days back; one that was undone does not count. The location
/// filter narrows the stock only: the demand is that of every location the user may see, so a depot's card that sells in the
/// shop is not idle. What an unseen location sold is not read. One answer is read in one snapshot. No price, no cost.
/// </summary>
internal sealed class IdleStockQueries(
    ReportingDbContext db, SnapshotReads<ReportingDbContext> snapshot, ReportAccess access, ReportDay day, StockStatusQueries stock)
{
    /// <summary>A page of the list, the goods received longest ago first.</summary>
    public async Task<IdleStockList> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = IdleFilter.Read(query);
        var (skip, take) = query.Page();
        var scope = await access.ScopeAsync(filter.Stock.BranchId, cancellationToken);
        if (scope.None)
        {
            return new IdleStockList([], 0, null, scope.All);
        }

        return await snapshot.ReadAsync(async () =>
        {
            var cards = await CardsAsync(filter, cancellationToken);
            var since = await RecordedSinceAsync(scope, cancellationToken);
            return new IdleStockList(await RowsAsync(filter, [.. cards.Skip(skip).Take(take)], cancellationToken), cards.Count, since, scope.All);
        }, cancellationToken);
    }

    /// <summary>
    /// Every idle card in the report's order. Finding them is one look at all the stock and all the demand, for a page as for
    /// the whole list, so it is done once: the total is this list's length, and the Excel file takes its pages from it.
    /// </summary>
    public async Task<IReadOnlyList<IdleCard>> CardsAsync(IdleFilter filter, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.Stock.BranchId, cancellationToken);
        if (scope.None)
        {
            return [];
        }

        var cutoff = day.Today.AddDays(-filter.Days);
        var start = IstanbulTime.StartOf(cutoff);
        var recent = Demand(scope).Where(l => l.CreatedAt >= start);
        return await Goods(filter, scope)
            .GroupBy(b => new { b.ProductId, b.InternalCode })
            .Select(g => new { g.Key.ProductId, g.Key.InternalCode, Quantity = g.Sum(b => b.Quantity), OldestReceipt = g.Min(b => b.ReceiptDate) })
            .Where(g => g.OldestReceipt <= cutoff && !recent.Any(l => l.ProductId == g.ProductId))
            .OrderBy(g => g.OldestReceipt)
            .ThenBy(g => g.InternalCode)
            .ThenBy(g => g.ProductId)
            .Select(g => new IdleCard(g.ProductId, g.InternalCode ?? string.Empty, g.Quantity, g.OldestReceipt!.Value))
            .ToListAsync(cancellationToken);
    }

    /// <summary>The rows of these cards (a page of them): the names, where the goods are and when somebody last needed them.</summary>
    public async Task<IReadOnlyList<IdleStockRow>> RowsAsync(IdleFilter filter, IReadOnlyList<IdleCard> cards, CancellationToken cancellationToken)
    {
        if (cards.Count == 0)
        {
            return [];
        }

        var scope = await access.ScopeAsync(filter.Stock.BranchId, cancellationToken);
        var codes = await access.CodesAsync(cancellationToken);
        var ids = cards.Select(c => c.ProductId).ToList();
        var shares = (await Goods(filter, scope)
            .Where(b => ids.Contains(b.ProductId))
            .GroupBy(b => new { b.ProductId, b.BranchId, b.Designation, b.BrandName, b.ProductIsActive, b.BaseUnitName })
            .Select(g => new { g.Key, Quantity = g.Sum(b => b.Quantity) })
            .ToListAsync(cancellationToken))
            .ToLookup(s => s.Key.ProductId);
        var lastDemand = await Demand(scope)
            .Where(l => ids.Contains(l.ProductId))
            .GroupBy(l => l.ProductId)
            .Select(g => new { ProductId = g.Key, At = g.Max(l => l.CreatedAt) })
            .ToDictionaryAsync(g => g.ProductId, g => g.At, cancellationToken);

        return [.. cards.Select(c =>
        {
            var card = shares[c.ProductId].First().Key;
            DateTimeOffset? last = lastDemand.TryGetValue(c.ProductId, out var at) ? at : null;
            return new IdleStockRow(
                c.ProductId,
                c.InternalCode,
                card.Designation ?? string.Empty,
                card.BrandName,
                card.ProductIsActive ?? true,
                card.BaseUnitName ?? string.Empty,
                c.Quantity,
                [.. shares[c.ProductId]
                    .Select(s => new IdleStockBranch(codes.GetValueOrDefault(s.Key.BranchId) ?? string.Empty, s.Quantity))
                    .OrderBy(b => b.BranchCode, StringComparer.Ordinal)],
                c.OldestReceipt,
                last,
                day.Since(last is { } moment ? IstanbulTime.DayOf(moment) : c.OldestReceipt));
        })];
    }

    /// <summary>The goods to sell the filters keep: on the shelves and in Gelenler, allocated ones too.</summary>
    private IQueryable<StockBalanceRecord> Goods(IdleFilter filter, ReportScope scope) =>
        stock.Balances(filter.Stock, scope).Where(b => b.BinKind == BinKind.Shelf || b.BinKind == BinKind.Incoming);

    /// <summary>The ledger lines that say somebody needed the goods, at every location the user may see: not the filter's one.</summary>
    private IQueryable<MovementLineRecord> Demand(ReportScope scope)
    {
        var lines = db.MovementLines.Where(l =>
            (l.Kind == MovementKind.Sale || l.Kind == MovementKind.Deliver || l.Kind == MovementKind.InternalUse) && l.ReversedByMovementId == null);
        if (!scope.All)
        {
            var visible = scope.Nullable;
            lines = lines.Where(l => visible.Contains(l.BranchId));
        }

        return lines;
    }

    /// <summary>The day the records of the visible locations begin; a location that began with a transfer begins with its arrival.</summary>
    private async Task<DateOnly?> RecordedSinceAsync(ReportScope scope, CancellationToken cancellationToken)
    {
        IQueryable<MovementRecord> movements = db.Movements;
        if (!scope.All)
        {
            var visible = scope.Nullable;
            movements = movements.Where(m => visible.Contains(m.BranchId) || visible.Contains(m.ToBranchId));
        }

        return await movements.MinAsync(m => (DateTimeOffset?)m.CreatedAt, cancellationToken) is { } first ? IstanbulTime.DayOf(first) : null;
    }
}
