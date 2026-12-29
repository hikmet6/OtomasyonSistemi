
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>The transfers of Gidecekler (K11), beside the orders that wait there and paged on their own.</summary>
internal sealed partial class TransferService
{
    /// <summary>
    /// The transfers with goods in Gidecekler at the sending locations the caller may see, those of an urgent order first (T2-08,
    /// K10), then the oldest, each with its goods by product and condition. Read from the balances.
    /// </summary>
    public async Task<(OutgoingTransferPage? Value, OperationProblem? Problem)> OutgoingAsync(
        Guid? branchId, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var (entries, noAccess) = await PlacesAsync(branchId, cancellationToken);
        if (noAccess is not null)
        {
            return (null, noAccess);
        }

        var places = entries!.Select(e => e.BranchId).ToList();

        // The document kind and "Quantity > 0" stay literals: the filtered index matches constants only.
        var query = db.Transfers.AsNoTracking().Where(t => places.Contains(t.SourceBranchId)
            && db.StockQuants.Any(s => s.DocumentKind == DocumentKind.Transfer && s.DocumentId == t.Id && s.Quantity > 0 && s.BinKind == BinKind.Outgoing));
        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(t => t.Code.Contains(code));
        }

        var total = await query.CountAsync(cancellationToken);
        var urgent = PickSources.Urgent(db);
        var page = await query.OrderByDescending(t => urgent.Contains(t.Id)).ThenBy(t => t.CreatedAt).ThenBy(t => t.Code).Skip(skip ?? 0).Take(take ?? DefaultTake).ToListAsync(cancellationToken);
        var ids = page.Select(t => t.Id).ToList();
        var goods = (await db.StockQuants.AsNoTracking()
            .Where(s => s.DocumentKind == DocumentKind.Transfer && ids.Contains(s.DocumentId) && s.Quantity > 0 && s.BinKind == BinKind.Outgoing)
            .GroupBy(s => new { s.DocumentId, s.ProductId, s.ConditionId })
            .Select(g => new { g.Key.DocumentId, g.Key.ProductId, g.Key.ConditionId, Quantity = g.Sum(s => s.Quantity) })
            .ToListAsync(cancellationToken)).ToLookup(g => g.DocumentId);
        var products = await catalog.FindManyAsync([.. goods.SelectMany(g => g).Select(g => g.ProductId).Distinct()], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var orders = await OrdersAsync(page, cancellationToken);
        return (new OutgoingTransferPage(total, [.. page.Select(t => new OutgoingTransfer(
            t.Id,
            t.Code,
            t.SourceBranchId,
            codes.GetValueOrDefault(t.SourceBranchId) ?? string.Empty,
            t.TargetBranchId,
            codes.GetValueOrDefault(t.TargetBranchId) ?? string.Empty,
            goods[t.Id].Sum(g => g.Quantity),
            [.. goods[t.Id]
                .Where(g => products.ContainsKey(g.ProductId))
                .Select(g => new OutgoingTransferLine(
                    g.ProductId, products[g.ProductId].InternalCode, products[g.ProductId].Designation,
                    units.GetValueOrDefault(products[g.ProductId].BaseUnitId) ?? string.Empty,
                    g.ConditionId, conditions.GetValueOrDefault(g.ConditionId) ?? string.Empty, g.Quantity))
                .OrderBy(l => l.InternalCode, StringComparer.Ordinal).ThenBy(l => l.ConditionName, StringComparer.Ordinal)])
        {
            Order = t.OrderId is { } orderId ? orders[orderId] with { AnyPicked = true } : null, // Listed for what lies in Gidecekler.
        })]), null);
    }
}
