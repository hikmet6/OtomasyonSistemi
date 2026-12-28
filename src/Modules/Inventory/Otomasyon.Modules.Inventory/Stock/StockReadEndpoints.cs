using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>What a bin holds and where a product is (issue 10). Read only; no cost or price (issue 15 adds them with their permissions).</summary>
internal static class StockReadEndpoints
{
    public const int DefaultTake = 200;
    public const int MaxTake = 500;

    public const string NoStockAccessMessage = "Bu lokasyonun stoğuna erişiminiz yok.";

    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.StockView);

        api.MapGet("/stock/bins/{binId:guid}/contents", BinContentsAsync).RequireAuthorization(view);
        api.MapGet("/stock/products/{productId:guid}", ProductAsync).RequireAuthorization(view);
        api.MapGet("/stock/branches", BranchesAsync).RequireAuthorization(view);
    }

    /// <summary>
    /// A page of the balances in a bin or area, by internal code and then receipt date. The order needs the catalog's
    /// codes, so the bin's balances are read whole and paged here; a bin holds hundreds of rows, not millions.
    /// </summary>
    private static async Task<IResult> BinContentsAsync(
        Guid binId, int? skip, int? take, IBinDirectory bins, BinAccess access, InventoryDbContext db, IProductCatalog catalog,
        CancellationToken cancellationToken)
    {
        if (skip < 0)
        {
            return ApiProblems.Validation("skip", "Atlanacak satır sayısı eksi olamaz.");
        }

        if (take is < 1 or > MaxTake)
        {
            return ApiProblems.Validation("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir.");
        }

        var bin = await bins.FindAsync(binId, cancellationToken);
        if (bin is null)
        {
            return Results.NotFound();
        }

        if (!await access.CanViewAsync(bin.BranchId, cancellationToken))
        {
            return ApiProblems.Forbidden(NoStockAccessMessage);
        }

        var balances = await (
            from q in db.StockQuants.AsNoTracking()
            join b in db.Batches on q.BatchId equals b.Id
            where q.BinId == binId && q.Quantity > 0
            select new { q.ProductId, q.BatchId, b.ReceiptDate, b.LotNo, q.ConditionId, q.Quantity, q.DocumentKind, q.DocumentId })
            .ToListAsync(cancellationToken);
        var receiptIds = balances.Where(b => b.DocumentKind == DocumentKind.GoodsReceipt).Select(b => b.DocumentId).Distinct().ToList();
        var receiptCodes = receiptIds.Count == 0 ? [] : await db.GoodsReceipts.AsNoTracking()
            .Where(r => receiptIds.Contains(r.Id)).ToDictionaryAsync(r => r.Id, r => r.Code, cancellationToken);
        // Goods in Ayrılanlar are named by their order's code; both kinds of document lie in the same table (T2-03, K2).
        var orderIds = balances.Where(b => CustomerOrderService.IsOrder(b.DocumentKind)).Select(b => b.DocumentId).Distinct().ToList();
        var orderCodes = orderIds.Count == 0 ? [] : await db.CustomerOrders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id)).ToDictionaryAsync(o => o.Id, o => o.Code, cancellationToken);
        var transferIds = balances.Where(b => b.DocumentKind == DocumentKind.Transfer).Select(b => b.DocumentId).Distinct().ToList();
        var transferCodes = transferIds.Count == 0 ? [] : await db.Transfers.AsNoTracking()
            .Where(t => transferIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Code, cancellationToken);
        var productIds = balances.Select(b => b.ProductId).Distinct().ToList();
        var allocated = bin.Kind is not (BinKind.Shelf or BinKind.Incoming) ? [] : await db.ProductAllocations.AsNoTracking()
            .Where(a => a.BranchId == bin.BranchId && a.Quantity > 0 && productIds.Contains(a.ProductId))
            .ToDictionaryAsync(a => a.ProductId, a => a.Quantity, cancellationToken);
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var rows = balances
            .Where(b => products.ContainsKey(b.ProductId))
            .Select(b =>
            {
                var product = products[b.ProductId];
                return new BinContentRow(
                    b.ProductId, product.InternalCode, product.Designation, product.BaseUnitId, b.BatchId, b.ReceiptDate, b.ConditionId, b.Quantity,
                    new DocumentRef(b.DocumentKind, b.DocumentId))
                {
                    DocumentCode = receiptCodes.GetValueOrDefault(b.DocumentId) ?? orderCodes.GetValueOrDefault(b.DocumentId)
                        ?? transferCodes.GetValueOrDefault(b.DocumentId),
                    LotNo = b.LotNo,
                    AllocatedAtBranch = allocated.GetValueOrDefault(b.ProductId),
                };
            })
            .OrderBy(r => r.InternalCode, StringComparer.Ordinal).ThenBy(r => r.ReceiptDate).ThenBy(r => r.BatchId)
            .ToList();
        return Results.Ok(new BinContents(bin, rows.Count, [.. rows.Skip(skip ?? 0).Take(take ?? DefaultTake)]));
    }

    /// <summary>
    /// The locations whose stock the caller may see, in the order the stock lists them: with the stock permission alone,
    /// without the bins one (review 08 platform M1). İkmal Önerisi chooses its two locations from them (T2-07, K7).
    /// </summary>
    private static async Task<IResult> BranchesAsync(
        StockAvailability availability, IBranchDirectory branches, BinAccess access, CancellationToken cancellationToken)
    {
        var operated = (await access.ListAsync(cancellationToken)).Where(e => e.Level == BranchAccessLevel.Operate).Select(e => e.BranchId).ToHashSet();
        var ids = await availability.VisibleBranchesAsync(cancellationToken) ?? [];
        var named = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id);
        return Results.Ok(ids.Where(named.ContainsKey).Select(id => new StockBranchSummary(id, named[id].Code, named[id].Name)
        {
            CanOperate = operated.Contains(id),
            IsWarehouse = named[id].Type == BranchType.Warehouse,
        }).ToList());
    }

    /// <summary>A product's stock at the locations the caller may see: the totals per location and every balance behind them.</summary>
    private static async Task<IResult> ProductAsync(
        Guid productId, IProductCatalog catalog, StockAvailability availability, InventoryDbContext db, CancellationToken cancellationToken)
    {
        if (await catalog.FindAsync(productId, cancellationToken) is null)
        {
            return Results.NotFound();
        }

        var branchIds = await availability.VisibleBranchesAsync(cancellationToken) ?? [];
        var levels = await availability.LevelsAsync([productId], branchIds, cancellationToken);
        var rows = await (
            from q in db.StockQuants.AsNoTracking()
            join bin in db.Bins on q.BinId equals bin.Id
            join batch in db.Batches on q.BatchId equals batch.Id
            where q.ProductId == productId && q.Quantity > 0 && branchIds.Contains(q.BranchId)
            orderby q.BranchId, bin.Kind, bin.SortKey, batch.ReceiptDate
            select new ProductStockRow(
                q.BranchId, q.BinId, bin.Code, bin.Kind, q.BatchId, batch.ReceiptDate, q.ConditionId, q.Quantity,
                new DocumentRef(q.DocumentKind, q.DocumentId)))
            .ToListAsync(cancellationToken);
        var branchOrder = branchIds.Select((id, index) => (id, index)).ToDictionary(x => x.id, x => x.index);
        return Results.Ok(new ProductStockDetail(
            productId,
            levels.GetValueOrDefault(productId) ?? new ProductStockLevels(productId, []),
            [.. rows.OrderBy(r => branchOrder[r.BranchId])]));
    }
}
