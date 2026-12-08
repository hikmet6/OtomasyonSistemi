using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>What the exit forms read while they are filled in (issue 11): the suggested shelves and the last sale price.</summary>
internal static class StockOperationReadEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        api.MapGet("/stock/suggest", SuggestAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.StockView));
        api.MapGet("/stock/last-sale-price", LastSalePriceAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.PriceView));
    }

    /// <summary>
    /// Where to take <paramref name="quantity"/> base units from, read only: the smart pick's order over the locations the
    /// caller may see, the chosen one first. Asking for a location the caller may not see is 403.
    /// </summary>
    private static async Task<IResult> SuggestAsync(
        Guid productId, decimal quantity, Guid? branchId, StockAvailability availability, StockPicker picker, CancellationToken cancellationToken)
    {
        if (quantity <= 0)
        {
            return ApiProblems.Validation("quantity", "Miktar sıfırdan büyük olmalı.");
        }

        var visible = await availability.VisibleBranchesAsync(cancellationToken) ?? [];
        if (branchId is { } chosen && !visible.Contains(chosen))
        {
            return ApiProblems.Forbidden(StockReadEndpoints.NoStockAccessMessage);
        }

        var suggestion = await picker.SuggestAsync(productId, quantity, branchId, visible, cancellationToken);
        return Results.Ok(suggestion
            .Select(s => new PickSuggestionInfo(s.BinId, s.BinCode, s.BranchId, s.BatchId, s.ConditionId, s.ReceiptDate, s.Take, s.Available))
            .ToList());
    }

    /// <summary>
    /// The newest priced line of a sale or a delivery of the product to the customer, leaving out a movement that was
    /// reversed. The price is per the unit the line was entered in; the quantity adds up the movement's lines of that
    /// price and unit (the smart pick may split one form line).
    /// </summary>
    private static async Task<IResult> LastSalePriceAsync(
        Guid partyId, Guid productId, InventoryDbContext db, IProductCatalog catalog, CancellationToken cancellationToken)
    {
        var last = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where m.PartyId == partyId && l.ProductId == productId && l.UnitPrice != null
                && (m.Kind == MovementKind.Sale || m.Kind == MovementKind.Deliver)
                && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
            orderby m.CreatedAt descending, l.LineNo descending
            select new { l.MovementId, l.UnitPrice, l.PriceCurrency, l.PriceRate, l.EnteredUnitId, m.CreatedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return Results.Ok(new LastSalePriceResult(null));
        }

        var quantity = await db.StockMovementLines.AsNoTracking()
            .Where(l => l.MovementId == last.MovementId && l.ProductId == productId && l.UnitPrice == last.UnitPrice
                && l.PriceCurrency == last.PriceCurrency && l.EnteredUnitId == last.EnteredUnitId)
            .SumAsync(l => l.EnteredQuantity ?? l.Quantity, cancellationToken);
        var unitId = last.EnteredUnitId ?? (await catalog.FindAsync(productId, cancellationToken))?.BaseUnitId;
        return Results.Ok(new LastSalePriceResult(new LastSalePrice(
            last.UnitPrice!.Value, last.PriceCurrency ?? CurrencyRules.Default, last.PriceRate, unitId, IstanbulDate.Of(last.CreatedAt), quantity)));
    }
}
