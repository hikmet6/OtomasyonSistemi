using System.Linq.Expressions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Stock levels for search (issue 08) and the screens: the calling user's view, checked here so every caller gets the
/// same answer. Without a user (background work) or without the stock view permission the answer is empty; otherwise
/// only the locations the user may see, and only balances above zero, in one grouped query.
/// </summary>
internal sealed class StockAvailability(
    InventoryDbContext db, ICurrentUser user, IHttpContextAccessor http, IAuthorizationService authorization, IBranchAccess access)
    : IStockAvailability
{
    private const int Chunk = 1000;

    private static readonly IReadOnlyDictionary<Guid, ProductStockLevels> Empty = new Dictionary<Guid, ProductStockLevels>();

    public async Task<IReadOnlyDictionary<Guid, ProductStockLevels>> GetAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        if (productIds.Count == 0 || await VisibleBranchesAsync(cancellationToken) is not { Count: > 0 } branchIds)
        {
            return Empty;
        }

        return await LevelsAsync(productIds, branchIds, cancellationToken);
    }

    public async Task<StockedProducts> GetStockedAsync(Guid? branchId, CancellationToken cancellationToken = default)
    {
        if (await VisibleBranchesAsync(cancellationToken) is not { Count: > 0 } branchIds)
        {
            return StockedProducts.None;
        }

        // Satılabilir is what stands on shelves and in Gelenler less what is allocated: the products with goods there, but for
        // the few whose goods are all allocated (T2-03, K8).
        var rows = await db.StockQuants.AsNoTracking()
            .Where(q => branchIds.Contains(q.BranchId) && q.Quantity > 0 && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
            .Select(q => new { q.ProductId, q.BranchId })
            .Distinct()
            .ToListAsync(cancellationToken);
        var held = await db.ProductAllocations.AsNoTracking()
            .Where(a => branchIds.Contains(a.BranchId) && a.Quantity > 0
                && a.Quantity >= (db.StockQuants
                    .Where(q => q.ProductId == a.ProductId && q.BranchId == a.BranchId && q.Quantity > 0
                        && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
                    .Sum(q => (decimal?)q.Quantity) ?? 0m))
            .Select(a => new { a.ProductId, a.BranchId })
            .ToListAsync(cancellationToken);
        rows = [.. rows.Except(held)];
        return new StockedProducts(
            rows.Where(r => r.BranchId == branchId).Select(r => r.ProductId).ToHashSet(),
            rows.Select(r => r.ProductId).ToHashSet());
    }

    /// <summary>The locations the calling user may see stock at, in the order access lists them; null without a user or the permission.</summary>
    public async Task<IReadOnlyList<Guid>?> VisibleBranchesAsync(CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId || http.HttpContext?.User is not { } principal)
        {
            return null;
        }

        if (!(await authorization.AuthorizeAsync(principal, PermissionPolicy.For(InventoryPermissions.StockView))).Succeeded)
        {
            return null;
        }

        return [.. (await access.ListAsync(userId, cancellationToken)).Select(e => e.BranchId)];
    }

    /// <summary>The levels of the products at the given locations; a product without stock there is left out.</summary>
    public async Task<Dictionary<Guid, ProductStockLevels>> LevelsAsync(
        IReadOnlyCollection<Guid> productIds, IReadOnlyList<Guid> branchIds, CancellationToken cancellationToken)
    {
        var sums = new List<(Guid ProductId, Guid BranchId, BinKind Kind, Guid ConditionId, decimal Quantity)>();
        var allocated = new Dictionary<(Guid ProductId, Guid BranchId), decimal>();
        foreach (var chunk in productIds.Distinct().Chunk(Chunk))
        {
            var rows = await db.StockQuants.AsNoTracking()
                .Where(q => chunk.Contains(q.ProductId) && branchIds.Contains(q.BranchId) && q.Quantity > 0)
                .GroupBy(q => new { q.ProductId, q.BranchId, q.BinKind, q.ConditionId })
                .Select(g => new { g.Key.ProductId, g.Key.BranchId, g.Key.BinKind, g.Key.ConditionId, Quantity = g.Sum(q => q.Quantity) })
                .ToListAsync(cancellationToken);
            sums.AddRange(rows.Select(r => (r.ProductId, r.BranchId, r.BinKind, r.ConditionId, r.Quantity)));
            foreach (var row in await db.ProductAllocations.AsNoTracking()
                .Where(a => chunk.Contains(a.ProductId) && branchIds.Contains(a.BranchId) && a.Quantity > 0).ToListAsync(cancellationToken))
            {
                allocated[(row.ProductId, row.BranchId)] = row.Quantity;
            }
        }

        if (sums.Count == 0)
        {
            return [];
        }

        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, cancellationToken);
        var branchOrder = branchIds.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        return sums.GroupBy(s => s.ProductId).ToDictionary(
            product => product.Key,
            product => new ProductStockLevels(product.Key, [.. product
                .GroupBy(s => s.BranchId)
                .OrderBy(branch => branchOrder[branch.Key])
                .Select(branch => ToLevels(branch.Key, [.. branch], allocated.GetValueOrDefault((product.Key, branch.Key)), conditions))]));
    }

    private static BranchStockLevels ToLevels(
        Guid branchId, List<(Guid ProductId, Guid BranchId, BinKind Kind, Guid ConditionId, decimal Quantity)> sums,
        decimal allocated, Dictionary<Guid, StorageCondition> conditions)
    {
        decimal Of(BinKind kind) => sums.Where(s => s.Kind == kind).Sum(s => s.Quantity);
        var available = sums.Where(s => s.Kind is BinKind.Shelf or BinKind.Incoming).ToList();
        var byCondition = available
            .GroupBy(s => s.ConditionId)
            .Select(g => (Condition: conditions[g.Key], Quantity: g.Sum(s => s.Quantity)))
            .OrderBy(c => c.Condition.Priority).ThenBy(c => c.Condition.IsUnspecified).ThenBy(c => c.Condition.Name, StringComparer.Ordinal)
            .Select(c => new ConditionQuantity(c.Condition.Id, c.Condition.Name, c.Condition.Priority, c.Quantity))
            .ToList();
        return new BranchStockLevels(
            branchId, AvailableStock.Of(available.Sum(s => s.Quantity), allocated), Of(BinKind.Incoming), Of(BinKind.Reserved), Of(BinKind.Outgoing), Of(BinKind.InTransit),
            Of(BinKind.Damaged), byCondition)
        {
            Allocated = allocated,
        };
    }
}

