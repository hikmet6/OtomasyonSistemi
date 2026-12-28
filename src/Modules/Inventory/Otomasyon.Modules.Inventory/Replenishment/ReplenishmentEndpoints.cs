using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Replenishment;

/// <summary>
/// İkmal Önerisi and Min Altı / Maks Üstü (T2-07): what to send from one location to another, and the cards outside their
/// levels. They only read; the transfer endpoints write.
/// </summary>
internal static class ReplenishmentEndpoints
{
    public static IServiceCollection AddReplenishment(this IServiceCollection services) =>
        services.AddScoped<ReplenishmentService>().AddScoped<IExportSource, MinMaxExportSource>();

    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.StockView);
        api.MapGet("/replenishment", SuggestAsync).RequireAuthorization(PermissionPolicy.For(TransferPermissions.Create), view);
        api.MapGet("/replenishment/levels", LevelsAsync).RequireAuthorization(view);
    }

    private static async Task<IResult> SuggestAsync(
        Guid sourceBranchId, Guid targetBranchId, string? q, ReplenishmentService replenishment, CancellationToken cancellationToken)
    {
        var (list, problem) = await replenishment.SuggestAsync(sourceBranchId, targetBranchId, q, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> LevelsAsync(
        Guid? branchId, string? kind, string? q, int? skip, int? take, ReplenishmentService replenishment, CancellationToken cancellationToken)
    {
        var (list, problem) = await replenishment.LevelsAsync(branchId, kind, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }
}
