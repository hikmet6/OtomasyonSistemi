using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Distribution;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Gidecekler ve Teslim (T2-04, K21): the documents whose goods wait for delivery.</summary>
internal sealed partial class CustomerOrderService
{
    /// <summary>
    /// The documents with goods in Gidecekler at the locations the caller may see, the urgent first, then by delivery date
    /// and code, those whose goods only go back to a shelf (T2-09: cancelled, or all that is wanted delivered) last; with <paramref name="includeReserved"/> also those with goods in Ayrılanlar only. Read from the balances.
    /// </summary>
    public async Task<(OutgoingOrderPage? Value, OperationProblem? Problem)> OutgoingAsync(
        Guid? branchId, Guid? partyId, bool includeReserved, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(403, NoAccessMessage));
        }

        var query = WithGoodsWaiting(db, db.CustomerOrders.AsNoTracking().Where(o => visible.Contains(o.BranchId)), includeReserved);
        if (branchId is { } branch)
        {
            query = query.Where(o => o.BranchId == branch);
        }

        if (partyId is { } party)
        {
            query = query.Where(o => o.PartyId == party);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(o => o.Code.Contains(code));
        }

        var total = await query.CountAsync(cancellationToken);
        var finished = await OrderStanding.FinishedAsync(db, query, cancellationToken);
        var page = await query
            .OrderBy(o => o.CancelledAt == null && !finished.Contains(o.Id) ? 0 : 1)
            .ThenBy(o => o.Priority == OrderPriority.Urgent ? 0 : 1)
            .ThenBy(o => o.DeliveryDate ?? DateOnly.MaxValue)
            .ThenBy(o => o.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var ids = page.Select(o => o.Id).ToList();
        var goods = (await OrderPutBack.ReadAsync(db, page, cancellationToken))
            .Select(g => (g.Key.OrderId, g.Key.ProductId, Outgoing: g.Value.InOutgoing, All: g.Value.Held, g.Value.PutBack)).ToLookup(g => g.OrderId);
        var coming = (await OrderGoods.ComingAsync(db, ids, cancellationToken)).ToLookup(c => (c.OrderId, c.ProductId), c => c.Quantity);
        var lists = await DistributionListReader.OpenListsAsync(db, ids, cancellationToken);
        var products = await catalog.FindManyAsync([.. goods.SelectMany(g => g).Select(g => g.ProductId).Distinct()], cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var partyNames = await parties.FindManyAsync([.. page.Select(o => o.PartyId).Distinct()], cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return (new OutgoingOrderPage(total, [.. page.Select(o => new OutgoingOrder(
            o.Id,
            o.Code,
            o.Type,
            o.BranchId,
            branchCodes.GetValueOrDefault(o.BranchId) ?? string.Empty,
            o.PartyId,
            partyNames.GetValueOrDefault(o.PartyId)?.Name ?? string.Empty,
            o.Priority,
            o.DeliveryDate,
            goods[o.Id].Sum(g => g.Outgoing),
            goods[o.Id].Sum(g => g.All - g.Outgoing),
            [.. goods[o.Id]
                .Where(g => products.ContainsKey(g.ProductId))
                .Select(g => new OutgoingLine(
                    g.ProductId, products[g.ProductId].InternalCode, products[g.ProductId].Designation,
                    unitNames.GetValueOrDefault(products[g.ProductId].BaseUnitId) ?? string.Empty, g.Outgoing, g.All - g.Outgoing)
                {
                    Coming = coming[(o.Id, g.ProductId)].Sum(),
                    PutBack = g.PutBack,
                })
                .OrderBy(l => l.InternalCode, StringComparer.Ordinal)])
        {
            IsCancelled = o.CancelledAt is not null,
            ListId = lists.GetValueOrDefault(o.Id)?.Id,
            ListCode = lists.GetValueOrDefault(o.Id)?.Code,
        })]), null);
    }

    /// <summary>
    /// The documents of <paramref name="orders"/> with goods in Gidecekler, or in either area. The two document kinds and
    /// <c>Quantity > 0</c> stay literals: the filtered index matches constants only.
    /// </summary>
    private static IQueryable<CustomerOrder> WithGoodsWaiting(InventoryDbContext db, IQueryable<CustomerOrder> orders, bool includeReserved) =>
        orders.Where(o => db.StockQuants.Any(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
            && q.DocumentId == o.Id && q.Quantity > 0 && (q.BinKind == BinKind.Outgoing || (includeReserved && q.BinKind == BinKind.Reserved))));
}
