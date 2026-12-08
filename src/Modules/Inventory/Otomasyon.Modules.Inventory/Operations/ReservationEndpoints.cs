using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Ayrılanlar (issue 11): open a reservation, add to it, list and read it.</summary>
internal static class ReservationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);
        var create = PermissionPolicy.For(InventoryPermissions.ReservationsCreate);

        api.MapPost("/reservations", CreateAsync).RequireAuthorization(create);
        api.MapPost("/reservations/{id:guid}/lines", AddLinesAsync).RequireAuthorization(create);
        api.MapGet("/reservations", ListAsync).RequireAuthorization(view);
        api.MapGet("/reservations/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/reservations/{id:guid}", DetailAsync).RequireAuthorization(view);
    }

    private static async Task<IResult> CreateAsync(CreateReservationRequest request, ReservationService reservations, CancellationToken cancellationToken) =>
        (await reservations.CreateAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> AddLinesAsync(
        Guid id, AddReservationLinesRequest request, ReservationService reservations, CancellationToken cancellationToken) =>
        (await reservations.AddLinesAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ListAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, int? skip, int? take, ReservationService reservations,
        CancellationToken cancellationToken)
    {
        var (list, problem) = await reservations.ListAsync(branchId, partyId, state, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, ReservationService reservations, CancellationToken cancellationToken)
    {
        var (summary, problem) = await reservations.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> DetailAsync(Guid id, ReservationService reservations, CancellationToken cancellationToken)
    {
        var (detail, problem) = await reservations.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }
}
