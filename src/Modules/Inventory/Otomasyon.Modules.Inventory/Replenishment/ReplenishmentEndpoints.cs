using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Replenishment;

/// <summary>İkmal Önerisi (T2-07): what to send from one location to another. It only reads; the transfer endpoints write.</summary>
internal static class ReplenishmentEndpoints
{
    public static IServiceCollection AddReplenishment(this IServiceCollection services) => services.AddScoped<ReplenishmentService>();

    public static void Map(IEndpointRouteBuilder api) =>
        api.MapGet("/replenishment", SuggestAsync)
            .RequireAuthorization(PermissionPolicy.For(TransferPermissions.Create), PermissionPolicy.For(InventoryPermissions.StockView));

    private static async Task<IResult> SuggestAsync(
        Guid sourceBranchId, Guid targetBranchId, string? q, ReplenishmentService replenishment, CancellationToken cancellationToken)
    {
        var (list, problem) = await replenishment.SuggestAsync(sourceBranchId, targetBranchId, q, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }
}
