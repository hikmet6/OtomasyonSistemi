using Microsoft.EntityFrameworkCore;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Sales;

namespace Otomasyon.Modules.Reporting.Reservations;

/// <summary>The filters of Süresi Dolan Ayırmalar.</summary>
internal sealed record ReservationFilter(Guid? BranchId, Guid? PartyId)
{
    public static ReservationFilter Read(ReportQuery query) => new(query.Id("branchId"), query.Id("partyId"));
}

/// <summary>
/// Süresi Dolan Ayırmalar (T2-11): what each Ayırma past its last day still holds in Ayrılanlar and Gidecekler, a row per card;
/// on the last day itself it is not over. A document is here because goods lie under it, whether it is open or not: the orders
/// list closes and reopens its documents as it reads them, this report writes nothing.
/// </summary>
internal sealed class ExpiredReservationQueries(
    ReportingDbContext db, SnapshotReads<ReportingDbContext> snapshot, ReportAccess access, ReportDay day, IPartyDirectory parties)
{
    public Task<ExpiredReservationList> ListAsync(ReportQuery query, CancellationToken cancellationToken)
    {
        var filter = ReservationFilter.Read(query);
        var (skip, take) = query.Page();
        return ListAsync(filter, skip, take, counted: true, cancellationToken);
    }

    /// <summary>A page of the list, the longest over first; the Excel file reads its pages without the total.</summary>
    public async Task<ExpiredReservationList> ListAsync(ReservationFilter filter, int skip, int take, bool counted, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        if (scope.None)
        {
            return new ExpiredReservationList([], 0);
        }

        var (total, page) = await snapshot.ReadAsync(async () =>
        {
            var goods = Goods(filter, scope);
            var count = counted ? await goods.CountAsync(cancellationToken) : 0;
            return (count, await goods
                .OrderBy(g => g.ExpiresAt)
                .ThenBy(g => g.Code)
                .ThenBy(g => g.InternalCode)
                .ThenBy(g => g.OrderId)
                .ThenBy(g => g.ProductId)
                .Skip(skip)
                .Take(take)
                .ToListAsync(cancellationToken));
        }, cancellationToken);

        var codes = await access.CodesAsync(cancellationToken);
        var customers = await parties.FindManyAsync([.. page.Select(g => g.PartyId).Distinct()], cancellationToken);
        return new ExpiredReservationList([.. page.Select(g => new ExpiredReservationRow(
            g.OrderId,
            g.Code,
            codes.GetValueOrDefault(g.BranchId) ?? string.Empty,
            customers.GetValueOrDefault(g.PartyId)?.Name ?? SaleQueries.UnknownCustomerName,
            g.ExpiresAt,
            day.Since(g.ExpiresAt),
            g.ProductId,
            g.InternalCode ?? string.Empty,
            g.Designation ?? string.Empty,
            g.BrandName,
            g.ProductIsActive ?? true,
            g.Quantity,
            g.BaseUnitName ?? string.Empty))], total);
    }

    /// <summary>Whether the list has more than <paramref name="limit"/> rows, for the export's cap check.</summary>
    public async Task<bool> ExceedsAsync(ReservationFilter filter, int limit, CancellationToken cancellationToken)
    {
        var scope = await access.ScopeAsync(filter.BranchId, cancellationToken);
        return !scope.None && await Goods(filter, scope).Take(limit + 1).CountAsync(cancellationToken) > limit;
    }

    private IQueryable<HeldGoods> Goods(ReservationFilter filter, ReportScope scope)
    {
        var today = day.Today;
        var expired = db.Reservations.Where(r => r.ExpiresAt < today);
        if (!scope.All)
        {
            var visible = scope.Branches.ToList();
            expired = expired.Where(r => visible.Contains(r.BranchId));
        }

        if (filter.BranchId is { } branchId)
        {
            expired = expired.Where(r => r.BranchId == branchId);
        }

        if (filter.PartyId is { } partyId)
        {
            expired = expired.Where(r => r.PartyId == partyId);
        }

        // "Has a document" follows from the join; it is written out so that the index of the balances with one is used.
        var held = db.StockBalances.Where(b => b.DocumentKind != DocumentKind.None && (b.BinKind == BinKind.Reserved || b.BinKind == BinKind.Outgoing));
        return expired
            .Join(held, r => new { r.DocumentKind, DocumentId = r.Id }, b => new { b.DocumentKind, b.DocumentId }, (r, b) => new { r, b })
            .GroupBy(x => new
            {
                x.r.Id, x.r.Code, x.r.BranchId, x.r.PartyId, x.r.ExpiresAt,
                x.b.ProductId, x.b.InternalCode, x.b.Designation, x.b.BrandName, x.b.ProductIsActive, x.b.BaseUnitName,
            })
            .Select(g => new HeldGoods
            {
                OrderId = g.Key.Id,
                Code = g.Key.Code,
                BranchId = g.Key.BranchId,
                PartyId = g.Key.PartyId,
                ExpiresAt = g.Key.ExpiresAt,
                ProductId = g.Key.ProductId,
                InternalCode = g.Key.InternalCode,
                Designation = g.Key.Designation,
                BrandName = g.Key.BrandName,
                ProductIsActive = g.Key.ProductIsActive,
                BaseUnitName = g.Key.BaseUnitName,
                Quantity = g.Sum(x => x.b.Quantity),
            });
    }

    private sealed class HeldGoods
    {
        public Guid OrderId { get; init; }

        public string Code { get; init; } = string.Empty;

        public Guid BranchId { get; init; }

        public Guid PartyId { get; init; }

        public DateOnly ExpiresAt { get; init; }

        public Guid ProductId { get; init; }

        public string? InternalCode { get; init; }

        public string? Designation { get; init; }

        public string? BrandName { get; init; }

        public bool? ProductIsActive { get; init; }

        public string? BaseUnitName { get; init; }

        public decimal Quantity { get; init; }
    }
}
