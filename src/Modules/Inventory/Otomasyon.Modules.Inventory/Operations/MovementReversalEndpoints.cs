using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Geri al (issue 15, K10) behind <see cref="InventoryPermissions.MovementsReverse"/>; <see cref="MovementReversalService"/> has its rules.</summary>
internal static class MovementReversalEndpoints
{
    public static void Map(IEndpointRouteBuilder api) =>
        api.MapPost("/stock/movements/{id:guid}/reverse", ReverseAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.MovementsReverse));

    private static async Task<IResult> ReverseAsync(
        Guid id, ReverseMovementRequest request, MovementReversalService reversals, HttpContext http, CancellationToken cancellationToken)
    {
        var (value, problem, signals) = await reversals.ReverseAsync(id, request, cancellationToken);
        foreach (var signal in signals)
        {
            LiveFilters.Publish(http, signal);
        }

        return problem is not null ? problem.ToHttp()
            : value is not null ? Results.Ok(value)
            : Results.Unauthorized();
    }
}
