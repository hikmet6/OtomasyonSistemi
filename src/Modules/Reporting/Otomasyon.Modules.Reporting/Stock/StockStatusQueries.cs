using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.Modules.Reporting.Stock;

/// <summary>
/// Stok Durumu and Raf İçeriği (issue 15), read from <c>reporting.StockBalances</c> (the balances above zero) at the
/// locations the user may see (K1). The Liste sums a card's balances at a location into the stock screens' columns
/// (K6); the Ayrıntılı Liste and Raf İçeriği show the balances themselves. Each read pages the keys first and reads the
/// page's details after (K8). Totals are exact. The purchase cost is the Ayrıntılı Liste's only, for
/// <c>Inventory.Cost.View</c> (K2).
/// </summary>
internal sealed class StockStatusQueries(ReportingDbContext db, ReportAccess access, IImportPermissions permissions)
{
    public const string BranchRequiredMessage = "Raf İçeriği için bir lokasyon seçin.";

    private const string DefaultCurrency = "TRY";

    private static readonly BinKind[] DocumentAreas = [BinKind.Reserved, BinKind.Outgoing, BinKind.InTransit];

    /// <summary>Liste: one row per card and location, by internal code and then location code.</summary>
    public Task<StockStatusList> StatusAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = StockFilter.Read(query);
        var (skip, take) = query.Page();
        return StatusAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the Liste; the Excel file reads its pages without the total.</summary>
    public async Task<StockStatusList> StatusAsync(StockFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return new StockStatusList([], 0);
        }

