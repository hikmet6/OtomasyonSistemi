using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.Modules.Reporting.Sales;

/// <summary>What one customer bought of one card; the money is null for a reader who may not see it.</summary>
internal sealed record SalePair(
    Guid? PartyId, string? PartyCode, string PartyName, bool PartyIsActive,
    Guid ProductId, string InternalCode, string Designation, string? BrandName, bool ProductIsActive,
    Guid BaseUnitId, string BaseUnit, decimal Quantity, int SaleCount, DateTimeOffset LastSaleAt,
    SaleMoney? Money, int? UnpricedLines);

/// <summary>What was sold of one card, in an equivalence group's row.</summary>
internal sealed record SaleGroupCard(
    Guid ProductId, string InternalCode, string Designation, string? BrandName, bool IsActive, decimal Quantity, int SaleCount, SaleMoney? Money, int? UnpricedLines);

/// <summary>The sales of a bucket's cards kept in one base unit, the most sold card first.</summary>
internal sealed record SaleGroup(
    EquivalenceBucket Bucket, string Label, Guid BaseUnitId, string BaseUnit, decimal Quantity, IReadOnlyList<SaleGroupCard> Cards, SaleMoney? Money, int? UnpricedLines);

/// <summary>How much of a card was sold, in its base unit (T2-12 reads its demand from this).</summary>
internal sealed record ProductDemand(Guid ProductId, Guid BaseUnitId, string BaseUnit, decimal Quantity);

