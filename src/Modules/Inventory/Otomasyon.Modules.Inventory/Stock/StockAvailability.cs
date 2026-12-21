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

        // Satılabilir is what stands on shelves and in Gelenler; a balance is never below zero.
        var rows = await db.StockQuants.AsNoTracking()
            .Where(q => branchIds.Contains(q.BranchId) && q.Quantity > 0 && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
            .Select(q => new { q.ProductId, q.BranchId })
            .Distinct()
            .ToListAsync(cancellationToken);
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
        foreach (var chunk in productIds.Distinct().Chunk(Chunk))
        {
            var rows = await db.StockQuants.AsNoTracking()
                .Where(q => chunk.Contains(q.ProductId) && branchIds.Contains(q.BranchId) && q.Quantity > 0)
                .GroupBy(q => new { q.ProductId, q.BranchId, q.BinKind, q.ConditionId })
                .Select(g => new { g.Key.ProductId, g.Key.BranchId, g.Key.BinKind, g.Key.ConditionId, Quantity = g.Sum(q => q.Quantity) })
                .ToListAsync(cancellationToken);
            sums.AddRange(rows.Select(r => (r.ProductId, r.BranchId, r.BinKind, r.ConditionId, r.Quantity)));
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
                .Select(branch => ToLevels(branch.Key, [.. branch], conditions))]));
    }

    private static BranchStockLevels ToLevels(
        Guid branchId, List<(Guid ProductId, Guid BranchId, BinKind Kind, Guid ConditionId, decimal Quantity)> sums,
        Dictionary<Guid, StorageCondition> conditions)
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
            branchId, available.Sum(s => s.Quantity), Of(BinKind.Incoming), Of(BinKind.Reserved), Of(BinKind.Outgoing), Of(BinKind.InTransit),
            Of(BinKind.Damaged), byCondition);
    }
}

/// <summary>The catalog's question (issue 10): has the card a balance or a ledger line? Then its unit and tracking stay.</summary>
internal sealed class StockUsage(InventoryDbContext db) : IStockUsage
{
    public async Task<bool> HasStockOrMovementsAsync(Guid productId, CancellationToken cancellationToken = default) =>
        await db.StockQuants.AnyAsync(q => q.ProductId == productId, cancellationToken)
        || await db.StockMovementLines.AnyAsync(l => l.ProductId == productId, cancellationToken)
        // A line of a receipt still waiting for its control will bring the card in (T2-01, K16): its unit and tracking stay.
        || await db.GoodsReceiptLines.AnyAsync(
            l => l.ProductId == productId && db.GoodsReceipts.Any(r => r.Id == l.ReceiptId && r.Status == ReceiptStatus.AwaitingControl),
            cancellationToken);

    public async Task<bool> AnyHasFractionalQuantityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default)
    {
        foreach (var chunk in productIds.Distinct().Chunk(1000))
        {
            if (await db.StockQuants.AnyAsync(q => chunk.Contains(q.ProductId) && q.Quantity != Math.Floor(q.Quantity), cancellationToken)
                || await db.StockMovementLines.AnyAsync(l => chunk.Contains(l.ProductId) && l.Quantity != Math.Floor(l.Quantity), cancellationToken))
            {
                return true;
            }
        }

        return false;
    }
}
