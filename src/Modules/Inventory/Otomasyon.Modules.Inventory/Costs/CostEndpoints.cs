using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Costs;

/// <summary>
/// A batch's purchase price (T2-01, K10): read it with its history, write it. Both behind the cost permission; which write
/// (fill an empty price, change a written one) is the service's rule. A write tells the open stock screens (a Stock signal
/// for the card at the locations where the batch came in).
/// </summary>
internal static class CostEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var cost = PermissionPolicy.For(InventoryPermissions.CostView);
        api.MapGet("/stock/batches/{batchId:guid}/cost", ReadAsync).RequireAuthorization(cost);
        api.MapPost("/stock/batches/{batchId:guid}/cost", WriteAsync).RequireAuthorization(cost);
    }

    private static async Task<IResult> ReadAsync(Guid batchId, CostService costs, CancellationToken cancellationToken)
    {
        var (detail, problem) = await costs.ReadAsync(batchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> WriteAsync(
        Guid batchId, SetBatchCostRequest request, CostService costs, HttpContext http, CancellationToken cancellationToken)
    {
        var (written, problem) = await costs.WriteAsync(batchId, request, cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        LiveFilters.Publish(http, new LiveSignal(LiveTopic.Stock, [written!.Detail.ProductId], [], written.BranchIds));
        return Results.Ok(written.Detail);
    }
}
