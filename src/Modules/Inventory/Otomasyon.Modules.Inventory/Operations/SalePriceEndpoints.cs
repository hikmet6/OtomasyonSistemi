using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The price of a written sale (T2-04, K25): read it with its history, write it. Both behind the price permission; which write
/// (fill an empty price, change a written one) is the service's rule. A write tells the open screens (a Stock signal for the
/// card at the sale's location, without the price).
/// </summary>
internal static class SalePriceEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var price = PermissionPolicy.For(InventoryPermissions.PriceView);
        api.MapGet("/stock/movements/{movementId:guid}/sale-prices", StatesAsync).RequireAuthorization(price);
        api.MapGet("/stock/movements/{movementId:guid}/sale-price/{productId:guid}", ReadAsync).RequireAuthorization(price);
        api.MapPost("/stock/movements/{movementId:guid}/sale-price/{productId:guid}", WriteAsync).RequireAuthorization(price);
    }

    private static async Task<IResult> StatesAsync(Guid movementId, SalePriceService prices, CancellationToken cancellationToken)
    {
        var (states, problem) = await prices.StatesAsync(movementId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(states);
    }

    private static async Task<IResult> ReadAsync(Guid movementId, Guid productId, SalePriceService prices, CancellationToken cancellationToken)
    {
        var (detail, problem) = await prices.ReadAsync(movementId, productId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> WriteAsync(
        Guid movementId, Guid productId, SetSalePriceRequest request, SalePriceService prices, HttpContext http, CancellationToken cancellationToken)
    {
        var (written, problem) = await prices.WriteAsync(movementId, productId, request, cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        LiveFilters.Publish(http, new LiveSignal(LiveTopic.Stock, [productId], [], [written!.BranchId]));
        return Results.Ok(written.Detail);
    }
}
