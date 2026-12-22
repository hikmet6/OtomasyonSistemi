using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>Ayrılanlar (issue 11): open a reservation, add to it, list and read it, deliver it, cancel it, extend it.</summary>
internal static class CustomerOrderEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);
        var create = PermissionPolicy.For(InventoryPermissions.ReservationsCreate);

        api.MapPost("/orders", CreateAsync).RequireAuthorization(create).PublishesLive(LiveTopic.Reservations);
        api.MapPost("/orders/{id:guid}/lines", AddLinesAsync).RequireAuthorization(create).PublishesLive(LiveTopic.Reservations);
        api.MapGet("/orders", ListAsync).RequireAuthorization(view);
        api.MapGet("/orders/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/orders/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/orders/{id:guid}/deliver", DeliverAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsDeliver))
            .PublishesLive(LiveTopic.Reservations);
        api.MapPost("/orders/{id:guid}/return", ReturnAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsCancel))
            .PublishesLive(LiveTopic.Reservations);
        api.MapPost("/orders/{id:guid}/extend", ExtendAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsExtend))
            .PublishesLive(LiveTopic.Reservations);
    }

    private static async Task<IResult> CreateAsync(CreateOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.CreateAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> AddLinesAsync(
        Guid id, AddOrderLinesRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.AddLinesAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ListAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, int? skip, int? take, CustomerOrderService orders,
        CancellationToken cancellationToken)
    {
        var (list, problem) = await orders.ListAsync(branchId, partyId, state, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, CustomerOrderService orders, CancellationToken cancellationToken)
    {
        var (summary, problem) = await orders.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> DetailAsync(Guid id, CustomerOrderService orders, CancellationToken cancellationToken)
    {
        var (detail, problem) = await orders.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> DeliverAsync(
        Guid id, DeliverOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.DeliverAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ReturnAsync(
        Guid id, ReturnOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.ReturnAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ExtendAsync(
        Guid id, ExtendOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken)
    {
        var (detail, problem) = await orders.ExtendAsync(id, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }
}
