using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.PutBacks;

/// <summary>
/// "Rafa geri alınacak" (T2-09): what lies in the areas of documents that do not want it any more. Goods are put back through the
/// return of the order or the transfer; the list only names them.
/// </summary>
internal static class PutBackEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);

        api.MapGet("/put-back", ListAsync).RequireAuthorization(view);
        api.MapGet("/put-back/summary", SummaryAsync).RequireAuthorization(view);
    }

    private static async Task<IResult> ListAsync(Guid? branchId, PutBackService putBacks, CancellationToken cancellationToken)
    {
        var (list, problem) = await putBacks.ListAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, PutBackService putBacks, CancellationToken cancellationToken)
    {
        var (summary, problem) = await putBacks.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }
}
