using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Reporting.Movements;

namespace Otomasyon.Modules.Reporting;

/// <summary>
/// The report endpoints (issue 15). Hareket Geçmişi needs <see cref="InventoryPermissions.MovementsView"/>; every answer
/// keeps to the user's locations (K1). Read only: nothing here writes.
/// </summary>
internal static class ReportEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var movements = PermissionPolicy.For(InventoryPermissions.MovementsView);

        api.MapGet("/reports/movements", (HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.ListAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movements/users", (MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.UsersAsync(cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movements/{id:guid}", (Guid id, HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.DetailAsync(id, ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);
        api.MapGet("/reports/movement-lines", (HttpRequest request, MovementQueries queries, CancellationToken cancellationToken) =>
            AnswerAsync(() => queries.LinesAsync(ReportQuery.From(request), cancellationToken))).RequireAuthorization(movements);
    }

    private static async Task<IResult> AnswerAsync<T>(Func<Task<T>> read)
    {
        try
        {
            return Results.Ok(await read());
        }
        catch (ReportRefusedException refused)
        {
            return refused.ToHttp();
        }
    }
}