/// <summary>The catalog's question (issue 10): has the card a balance, a ledger line or an open document's line? Then its unit and tracking stay.</summary>
internal sealed class StockUsage(InventoryDbContext db) : IStockUsage
{
    public async Task<bool> HasStockOrMovementsAsync(Guid productId, CancellationToken cancellationToken = default) =>
        await db.StockQuants.AnyAsync(q => q.ProductId == productId, cancellationToken)
        || await db.StockMovementLines.AnyAsync(l => l.ProductId == productId, cancellationToken)
        // A line of a receipt still waiting for its control will bring the card in (T2-01, K16): its unit and tracking stay.
        || await db.GoodsReceiptLines.AnyAsync(
            l => l.ProductId == productId && db.GoodsReceipts.Any(r => r.Id == l.ReceiptId && r.Status == ReceiptStatus.AwaitingControl),
            cancellationToken)
        // An open order may want the card with no goods of it anywhere: its quantity is in the card's base unit (T2-03, K20).
        || await OrderedAsync(l => l.ProductId == productId, cancellationToken)
        // An open transfer asks for the card in its base unit too, whether or not there is any (T2-06, K9).
        || await TransferredAsync(l => l.ProductId == productId, cancellationToken);

    public async Task<bool> AnyHasFractionalQuantityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        foreach (var chunk in productIds.Distinct().Chunk(1000))
        {
            if (await db.StockQuants.AnyAsync(q => chunk.Contains(q.ProductId) && q.Quantity != Math.Floor(q.Quantity), cancellationToken)
                || await db.StockMovementLines.AnyAsync(l => chunk.Contains(l.ProductId) && l.Quantity != Math.Floor(l.Quantity), cancellationToken)
                || await OrderedAsync(l => chunk.Contains(l.ProductId) && l.Quantity != Math.Floor(l.Quantity!.Value), cancellationToken)
                || await TransferredAsync(l => chunk.Contains(l.ProductId) && l.Quantity != Math.Floor(l.Quantity), cancellationToken))
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Whether an open order has a line like this; a reservation's goods are in the ledger already.</summary>
    private Task<bool> OrderedAsync(Expression<Func<CustomerOrderLine, bool>> line, CancellationToken cancellationToken) =>
        db.OrderLines.Where(l => l.Quantity != null && db.CustomerOrders.Any(o => o.Id == l.OrderId && o.ClosedAt == null)).AnyAsync(line, cancellationToken);

    /// <summary>Whether an open transfer has a line like this.</summary>
    private Task<bool> TransferredAsync(Expression<Func<TransferLine, bool>> line, CancellationToken cancellationToken)
    {
        // Named here: an expression cannot use the context's own names for the transfer tables.
        IQueryable<Transfer> open = db.Transfers.Where(t => t.Status == TransferStatus.Preparing || t.Status == TransferStatus.OnTheWay);
        return db.TransferLines.Where(l => open.Any(t => t.Id == l.TransferId)).AnyAsync(line, cancellationToken);
    }
}