/// <summary>
/// The sales reports of T2-11, read from <c>reporting.SaleLines</c> (Satış and Teslim; a sale that was undone is in no
/// period) at the locations the user may see (K1). Counts and sums are two queries read in one snapshot, so they agree. The
/// database groups; customer names are another module's and the buckets are the catalog's rule, so ordering, bucketing and
/// paging happen here, over one row per pair or card. The amounts are read only for the holder of
/// <c>Inventory.Price.View</c> (K2): nobody else's answer has them in it at all.
/// </summary>
internal sealed class SaleQueries(
    ReportingDbContext db,
    SnapshotReads<ReportingDbContext> snapshot,
    ReportAccess access,
    IPartyDirectory parties,
    IProductCatalog catalog,
    IImportPermissions permissions)
{
    /// <summary>The row of the sales without a customer; the screens refuse such a sale, the ledger does not.</summary>
    public const string NoCustomerName = "Müşterisiz";

    /// <summary>A customer id the Parties module does not know; there is no way to delete one, so this is never expected.</summary>
    public const string UnknownCustomerName = "Bilinmeyen müşteri";

    /// <summary>Up to this many cards are named in a query; for more, every sale of the period is read.</summary>
    private const int MaxNamedCards = 1000;

    private static readonly StringComparer Names = StringComparer.Create(CultureInfo.GetCultureInfo("tr-TR"), ignoreCase: true);

    /// <summary>Müşteri × Ürün, or Ürün × Müşteri when <paramref name="byProduct"/>: a page of the pairs.</summary>
    public async Task<SaleList> PairsAsync(ReportQuery query, bool byProduct, CancellationToken cancellationToken)
    {
        var filter = SaleFilter.Read(query);
        var (skip, take) = query.Page();
        var pairs = await PairsAsync(filter, byProduct, cancellationToken);
        var totals = Totals(
            pairs.Select(p => (p.BaseUnitId, p.BaseUnit, p.Quantity, p.Money, p.UnpricedLines)), await SeesPriceAsync(cancellationToken));
        return new SaleList([.. pairs.Skip(skip).Take(take).Select(Row)], pairs.Count, totals);

        static SaleRow Row(SalePair p) => new(
            p.PartyId, p.PartyCode, p.PartyName, p.PartyIsActive, p.ProductId, p.InternalCode, p.Designation, p.BrandName, p.ProductIsActive,
            p.BaseUnit, p.Quantity, p.SaleCount, p.LastSaleAt)
        {
            Amounts = p.Money?.Amounts(),
            UnpricedLines = p.UnpricedLines,
        };
    }

    /// <summary>
    /// Every pair in the report's order. Müşteri × Ürün: customer name (Turkish, ignoring case), then the most first; Ürün ×
    /// Müşteri: internal code, then the most first. Ids settle what is still equal, so pages never overlap.
    /// </summary>
    public async Task<IReadOnlyList<SalePair>> PairsAsync(SaleFilter filter, bool byProduct, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return [];
        }

        var lines = Lines(filter, scope);
        if (filter.CategoryId is { } categoryId)
        {
            lines = lines.Where(l => db.CategoryTree.Any(t => t.RootId == categoryId && t.DescendantId == l.CategoryId));
        }

        var seesPrice = await SeesPriceAsync(cancellationToken);
        var (sold, sums) = await snapshot.ReadAsync(async () =>
        {
            var counted = await lines
                .GroupBy(l => new { l.PartyId, l.ProductId, l.InternalCode, l.Designation, l.BrandName, l.ProductIsActive, l.BaseUnitId, l.BaseUnitName })
                .Select(g => new
                {
                    g.Key,
                    Quantity = g.Sum(l => l.Quantity),
                    Sales = g.Select(l => l.MovementId).Distinct().Count(),
                    Last = g.Max(l => l.CreatedAt),
                })
                .ToListAsync(cancellationToken);
            var priced = !seesPrice ? [] : await lines
                .GroupBy(l => new { l.PartyId, l.ProductId, l.Currency })
                .Select(g => new
                {
                    g.Key.PartyId,
                    g.Key.ProductId,
                    g.Key.Currency,
                    Amount = g.Sum(l => l.Amount),
                    Movements = g.Select(l => l.MovementId).Distinct().Count(),
                })
                .ToListAsync(cancellationToken);
            return (counted, priced.ToLookup(p => (p.PartyId, p.ProductId), p => new Sum(p.Currency, p.Amount, p.Movements)));
        }, cancellationToken);

        var customers = await parties.FindManyAsync([.. sold.Where(s => s.Key.PartyId is not null).Select(s => s.Key.PartyId!.Value).Distinct()], cancellationToken);
        var named = sold.Select(s => s.Key.PartyId).Distinct()
            .Select(id => (Id: id, Card: id is { } key ? customers.GetValueOrDefault(key) : null))
            .Select(c => (c.Id, c.Card?.Code, Name: c.Card?.Name ?? (c.Id is null ? NoCustomerName : UnknownCustomerName), IsActive: c.Card?.IsActive ?? true))
            .OrderBy(c => c.Name, Names).ThenBy(c => c.Id)
            // Names are compared once per customer, not once per pair.
            .Select((c, rank) => (c.Id, c.Code, c.Name, c.IsActive, Rank: rank))
            .ToLookup(c => c.Id);
        var pairs = sold.Select(s =>
        {
            var (id, code, name, isActive, rank) = named[s.Key.PartyId].Single();
            var (money, unpriced) = Money(sums[(s.Key.PartyId, s.Key.ProductId)], seesPrice);
            return (Rank: rank, Pair: new SalePair(
                id, code, name, isActive,
                s.Key.ProductId, s.Key.InternalCode, s.Key.Designation, s.Key.BrandName, s.Key.ProductIsActive,
                s.Key.BaseUnitId, s.Key.BaseUnitName ?? string.Empty, s.Quantity, s.Sales, s.Last, money, unpriced));
        });
        var ordered = byProduct
            ? pairs.OrderBy(p => p.Pair.InternalCode, StringComparer.Ordinal).ThenBy(p => p.Pair.ProductId).ThenByDescending(p => p.Pair.Quantity).ThenBy(p => p.Rank)
            : pairs.OrderBy(p => p.Rank).ThenByDescending(p => p.Pair.Quantity).ThenBy(p => p.Pair.InternalCode, StringComparer.Ordinal).ThenBy(p => p.Pair.ProductId);
        return [.. ordered.Select(p => p.Pair)];
    }

    /// <summary>Eşdeğer Grup Satışı: a page of the groups.</summary>
    public async Task<SaleGroupList> GroupsAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = SaleFilter.ReadGroups(query);
        var (skip, take) = query.Page();
        var seesPrice = await SeesPriceAsync(cancellationToken);
        return await snapshot.ReadAsync(async () =>
        {
            var groups = await GroupsAsync(filter, cancellationToken);
            var page = groups.Skip(skip).Take(take).ToList();
            var sales = await SaleCountsAsync(filter, page, cancellationToken);
            return new SaleGroupList(
                [.. page.Select((g, i) => new SaleGroupRow(
                    g.Bucket.Id, g.Label, Kind(g.Bucket.Kind), g.BaseUnit, g.Quantity, sales[i],
                    [.. g.Cards.Select(c => new SaleGroupMember(c.ProductId, c.InternalCode, c.Designation, c.BrandName, c.IsActive, c.Quantity))])
                {
                    Amounts = g.Money?.Amounts(),
                    UnpricedLines = g.UnpricedLines,
                })],
                groups.Count,
                Totals(groups.Select(g => (g.BaseUnitId, g.BaseUnit, g.Quantity, g.Money, g.UnpricedLines)), seesPrice));
        }, cancellationToken);
    }

    /// <summary>
    /// Every group in the report's order: the most first, then by name and unit. The category and the text choose the
    /// buckets with any sold card that matches, and a chosen bucket keeps all its sold cards.
    /// </summary>
    public async Task<IReadOnlyList<SaleGroup>> GroupsAsync(SaleFilter filter, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return [];
        }

        var lines = Lines(filter, scope);
        var seesPrice = await SeesPriceAsync(cancellationToken);
        var (sold, sums, categories) = await snapshot.ReadAsync(async () =>
        {
            var counted = await lines
                .GroupBy(l => new
                {
                    l.ProductId, l.InternalCode, l.Designation, l.NormalizedDesignation, l.BrandName, l.ProductIsActive, l.CategoryId, l.BaseUnitId, l.BaseUnitName,
                    l.ParseStatus, l.EquivalenceKey, l.EquivalenceRootCategoryId, l.EquivalenceGroupId,
                })
                .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity), Sales = g.Select(l => l.MovementId).Distinct().Count() })
                .ToListAsync(cancellationToken);
            var priced = !seesPrice ? [] : await lines
                .GroupBy(l => new { l.ProductId, l.Currency })
                .Select(g => new
                {
                    g.Key.ProductId,
                    g.Key.Currency,
                    Amount = g.Sum(l => l.Amount),
                    Movements = g.Select(l => l.MovementId).Distinct().Count(),
                })
                .ToListAsync(cancellationToken);
            var subtree = filter.CategoryId is not { } root ? null : await db.CategoryTree
                .Where(t => t.RootId == root).Select(t => t.DescendantId).ToHashSetAsync(cancellationToken);
            return (counted, priced.ToLookup(p => p.ProductId, p => new Sum(p.Currency, p.Amount, p.Movements)), subtree);
        }, cancellationToken);

        var code = filter.Text?.ToUpperInvariant();
        var normalized = filter.Text is { } text ? ReportRules.NormalizeCode(text) : string.Empty;
        var buckets = sold
            .Select(s => (s.Key, s.Quantity, s.Sales, Bucket: EquivalenceBucket.Of(
                s.Key.ProductId, s.Key.EquivalenceGroupId, s.Key.ParseStatus, s.Key.EquivalenceKey, s.Key.EquivalenceRootCategoryId)))
            .GroupBy(s => s.Bucket)
            .Where(b => b.Any(s =>
                (categories is null || categories.Contains(s.Key.CategoryId))
                && (code is null || s.Key.InternalCode.Contains(code, StringComparison.OrdinalIgnoreCase)
                    || (normalized.Length > 0 && s.Key.NormalizedDesignation.Contains(normalized, StringComparison.OrdinalIgnoreCase)))))
            .ToList();
        var groupNames = await catalog.GetEquivalenceGroupNamesAsync(
            [.. buckets.Where(b => b.Key.Kind == EquivalenceBucketKind.Group).Select(b => b.First().Key.EquivalenceGroupId!.Value)], cancellationToken);

        return [.. buckets
            .SelectMany(b => b.GroupBy(s => (s.Key.BaseUnitId, s.Key.BaseUnitName)), (b, unit) =>
            {
                var cards = unit
                    .Select(s =>
                    {
                        var (money, unpriced) = Money(sums[s.Key.ProductId], seesPrice);
                        return new SaleGroupCard(
                            s.Key.ProductId, s.Key.InternalCode, s.Key.Designation, s.Key.BrandName, s.Key.ProductIsActive, s.Quantity, s.Sales, money, unpriced);
                    })
                    .OrderByDescending(c => c.Quantity).ThenBy(c => c.InternalCode, StringComparer.Ordinal).ThenBy(c => c.ProductId)
                    .ToList();
                var first = b.First().Key;
                var label = b.Key.Kind switch
                {
                    EquivalenceBucketKind.Group => groupNames.GetValueOrDefault(first.EquivalenceGroupId!.Value) ?? first.Designation,
                    EquivalenceBucketKind.Key => EquivalenceBucket.KeyLabel(first.EquivalenceKey!),
                    _ => first.Designation,
                };
                return new SaleGroup(
                    b.Key, label, unit.Key.BaseUnitId, unit.Key.BaseUnitName ?? string.Empty, cards.Sum(c => c.Quantity), cards,
                    seesPrice ? Together(cards.Select(c => c.Money)) : null, seesPrice ? cards.Sum(c => c.UnpricedLines) : null);
            })
            .OrderByDescending(g => g.Quantity).ThenBy(g => g.Label, Names).ThenBy(g => g.BaseUnit, Names).ThenBy(g => g.Bucket.Id, StringComparer.Ordinal)
            .ThenBy(g => g.BaseUnitId)];
    }

    /// <summary>
    /// The quantity sold of every card between two instants (the end is not included) at the locations the caller names: not
    /// the reader's own, since T2-12 works out one demand for the business. Sales undone are left out, as in the reports.
    /// </summary>
    public async Task<IReadOnlyList<ProductDemand>> DemandAsync(
        DateTimeOffset start, DateTimeOffset end, IReadOnlyCollection<Guid> branchIds, CancellationToken cancellationToken) =>
        branchIds.Count == 0 ? [] : [.. (await At(branchIds)
            .Where(l => l.CreatedAt >= start && l.CreatedAt < end)
            .GroupBy(l => new { l.ProductId, l.BaseUnitId, l.BaseUnitName })
            .Select(g => new { g.Key, Quantity = g.Sum(l => l.Quantity) })
            .ToListAsync(cancellationToken))
            .Select(d => new ProductDemand(d.Key.ProductId, d.Key.BaseUnitId, d.Key.BaseUnitName ?? string.Empty, d.Quantity))];

    /// <summary>When the first sale that still stands was written at these locations; null when there is none (the history starts at go-live, S24).</summary>
    public async Task<DateTimeOffset?> FirstSaleAtAsync(IReadOnlyCollection<Guid> branchIds, CancellationToken cancellationToken) =>
        branchIds.Count == 0 ? null : await At(branchIds).MinAsync(l => (DateTimeOffset?)l.CreatedAt, cancellationToken);

    private IQueryable<SaleLineRecord> At(IReadOnlyCollection<Guid> branchIds)
    {
        var wanted = branchIds.Select(id => (Guid?)id).ToList();
        return db.SaleLines.Where(l => wanted.Contains(l.BranchId));
    }

    /// <summary>
    /// The sale lines of the period at the visible locations, with the filters of the pairs. The category and the text of the
    /// groups are not here: they choose groups, not lines.
    /// </summary>
    private IQueryable<SaleLineRecord> Lines(SaleFilter filter, ReportScope scope)
    {
        IQueryable<SaleLineRecord> query = db.SaleLines;
        if (!scope.All)
        {
            var visible = scope.Nullable;
            query = query.Where(l => visible.Contains(l.BranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            query = query.Where(l => l.BranchId == branchId);
        }

        if (filter.Start is { } start)
        {
            query = query.Where(l => l.CreatedAt >= start);
        }

        if (filter.End is { } end)
        {
            query = query.Where(l => l.CreatedAt < end);
        }

        if (filter.PartyId is { } partyId)
        {
            query = query.Where(l => l.PartyId == partyId);
        }

        if (filter.ProductId is { } productId)
        {
            query = query.Where(l => l.ProductId == productId);
        }

        if (filter.BrandId is { } brandId)
        {
            query = query.Where(l => l.BrandId == brandId);
        }

        return query;
    }

    /// <summary>
    /// How many sales each row of the page is made of. One sale can hold several cards of a group and is one sale all the same,
    /// so the cards' own counts are added up only where there is one card; for the others the sales themselves are read.
    /// </summary>
    private async Task<IReadOnlyList<int>> SaleCountsAsync(SaleFilter filter, IReadOnlyList<SaleGroup> page, CancellationToken cancellationToken)
    {
        var shared = page.Where(g => g.Cards.Count > 1).SelectMany(g => g.Cards).Select(c => c.ProductId).ToList();
        if (shared.Count == 0)
        {
            return [.. page.Select(g => g.Cards.Sum(c => c.SaleCount))];
        }

        var lines = Lines(filter, await access.ScopeAsync(filter.BranchId, cancellationToken));
        if (shared.Count <= MaxNamedCards)
        {
            lines = lines.Where(l => shared.Contains(l.ProductId));
        }

        var sales = (await lines.Select(l => new { l.ProductId, l.MovementId }).Distinct().ToListAsync(cancellationToken))
            .ToLookup(s => s.ProductId, s => s.MovementId);
        return [.. page.Select(g => g.Cards.Count == 1 ? g.Cards[0].SaleCount : g.Cards.SelectMany(c => sales[c.ProductId]).Distinct().Count())];
    }

    private static SaleGroupKind Kind(EquivalenceBucketKind kind) => kind switch
    {
        EquivalenceBucketKind.Group => SaleGroupKind.Group,
        EquivalenceBucketKind.Key => SaleGroupKind.Key,
        _ => SaleGroupKind.Single,
    };

    /// <summary>
    /// The sums of one row, one per currency; the lines without a price are the one with no currency, and its sales are
    /// "Fiyatsız satır": the same card sold in the same sale from two shelves is one.
    /// </summary>
    private static (SaleMoney? Money, int? Unpriced) Money(IEnumerable<Sum> sums, bool seesPrice)
    {
        if (!seesPrice)
        {
            return (null, null);
        }

        var money = new SaleMoney();
        var unpriced = 0;
        foreach (var sum in sums)
        {
            if (sum is { Currency: { } currency, Amount: { } amount })
            {
                money.Add(currency, amount);
            }
            else
            {
                unpriced += sum.Movements;
            }
        }

        return (money, unpriced);
    }

    private static SaleMoney Together(IEnumerable<SaleMoney?> parts)
    {
        var money = new SaleMoney();
        foreach (var part in parts)
        {
            money.Add(part);
        }

        return money;
    }

    /// <summary>The totals line of a whole report: per base unit the most first, the money from the exact sums.</summary>
    private static SaleTotals Totals(IEnumerable<(Guid UnitId, string Unit, decimal Quantity, SaleMoney? Money, int? Unpriced)> rows, bool seesPrice)
    {
        var all = rows.ToList();
        return new SaleTotals([.. all
            .GroupBy(r => r.UnitId)
            .Select(g => new ReportUnitQuantity(g.First().Unit, g.Sum(r => r.Quantity)))
            .OrderByDescending(q => q.Quantity).ThenBy(q => q.BaseUnit, Names)])
        {
            Amounts = seesPrice ? Together(all.Select(r => r.Money)).Amounts() : null,
            UnpricedLines = seesPrice ? all.Sum(r => r.Unpriced ?? 0) : null,
        };
    }

    private Task<bool> SeesPriceAsync(CancellationToken cancellationToken) => permissions.HasAsync(InventoryPermissions.PriceView, cancellationToken);

    private readonly record struct Sum(string? Currency, decimal? Amount, int Movements);
}
