using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Stock;

namespace Otomasyon.Modules.Reporting.Packaging;

/// <summary>The filters of Açık / Eski Muhafazalı: which stock (location, condition, brand, category, text), and at least how many days since its receipt.</summary>
internal sealed record PackagingFilter(StockFilter Stock, int MinDays)
{
    public const int MaxDays = 3650;

    public const string DaysMessage = "Gün sayısı 0 ile 3650 arasında olmalı.";

    public static PackagingFilter Read(ReportQuery query) =>
        new(StockFilter.ReadCards(query) with { ConditionId = query.Id("conditionId") }, query.Integer("minDays", 0, MaxDays, DaysMessage) ?? 0);
}

/// <summary>
/// Açık / Eski Muhafazalı (T2-11): the balances on the shelves and in Gelenler whose storage condition is neither the default
/// nor "Belirtilmemiş", the oldest receipt first. A condition that is not in use any more stays in while goods have it. The
/// age is that of the batch: the day a packaging was opened is not recorded.
/// </summary>
internal sealed class OpenPackagingQueries(
    ReportingDbContext db, SnapshotReads<ReportingDbContext> snapshot, ReportAccess access, ReportDay day, StockStatusQueries stock)
{
    public Task<OpenPackagingList> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = PackagingFilter.Read(query);
        var (skip, take) = query.Page();
        return ListAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the list; the Excel file reads its pages without the total.</summary>
    public async Task<OpenPackagingList> ListAsync(PackagingFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.Stock.BranchId, cancellationToken);
        if (scope.None)
        {
            return new OpenPackagingList([], 0);
        }

        var codes = await access.CodesAsync(cancellationToken);
        var rank = await access.BranchRankAsync<StockBalanceRecord>(b => b.BranchId, cancellationToken);
        return await snapshot.ReadAsync(async () =>
        {
            var balances = Balances(filter, scope);
            var total = counted ? await balances.CountAsync(cancellationToken) : 0;
            var page = await balances
                .OrderBy(b => b.ReceiptDate)
                .ThenBy(b => b.InternalCode)
                .ThenBy(rank)
                .ThenBy(b => b.SortKey)
                .ThenBy(b => b.QuantId)
                .Skip(skip)
                .Take(take)
                .Select(b => new
                {
                    b.ProductId, b.InternalCode, b.Designation, b.BrandName, b.ProductIsActive, b.BaseUnitName, b.BranchId, b.BinCode, b.BinKind,
                    b.ConditionName, b.ReceiptDate, b.LotNo, b.Quantity,
                })
                .ToListAsync(cancellationToken);
            return new OpenPackagingList([.. page.Select(b =>
            {
                var received = b.ReceiptDate!.Value;
                return new OpenPackagingRow(
                    b.ProductId,
                    b.InternalCode ?? string.Empty,
                    b.Designation ?? string.Empty,
                    b.BrandName,
                    b.ProductIsActive ?? true,
                    codes.GetValueOrDefault(b.BranchId) ?? string.Empty,
                    MovementTexts.Bin(b.BinCode ?? string.Empty, b.BinKind),
                    b.ConditionName ?? string.Empty,
                    received,
                    day.Since(received),
                    b.LotNo,
                    b.Quantity,
                    b.BaseUnitName ?? string.Empty);
            })], total);
        }, cancellationToken);
    }

    /// <summary>Whether the list has more than <paramref name="limit"/> rows, for the export's cap check.</summary>
    public async Task<bool> ExceedsAsync(PackagingFilter filter, int limit, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.Stock.BranchId, cancellationToken);
        return !scope.None && await Balances(filter, scope).Take(limit + 1).CountAsync(cancellationToken) > limit;
    }

    private IQueryable<StockBalanceRecord> Balances(PackagingFilter filter, ReportScope scope)
    {
        // A batch always has its receipt date; the view's column may be null only because it joins the batch loosely.
        var balances = stock.Balances(filter.Stock, scope)
            .Where(b => (b.BinKind == BinKind.Shelf || b.BinKind == BinKind.Incoming) && b.ReceiptDate != null)
            .Where(b => db.Conditions.Any(c => c.Id == b.ConditionId && !c.IsDefault && !c.IsUnspecified));
        if (filter.MinDays == 0)
        {
            return balances;
        }

        var latest = day.Today.AddDays(-filter.MinDays);
        return balances.Where(b => b.ReceiptDate <= latest);
    }
}
