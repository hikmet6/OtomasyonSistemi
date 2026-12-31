using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Tanımlar › Gerekçeler, and the reason lists of the stock forms (issue 11).</summary>
internal static class StockReasonEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var manage = PermissionPolicy.For(InventoryPermissions.ReasonsManage);

        api.MapGet("/stock/reasons", ListAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.StockView));
        api.MapPost("/stock/reasons", CreateAsync).RequireAuthorization(manage);
        api.MapPut("/stock/reasons/{id:guid}", UpdateAsync).RequireAuthorization(manage);
    }

    /// <summary>The reasons of a scope (all scopes when none), by sort order and then name; inactive ones only when asked (the forms never ask).</summary>
    internal static async Task<List<StockReasonInfo>> ReadAsync(
        StockReasonScope? scope, bool? includeInactive, InventoryDbContext db, CancellationToken cancellationToken)
    {
        var query = db.StockReasons.AsNoTracking();
        if (scope is { } only)
        {
            query = query.Where(r => r.Scope == only);
        }

        if (includeInactive != true)
        {
            query = query.Where(r => r.IsActive);
        }

        var rows = await query.OrderBy(r => r.Scope).ThenBy(r => r.SortOrder).ThenBy(r => r.Name).ToListAsync(cancellationToken);
        return rows.Select(StockReasonWriter.ToInfo).ToList();
    }

    private static async Task<IResult> ListAsync(StockReasonScope? scope, bool? includeInactive, InventoryDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ReadAsync(scope, includeInactive, db, cancellationToken));

    private static async Task<IResult> CreateAsync(SaveStockReasonRequest request, StockReasonWriter writer, CancellationToken cancellationToken)
    {
        var result = await writer.CreateAsync(request, cancellationToken);
        return result.Error is { } error
            ? error.ToHttp()
            : Results.Created($"/api/stock/reasons/{result.Value!.Id}", StockReasonWriter.ToInfo(result.Value));
    }

    private static async Task<IResult> UpdateAsync(Guid id, SaveStockReasonRequest request, StockReasonWriter writer, CancellationToken cancellationToken)
    {
        var result = await writer.UpdateAsync(id, request, cancellationToken);
        return result.Error is { } error ? error.ToHttp() : Results.Ok(StockReasonWriter.ToInfo(result.Value!));
    }
}