        var groups = Groups(filter, scope);
        var total = counted ? await groups.CountAsync(cancellationToken) : 0;
        var page = await groups
            .OrderBy(g => g.InternalCode)
            .ThenBy(g => g.ProductId)
            .ThenBy(await BranchRankAsync<StatusGroup>(g => g.BranchId, cancellationToken))
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);
        if (page.Count == 0)
        {
            return new StockStatusList([], total);
        }

        var productIds = page.Select(p => p.ProductId).Distinct().ToList();
        var branchIds = page.Select(p => p.BranchId).Distinct().ToList();
        var cards = await CardsAsync(productIds, cancellationToken);
        var shares = (await db.StockBalances
            .Where(b => productIds.Contains(b.ProductId) && branchIds.Contains(b.BranchId) && (b.BinKind == BinKind.Shelf || b.BinKind == BinKind.Incoming))
            .GroupBy(b => new { b.ProductId, b.BranchId, b.ConditionId, b.ConditionName, b.ConditionPriority, b.ConditionUnspecified })
            .Select(g => new { g.Key.ProductId, g.Key.BranchId, g.Key.ConditionId, g.Key.ConditionName, g.Key.ConditionPriority, g.Key.ConditionUnspecified, Quantity = g.Sum(b => b.Quantity) })
            .ToListAsync(cancellationToken))
            .ToLookup(s => (s.ProductId, s.BranchId));
        // With a filter on the balances the row's sums are not the location's, so what is free of them cannot be told (T2-03, K8).
        var whole = !NarrowsBalances(filter);
        var allocations = !whole ? [] : (await db.Allocations
            .Where(a => productIds.Contains(a.ProductId) && branchIds.Contains(a.BranchId))
            .ToListAsync(cancellationToken))
            .ToDictionary(a => (a.ProductId, a.BranchId), a => a.Quantity);
        var codes = await access.CodesAsync(cancellationToken);

        return new StockStatusList([.. page.Select(g =>
        {
            var card = cards.GetValueOrDefault(g.ProductId);
            var allocated = allocations.GetValueOrDefault((g.ProductId, g.BranchId));
            return new StockStatusRow(
                g.ProductId,
                g.InternalCode ?? string.Empty,
                card?.Designation ?? string.Empty,
                card?.BrandName,
                card?.CategoryName,
                card?.BaseUnitName ?? string.Empty,
                g.BranchId,
                codes.GetValueOrDefault(g.BranchId) ?? string.Empty,
                g.Shelf,
                g.Incoming,
                whole ? AvailableStock.Of(g.Shelf + g.Incoming, allocated) : null,
                g.Outgoing,
                g.Reserved,
                g.Damaged,
                g.InTransit,
                [.. shares[(g.ProductId, g.BranchId)]
                    .OrderBy(s => s.ConditionPriority).ThenBy(s => s.ConditionUnspecified == true).ThenBy(s => s.ConditionName, StringComparer.Ordinal)
                    .Select(s => new ReportConditionQuantity(s.ConditionId, s.ConditionName ?? string.Empty, s.Quantity))])
            {
                Allocated = whole ? allocated : null,
                InControl = g.InControl,
            };
        })], total);
    }

    /// <summary>Ayrıntılı Liste: one row per balance, by internal code, location, shelf order and receipt date.</summary>
    public Task<StockBalanceList> BalancesAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = StockFilter.Read(query);
        var (skip, take) = query.Page();
        return BalancesAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the Ayrıntılı Liste; the Excel file reads its pages without the total.</summary>
    public async Task<StockBalanceList> BalancesAsync(StockFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return new StockBalanceList([], 0);
        }

        var balances = Balances(filter, scope);
        var total = counted ? await balances.CountAsync(cancellationToken) : 0;
        var ids = await balances
            .OrderBy(b => b.InternalCode)
            .ThenBy(b => b.ProductId)
            .ThenBy(await BranchRankAsync<StockBalanceRecord>(b => b.BranchId, cancellationToken))
            .ThenBy(b => b.SortKey)
            .ThenBy(b => b.ReceiptDate)
            .ThenBy(b => b.QuantId)
            .Skip(skip)
            .Take(take)
            .Select(b => b.QuantId)
            .ToListAsync(cancellationToken);
        var records = await RecordsAsync(ids, cancellationToken);
        var codes = await access.CodesAsync(cancellationToken);
        var seesCost = await permissions.HasAsync(InventoryPermissions.CostView, cancellationToken);
        return new StockBalanceList([.. records.Select(b => new StockBalanceRow(
            b.ProductId,
            b.InternalCode ?? string.Empty,
            b.Designation ?? string.Empty,
            b.BaseUnitName ?? string.Empty,
            b.BranchId,
            codes.GetValueOrDefault(b.BranchId) ?? string.Empty,
            b.BinId,
            b.BinCode ?? string.Empty,
            (int)b.BinKind,
            MovementTexts.Bin(b.BinCode ?? string.Empty, b.BinKind, b.DocumentKind, b.DocumentId, b.DocumentCode),
            Condition(b),
            b.ReceiptDate,
            b.LotNo,
            (int)b.DocumentKind,
            b.DocumentId,
            MovementTexts.DocumentLabel(b.DocumentKind, b.DocumentId, b.DocumentCode),
            MovementTexts.DocumentLink(b.DocumentKind, b.DocumentId),
            b.Quantity)
        {
            BrandName = b.BrandName,
            BatchId = b.BatchId,
            UnitCost = seesCost && b.UnitCost is { } cost
                ? new ReportPrice(cost, string.IsNullOrEmpty(b.CostCurrency) ? DefaultCurrency : b.CostCurrency, b.CostRate)
                : null,
        })], total);
    }

    /// <summary>Raf İçeriği: the balances of one location's bins, the bins in shelf order; the location is required.</summary>
    public Task<BinContentsReportList> BinContentsAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = StockFilter.Read(query);
        var (skip, take) = query.Page();
        if (filter.BranchId is null)
        {
            throw ReportRefusedException.Invalid("branchId", BranchRequiredMessage);
        }

        return BinContentsAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>
    /// A page of Raf İçeriği. The screen always names a location; the Excel file without one reads every location the
    /// user may see, location by location.
    /// </summary>
    public async Task<BinContentsReportList> BinContentsAsync(StockFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return new BinContentsReportList([], 0);
        }

        var balances = Balances(filter, scope);
        var total = counted ? await balances.CountAsync(cancellationToken) : 0;
        var ids = await balances
            .OrderBy(await BranchRankAsync<StockBalanceRecord>(b => b.BranchId, cancellationToken))
            .ThenBy(b => b.SortKey)
            .ThenBy(b => b.BinId)
            .ThenBy(b => b.InternalCode)
            .ThenBy(b => b.ReceiptDate)
            .ThenBy(b => b.QuantId)
            .Skip(skip)
            .Take(take)
            .Select(b => b.QuantId)
            .ToListAsync(cancellationToken);
        var records = await RecordsAsync(ids, cancellationToken);
        var codes = await access.CodesAsync(cancellationToken);
        return new BinContentsReportList([.. records.Select(b => new BinContentsReportRow(
            b.BranchId,
            codes.GetValueOrDefault(b.BranchId) ?? string.Empty,
            b.BinId,
            b.BinCode ?? string.Empty,
            (int)b.BinKind,
            MovementTexts.Bin(b.BinCode ?? string.Empty, b.BinKind, b.DocumentKind, b.DocumentId, b.DocumentCode),
            b.ProductId,
            b.InternalCode ?? string.Empty,
            b.Designation ?? string.Empty,
            b.BaseUnitName ?? string.Empty,
            Condition(b),
            b.ReceiptDate,
            b.LotNo,
            (int)b.DocumentKind,
            b.DocumentId,
            MovementTexts.DocumentLabel(b.DocumentKind, b.DocumentId, b.DocumentCode),
            MovementTexts.DocumentLink(b.DocumentKind, b.DocumentId),
            b.Quantity)
        {
            BrandName = b.BrandName,
        })], total);
    }

    /// <summary>
    /// Whether the list has more than <paramref name="limit"/> rows: the Liste (<paramref name="grouped"/>) counts its card
    /// and location groups, the others their balances. Only a count, for the export's cap check (review 15, N-3).
    /// </summary>
    public async Task<bool> ExceedsAsync(StockFilter filter, bool grouped, int limit, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return false;
        }

        return grouped
            ? await Groups(filter, scope).Take(limit + 1).CountAsync(cancellationToken) > limit
            : await Balances(filter, scope).Take(limit + 1).CountAsync(cancellationToken) > limit;
    }

    /// <summary>
    /// The Liste's groups: one per card and location, with the area totals and Kontrolde (K12); only those with stock to
    /// sell when asked. The groups come from the balances and the pending receipts, so a card that only waits for its
    /// control is a row too; a filter only a balance has (bin, area, condition, receipt days, documents) leaves the
    /// pending receipts out.
    /// </summary>
    private IQueryable<StatusGroup> Groups(StockFilter filter, ReportScope scope)
    {
        var parts = Balances(filter, scope).Select(b => new StatusPart
        {
            ProductId = b.ProductId,
            BranchId = b.BranchId,
            InternalCode = b.InternalCode,
            Shelf = b.BinKind == BinKind.Shelf ? b.Quantity : 0m,
            Incoming = b.BinKind == BinKind.Incoming ? b.Quantity : 0m,
            Outgoing = b.BinKind == BinKind.Outgoing ? b.Quantity : 0m,
            Reserved = b.BinKind == BinKind.Reserved ? b.Quantity : 0m,
            Damaged = b.BinKind == BinKind.Damaged ? b.Quantity : 0m,
            InTransit = b.BinKind == BinKind.InTransit ? b.Quantity : 0m,
            InControl = 0m,
        });
        if (!NarrowsBalances(filter))
        {
            parts = parts.Concat(Pending(filter, scope).Select(p => new StatusPart
            {
                ProductId = p.ProductId,
                BranchId = p.BranchId,
                InternalCode = p.InternalCode,
                Shelf = 0m,
                Incoming = 0m,
                Outgoing = 0m,
                Reserved = 0m,
                Damaged = 0m,
                InTransit = 0m,
                InControl = p.Quantity,
            }));
        }

        var groups = parts
            .GroupBy(b => new { b.ProductId, b.BranchId, b.InternalCode })
            .Select(g => new StatusGroup
            {
                ProductId = g.Key.ProductId,
                BranchId = g.Key.BranchId,
                InternalCode = g.Key.InternalCode,
                Shelf = g.Sum(b => b.Shelf),
                Incoming = g.Sum(b => b.Incoming),
                Outgoing = g.Sum(b => b.Outgoing),
                Reserved = g.Sum(b => b.Reserved),
                Damaged = g.Sum(b => b.Damaged),
                InTransit = g.Sum(b => b.InTransit),
                InControl = g.Sum(b => b.InControl),
            });
        if (!filter.OnlyAvailable)
        {
            return groups;
        }

        // Satılabilir is a location's, not a shelf's (AvailableStock): a filter on the balances leaves the question the same.
        return NarrowsBalances(filter)
            ? groups.Where(g => (db.StockBalances
                    .Where(b => b.ProductId == g.ProductId && b.BranchId == g.BranchId && (b.BinKind == BinKind.Shelf || b.BinKind == BinKind.Incoming))
                    .Sum(b => (decimal?)b.Quantity) ?? 0m)
                > (db.Allocations.Where(a => a.ProductId == g.ProductId && a.BranchId == g.BranchId).Sum(a => (decimal?)a.Quantity) ?? 0m))
            : groups.Where(g => g.Shelf + g.Incoming
                > (db.Allocations.Where(a => a.ProductId == g.ProductId && a.BranchId == g.BranchId).Sum(a => (decimal?)a.Quantity) ?? 0m));
    }

    /// <summary>Whether a filter names something only a balance has, which a pending receipt cannot match.</summary>
    private static bool NarrowsBalances(StockFilter filter) =>
        filter.BinId is not null || filter.BinKind is not null || filter.Prefix is not null || filter.ConditionId is not null
        || filter.ReceiptFrom is not null || filter.ReceiptTo is not null || filter.Documentless;

    /// <summary>The pending receipts (K12) the card and location filters keep at the visible locations.</summary>
    private IQueryable<PendingReceiptRecord> Pending(StockFilter filter, ReportScope scope)
    {
        IQueryable<PendingReceiptRecord> query = db.PendingReceipts;
        if (!scope.All)
        {
            var visible = scope.Branches.ToList();
            query = query.Where(p => visible.Contains(p.BranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(p => p.BranchId == branchId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(p => p.ProductId == productId);
        }

        if (filter.Text is { } text)
        {
            var code = text.ToUpperInvariant();
            var normalized = ReportRules.NormalizeCode(text);
            query = normalized.Length == 0
                ? query.Where(p => p.InternalCode!.Contains(code))
                : query.Where(p => p.InternalCode!.Contains(code) || p.NormalizedDesignation!.Contains(normalized));
        }

        if (filter.BrandId is { } brandId)
        {
            query = query.Where(p => p.BrandId == brandId);
        }

        if (filter.CategoryId is { } categoryId)
        {
            query = query.Where(p => db.CategoryTree.Any(t => t.RootId == categoryId && t.DescendantId == p.CategoryId));
        }

        return query;
    }

    /// <summary>The balances the filters keep at the visible locations; the other stock reports (T2-11) start from them too.</summary>
    public IQueryable<StockBalanceRecord> Balances(StockFilter filter, ReportScope scope)
    {
        IQueryable<StockBalanceRecord> query = db.StockBalances;
        if (!scope.All)
        {
            var visible = scope.Branches.ToList();
            query = query.Where(b => visible.Contains(b.BranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(b => b.BranchId == branchId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(b => b.ProductId == productId);
        }

        if (filter.Text is { } text)
        {
            var code = text.ToUpperInvariant();
            var normalized = ReportRules.NormalizeCode(text);
            query = normalized.Length == 0
                ? query.Where(b => b.InternalCode!.Contains(code))
                : query.Where(b => b.InternalCode!.Contains(code) || b.NormalizedDesignation!.Contains(normalized));
        }

        if (filter.BrandId is { } brandId)
        {
            query = query.Where(b => b.BrandId == brandId);
        }

        if (filter.CategoryId is { } categoryId)
        {
            query = query.Where(b => db.CategoryTree.Any(t => t.RootId == categoryId && t.DescendantId == b.CategoryId));
        }

        if (filter.BinId is { } binId)
        {
            query = query.Where(b => b.BinId == binId);
        }

        if (filter.BinKind is { } binKind)
        {
            query = query.Where(b => b.BinKind == binKind);
        }

        if (filter.Prefix is { } prefix)
        {
            // Raf İçeriği's shelf letter, the Bins screen's rule: A matches A01 and A-01, not AB01.
            query = query.Where(b => b.BinKind == BinKind.Shelf && (b.BinCode == prefix || EF.Functions.Like(b.BinCode!, prefix + "[^A-Z]%")));
        }

        if (filter.ConditionId is { } conditionId)
        {
            query = query.Where(b => b.ConditionId == conditionId);
        }

        if (filter.ReceiptFrom is { } receiptFrom)
        {
            query = query.Where(b => b.ReceiptDate >= receiptFrom);
        }

        if (filter.ReceiptTo is { } receiptTo)
        {
            query = query.Where(b => b.ReceiptDate <= receiptTo);
        }

        if (filter.Documentless)
        {
            var areas = DocumentAreas;
            query = query.Where(b => b.DocumentKind == DocumentKind.None && areas.Contains(b.BinKind));
        }

        return query;
    }

    /// <summary>The page's balances, in the order of <paramref name="ids"/>.</summary>
    private async Task<List<StockBalanceRecord>> RecordsAsync(List<Guid> ids, CancellationToken cancellationToken)
    {
        if (ids.Count == 0)
        {
            return [];
        }

        var records = await db.StockBalances.Where(b => ids.Contains(b.QuantId)).ToDictionaryAsync(b => b.QuantId, cancellationToken);
        return [.. ids.Where(records.ContainsKey).Select(id => records[id])];
    }

    /// <summary>
    /// The page's cards as the views name them (code, designation, brand, category, unit): from the balances, and for a
    /// card that only waits for its control, from the pending receipts.
    /// </summary>
    private async Task<Dictionary<Guid, Card>> CardsAsync(List<Guid> productIds, CancellationToken cancellationToken)
    {
        var cards = (await db.StockBalances
            .Where(b => productIds.Contains(b.ProductId))
            .Select(b => new { b.ProductId, b.Designation, b.BrandName, b.CategoryName, b.BaseUnitName })
            .Distinct()
            .ToListAsync(cancellationToken))
            .Select(c => new Card(c.ProductId, c.Designation, c.BrandName, c.CategoryName, c.BaseUnitName))
            .DistinctBy(c => c.ProductId)
            .ToDictionary(c => c.ProductId);
        var missing = productIds.Where(id => !cards.ContainsKey(id)).ToList();
        if (missing.Count > 0)
        {
            foreach (var c in await db.PendingReceipts
                .Where(p => missing.Contains(p.ProductId))
                .Select(p => new { p.ProductId, p.Designation, p.BrandName, p.CategoryName, p.BaseUnitName })
                .Distinct()
                .ToListAsync(cancellationToken))
            {
                cards.TryAdd(c.ProductId, new Card(c.ProductId, c.Designation, c.BrandName, c.CategoryName, c.BaseUnitName));
            }
        }

        return cards;
    }

    /// <summary>
    /// A location's place in location-code order, as an expression the database evaluates (the codes live in another
    /// module, so the order is handed over as a CASE over the few location ids).
    /// </summary>
    private async Task<Expression<Func<T, int>>> BranchRankAsync<T>(Expression<Func<T, Guid>> branch, CancellationToken cancellationToken)
    {
        var ordered = (await access.BranchesAsync(cancellationToken)).Select(b => b.Id).ToList();
        Expression body = Expression.Constant(ordered.Count);
        for (var i = ordered.Count - 1; i >= 0; i--)
        {
            body = Expression.Condition(Expression.Equal(branch.Body, Expression.Constant(ordered[i])), Expression.Constant(i), body);
        }

        return Expression.Lambda<Func<T, int>>(body, branch.Parameters);
    }

    /// <summary>
    /// The Muhafaza column names the condition, "Belirtilmemiş" for an untracked card too, as the Liste chips and Raf Sorgula
    /// do; only the "nereden nereye" text leaves it out (K3, <see cref="MovementTexts.Place"/>).
    /// </summary>
    private static string? Condition(StockBalanceRecord balance) => balance.ConditionName;

    private sealed record Card(Guid ProductId, string? Designation, string? BrandName, string? CategoryName, string? BaseUnitName);

    private sealed class StatusGroup
    {
        public Guid ProductId { get; init; }

        public Guid BranchId { get; init; }

        public string? InternalCode { get; init; }

        public decimal Shelf { get; init; }

        public decimal Incoming { get; init; }

        public decimal Outgoing { get; init; }

        public decimal Reserved { get; init; }

        public decimal Damaged { get; init; }

        public decimal InTransit { get; init; }

        public decimal InControl { get; init; }
    }

    /// <summary>One balance or one pending receipt, as its share of a Liste group.</summary>
    private sealed class StatusPart
    {
        public Guid ProductId { get; init; }

        public Guid BranchId { get; init; }

        public string? InternalCode { get; init; }

        public decimal Shelf { get; init; }

        public decimal Incoming { get; init; }

        public decimal Outgoing { get; init; }

        public decimal Reserved { get; init; }

        public decimal Damaged { get; init; }

        public decimal InTransit { get; init; }

        public decimal InControl { get; init; }
    }
}
