using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>Tanımlar › Muhafaza Durumları.</summary>
internal static class StorageConditionEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.StockView);
        var manage = PermissionPolicy.For(InventoryPermissions.StorageConditionsManage);

        api.MapGet("/stock/conditions", ListAsync).RequireAuthorization(view);
        api.MapPost("/stock/conditions", CreateAsync).RequireAuthorization(manage);
        api.MapPut("/stock/conditions/{id:guid}", UpdateAsync).RequireAuthorization(manage);
    }

    /// <summary>The conditions in consumption order (priority, then "Belirtilmemiş" last among equals, then name); inactive ones too unless asked otherwise.</summary>
    internal static async Task<List<StorageConditionInfo>> ReadAsync(bool? includeInactive, InventoryDbContext db, CancellationToken cancellationToken)
    {
        var query = db.StorageConditions.AsNoTracking();
        if (includeInactive == false)
        {
            query = query.Where(c => c.IsActive);
        }

        var rows = await query.OrderBy(c => c.Priority).ThenBy(c => c.IsUnspecified).ThenBy(c => c.Name).ToListAsync(cancellationToken);
        return rows.Select(StorageConditionWriter.ToInfo).ToList();
    }

    private static async Task<IResult> ListAsync(bool? includeInactive, InventoryDbContext db, CancellationToken cancellationToken) =>
        Results.Ok(await ReadAsync(includeInactive, db, cancellationToken));

    private static async Task<IResult> CreateAsync(
        SaveStorageConditionRequest request, StorageConditionWriter writer, CancellationToken cancellationToken)
    {
        var result = await writer.CreateAsync(request, cancellationToken);
        return result.Error is { } error
            ? error.ToHttp()
            : Results.Created($"/api/stock/conditions/{result.Value!.Id}", StorageConditionWriter.ToInfo(result.Value));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, SaveStorageConditionRequest request, StorageConditionWriter writer, CancellationToken cancellationToken)
    {
        var result = await writer.UpdateAsync(id, request, cancellationToken);
        return result.Error is { } error ? error.ToHttp() : Results.Ok(StorageConditionWriter.ToInfo(result.Value!));
    }
}
