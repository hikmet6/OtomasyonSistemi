using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The write endpoints of the stock forms (issue 11, "Uç tablosu"): one handler, steered by each operation's row in
/// <see cref="OperationRules"/>, behind the operation's own permission. Location access is the engine's check (403).
/// </summary>
internal static class StockOperationEndpoints
{
    /// <summary>The route of each operation the stock forms post (reservations have their own endpoints).</summary>
    public static readonly IReadOnlyList<(string Route, StockOperation Operation)> Routes =
    [
        ("/stock/entries", StockOperation.Entry),
        ("/stock/entries/adjustments", StockOperation.Adjustment),
        ("/stock/sales", StockOperation.Sale),
        ("/stock/waste", StockOperation.Waste),
        ("/stock/internal-use", StockOperation.InternalUse),
        ("/stock/moves", StockOperation.Move),
        ("/stock/corrections", StockOperation.Correction),
        ("/stock/condition-changes", StockOperation.ConditionChange),
        ("/stock/damaged", StockOperation.MarkDamaged),
        ("/stock/damaged/restore", StockOperation.Restore),
    ];

    public static void Map(IEndpointRouteBuilder api)
    {
        foreach (var (route, operation) in Routes)
        {
            api.MapPost(route, (StockOperationRequest request, StockOperations operations, CancellationToken cancellationToken) =>
                    RunAsync(operation, request, operations, cancellationToken))
                .RequireAuthorization(PermissionPolicy.For(OperationRules.For(operation).Permission));
        }

        api.MapGet("/stock/products/{productId:guid}/form", FormAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.StockView));
    }

    private static async Task<IResult> RunAsync(
        StockOperation operation, StockOperationRequest request, StockOperations operations, CancellationToken cancellationToken) =>
        (await operations.RunAsync(operation, request, cancellationToken)).ToHttp();

    /// <summary>What a form needs to know about a card: its units with their factors, and whether a fraction, a condition and a lot apply.</summary>
    private static async Task<IResult> FormAsync(Guid productId, IProductCatalog catalog, CancellationToken cancellationToken)
    {
        if (await catalog.FindAsync(productId, cancellationToken) is not { } product)
        {
            return Results.NotFound();
        }

        var units = await catalog.GetUnitsAsync(productId, cancellationToken);
        var baseUnit = units.FirstOrDefault(u => u.IsBase);
        return Results.Ok(new ProductStockForm(
            product.Id,
            product.InternalCode,
            product.Designation,
            product.IsActive,
            product.BaseUnitId,
            baseUnit?.Name ?? string.Empty,
            product.BaseUnitAllowsFraction,
            [.. units.Where(u => !u.IsBase).Select(u => new ProductFormUnit(u.UnitId, u.Name, u.Factor))],
            product.TracksStorageCondition,
            product.AllowsLotNumber));
    }
}
