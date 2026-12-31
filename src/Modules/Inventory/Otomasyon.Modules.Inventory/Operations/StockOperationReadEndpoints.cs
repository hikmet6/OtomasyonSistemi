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
    /// reversed and one made at a location the caller may not see (review 11, M3: the brief scopes every read to the
    /// caller's locations). The price is per the unit the line was entered in; the quantity adds up the movement's lines
    /// of that price, rate and unit (the smart pick may split one form line) in base units and turns them into that unit. A sale
    /// whose price was written or corrected later (T2-04, K25) answers with the price that stands, for all its lines of the
    /// product: per the unit they were entered in, per base unit when they were entered in different ones.
    /// </summary>
    private static async Task<IResult> LastSalePriceAsync(
        Guid partyId, Guid productId, InventoryDbContext db, IProductCatalog catalog, BinAccess access, CancellationToken cancellationToken)
    {
        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        var corrections = db.SalePriceCorrections.AsNoTracking().Where(c => !c.RateOnly);
        var last = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            join b in db.Bins on l.FromBinId equals b.Id
            where m.PartyId == partyId && l.ProductId == productId
                && (l.UnitPrice != null || corrections.Any(c => c.MovementId == m.Id && c.ProductId == productId))
                && (m.Kind == MovementKind.Sale || m.Kind == MovementKind.Deliver)
                && visible.Contains(b.BranchId)
                && !db.StockMovements.Any(r => r.ReversesMovementId == m.Id)
            orderby m.CreatedAt descending, l.LineNo descending
            select new { l.MovementId, l.UnitPrice, l.PriceCurrency, l.PriceRate, l.EnteredUnitId, m.CreatedAt })
            .FirstOrDefaultAsync(cancellationToken);
        if (last is null)
        {
            return Results.Ok(new LastSalePriceResult(null));
        }

        var corrected = await corrections
            .Where(c => c.MovementId == last.MovementId && c.ProductId == productId)
            .OrderByDescending(c => c.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        // A rate written alone since is the rate of every line in its currency.
        var (currency, since) = (corrected?.Currency ?? last.PriceCurrency, corrected?.Sequence ?? 0);
        var alone = await db.SalePriceCorrections.AsNoTracking()
            .Where(c => c.RateOnly && c.MovementId == last.MovementId && c.ProductId == productId && c.Currency == currency && c.Sequence > since)
            .OrderByDescending(c => c.Sequence)
            .FirstOrDefaultAsync(cancellationToken);
        var rate = alone is not null ? alone.Rate : corrected is not null ? corrected.Rate : last.PriceRate;
        var lines = await db.StockMovementLines.AsNoTracking()
            .Where(l => l.MovementId == last.MovementId && l.ProductId == productId
                && (corrected != null || (l.UnitPrice == last.UnitPrice && l.PriceCurrency == last.PriceCurrency && (alone != null || l.PriceRate == last.PriceRate)
                    && l.EnteredUnitId == last.EnteredUnitId)))
            .Select(l => new { l.Quantity, l.EnteredUnitId })
            .ToListAsync(cancellationToken);
        var baseUnitId = (await catalog.FindAsync(productId, cancellationToken))?.BaseUnitId;
        var unitId = lines.Select(l => l.EnteredUnitId ?? baseUnitId).Distinct().ToList() is [var one] ? one : baseUnitId;
        var factor = unitId is { } entered && entered != baseUnitId
            ? await catalog.GetUnitFactorAsync(productId, entered, cancellationToken) ?? 1m
            : 1m;
        var quantity = Math.Round(lines.Sum(l => l.Quantity) / factor, 3);
        var date = IstanbulDate.Of(last.CreatedAt);
        return Results.Ok(new LastSalePriceResult(corrected is null
            ? new LastSalePrice(last.UnitPrice!.Value, last.PriceCurrency ?? CurrencyRules.Default, rate, unitId, date, quantity)
            : new LastSalePrice(
                BasePrice.InUnit(corrected.UnitPrice!.Value, factor), corrected.Currency, rate, unitId, date, quantity)));
    }
}
