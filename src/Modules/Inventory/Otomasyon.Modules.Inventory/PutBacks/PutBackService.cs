using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Inventory.PutBacks;

/// <summary>
/// "Rafa geri alınacak" (T2-09, K1): derived, never stored. Two sources: open orders that hold more than they want
/// (<see cref="OrderRules.PutBack"/>), and transfers still being prepared whose order is cancelled, with all they have in the sender's
/// Gidecekler. Only what the caller may put back is in it, at the locations they work at: orders for who may cancel, transfers for who
/// may send.
/// </summary>
internal sealed class PutBackService(
    InventoryDbContext db, StockOperations operations, IProductCatalog catalog, IPartyDirectory parties, IBranchDirectory branches, BinAccess access,
    IOptionsMonitor<CountLockOptions> countLock)
{
    /// <summary>The documents, found from the balances; the quantities of an order's products are what of them goes back.</summary>
    private sealed record Found(
        IReadOnlyList<CustomerOrder> Orders, IReadOnlyDictionary<(Guid OrderId, Guid ProductId), HeldGoods> PutBack, IReadOnlyList<Transfer> Transfers);

    public async Task<(PutBackList? Value, OperationProblem? Problem)> ListAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var (found, problem) = await FindAsync(branchId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var held = await HeldShelves.ReadAsync(
            db,
            found!.Orders.Select(o => (o.Id, o.BranchId)).Concat(found.Transfers.Select(t => (t.Id, BranchId: t.SourceBranchId))).ToDictionary(d => d.Id, d => d.BranchId),
            countLock.CurrentValue.BlocksEntry,
            cancellationToken);
        var goods = found.Orders.SelectMany(o => Unwanted(held[o.Id], p => found.PutBack.GetValueOrDefault((o.Id, p)).PutBack))
            .Concat(found.Transfers.SelectMany(t => held[t.Id])).ToList();
        var rows = await HeldShelves.RowsAsync(catalog, goods, cancellationToken);
        var byDocument = goods.ToLookup(g => g.DocumentId, g => rows[g]);
        IReadOnlyList<PutBackRow> RowsOf(Guid document) => [.. byDocument[document].SelectMany(r => r)];

        var names = await parties.FindManyAsync([.. found.Orders.Select(o => o.PartyId).Distinct()], cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var orderIds = found.Transfers.Select(t => t.OrderId!.Value).Distinct().ToList();
        var orderCodes = await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Code, cancellationToken);
        var documents = found.Orders
            .Select(o => new PutBackDocument(
                o.DocumentKind, o.Id, o.Code, o.BranchId, codes.GetValueOrDefault(o.BranchId) ?? string.Empty, o.CancelledAt is not null, RowsOf(o.Id))
            {
                PartyName = names.GetValueOrDefault(o.PartyId)?.Name,
            })
            .Concat(found.Transfers.Select(t => new PutBackDocument(
                DocumentKind.Transfer, t.Id, t.Code, t.SourceBranchId, codes.GetValueOrDefault(t.SourceBranchId) ?? string.Empty, true, RowsOf(t.Id))
            {
                OrderCode = orderCodes.GetValueOrDefault(t.OrderId!.Value),
            }));
        return (new PutBackList([.. documents.Where(d => d.Rows.Count > 0).OrderBy(d => d.BranchCode, StringComparer.Ordinal).ThenBy(d => d.Code, StringComparer.Ordinal)]), null);
    }

    /// <summary>
    /// How many documents the list has. It would leave out one whose products the catalog no longer finds; that is not looked up here,
    /// for the count is asked often and products are never deleted.
    /// </summary>
    public async Task<(PutBackSummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var (found, problem) = await FindAsync(branchId, cancellationToken);
        return problem is not null ? (null, problem) : (new PutBackSummary(found!.Orders.Count + found.Transfers.Count), null);
    }

    private async Task<(Found? Value, OperationProblem? Problem)> FindAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var places = await access.ListAsync(cancellationToken);
        if (branchId is { } only)
        {
            places = [.. places.Where(p => p.BranchId == only)];
            if (places.Count == 0)
            {
                return (null, new OperationProblem(StatusCodes.Status403Forbidden, CustomerOrderService.NoAccessMessage));
            }
        }

        var working = places.Where(p => p.Level == BranchAccessLevel.Operate).Select(p => p.BranchId).ToList();
        IReadOnlyList<CustomerOrder> orders = [];
        Dictionary<(Guid OrderId, Guid ProductId), HeldGoods> putBack = [];
        if (await operations.MayAsync(InventoryPermissions.ReservationsCancel))
        {
            // The kinds and "Quantity > 0" stay literals: the filtered index matches constants only.
            orders = await db.CustomerOrders.AsNoTracking()
                .Where(o => o.Type == CustomerOrderType.Order && o.ClosedAt == null && working.Contains(o.BranchId)
                    && db.StockQuants.Any(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
                        && q.DocumentId == o.Id && q.Quantity > 0))
                .ToListAsync(cancellationToken);
            putBack = (await OrderPutBack.ReadAsync(db, orders, cancellationToken)).Where(g => g.Value.PutBack > 0).ToDictionary();
            var unwanted = putBack.Keys.Select(k => k.OrderId).ToHashSet();
            orders = [.. orders.Where(o => unwanted.Contains(o.Id))];
        }

        IReadOnlyList<Transfer> transfers = [];
        if (await operations.MayAsync(TransferPermissions.Create))
        {
            // Named here: an expression cannot use the context's own names for the order tables.
            IQueryable<CustomerOrder> cancelled = db.CustomerOrders.Where(o => o.CancelledAt != null);
            transfers = await db.Transfers.AsNoTracking()
                .Where(t => t.Status == TransferStatus.Preparing && working.Contains(t.SourceBranchId) && cancelled.Any(o => o.Id == t.OrderId)
                    && db.StockQuants.Any(q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == t.Id && q.BinKind == BinKind.Outgoing && q.Quantity > 0))
                .ToListAsync(cancellationToken);
        }

        return (new Found(orders, putBack, transfers), null);
    }

    /// <summary>The part of what an order holds that goes back, per product: what was taken last goes first.</summary>
    private static IEnumerable<HeldRow> Unwanted(IEnumerable<HeldRow> held, Func<Guid, decimal> putBack)
    {
        foreach (var product in held.GroupBy(h => h.ProductId))
        {
            var left = putBack(product.Key);
            foreach (var row in product)
            {
                var part = Math.Min(row.Quantity, left);
                left -= part;
                if (part > 0)
                {
                    yield return row with { Taken = row.Taken with { Quantity = part } };
                }
            }
        }
    }
}
