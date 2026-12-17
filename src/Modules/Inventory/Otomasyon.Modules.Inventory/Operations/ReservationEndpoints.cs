using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Ayrılanlar (issue 11): open a reservation, add to it, list and read it, deliver it, cancel it, extend it.</summary>
internal static class ReservationEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);
        var create = PermissionPolicy.For(InventoryPermissions.ReservationsCreate);

        api.MapPost("/reservations", CreateAsync).RequireAuthorization(create).PublishesLive(LiveTopic.Reservations);
        api.MapPost("/reservations/{id:guid}/lines", AddLinesAsync).RequireAuthorization(create).PublishesLive(LiveTopic.Reservations);
        api.MapGet("/reservations", ListAsync).RequireAuthorization(view);
        api.MapGet("/reservations/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/reservations/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/reservations/{id:guid}/deliver", DeliverAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsDeliver))
            .PublishesLive(LiveTopic.Reservations);
        api.MapPost("/reservations/{id:guid}/cancel", CancelAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsCancel))
            .PublishesLive(LiveTopic.Reservations);
        api.MapPost("/reservations/{id:guid}/extend", ExtendAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsExtend))
            .PublishesLive(LiveTopic.Reservations);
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

    private static async Task<IResult> DeliverAsync(
        Guid id, DeliverReservationRequest request, ReservationService reservations, CancellationToken cancellationToken) =>
        (await reservations.DeliverAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> CancelAsync(
        Guid id, CancelReservationRequest request, ReservationService reservations, CancellationToken cancellationToken) =>
        (await reservations.CancelAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ExtendAsync(
        Guid id, ExtendReservationRequest request, ReservationService reservations, CancellationToken cancellationToken)
    {
        var (detail, problem) = await reservations.ExtendAsync(id, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }
}
