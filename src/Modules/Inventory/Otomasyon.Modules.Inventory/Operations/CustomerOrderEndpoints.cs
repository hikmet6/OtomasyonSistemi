using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// The customer orders (T2-03; reservations since issue 11): open one of either type, add to it, list and read it, deliver
/// what lies in Gidecekler and Ayrılanlar or take it back, extend a reservation or turn it into an order; and of an order change the
/// quantities, the prices and the header, allocate what came in, cancel it.
/// </summary>
internal static class CustomerOrderEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);
        var create = PermissionPolicy.For(InventoryPermissions.ReservationsCreate);

        api.MapPost("/orders", CreateAsync).RequireAuthorization(create).PublishesOrder().PublishesFetch();
        api.MapPost("/orders/{id:guid}/lines", AddLinesAsync).RequireAuthorization(create).PublishesOrder();
        api.MapPut("/orders/{id:guid}", UpdateAsync).RequireAuthorization(create).PublishesOrder(changesAllocation: false).PublishesCutFetches();
        // Filling an empty price needs Create, changing one needs Price.Change (T2-04, K26): the service asks, line by line.
        api.MapPut("/orders/{id:guid}/prices", ChangePricesAsync)
            .RequireAuthorization(view)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.PriceView))
            .PublishesOrder(changesAllocation: false);
        api.MapPost("/orders/{id:guid}/convert", ConvertAsync).RequireAuthorization(create).PublishesOrder();
        api.MapPost("/orders/{id:guid}/allocate", AllocateAsync).RequireAuthorization(create).PublishesOrder();
        // More needs Create, less needs Cancel (K18): the service asks, line by line.
        api.MapPost("/orders/{id:guid}/quantities", ChangeQuantitiesAsync).RequireAuthorization(view).PublishesOrder().PublishesCutFetches();
        api.MapPost("/orders/{id:guid}/cancel", CancelAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsCancel))
            .PublishesOrder(closesPickList: true)
            .PublishesCutFetches();
        // "Depodan getir" and "İsteği geri çek" (T2-08, K9): no transfer permission is asked for; the service asks for the locations.
        api.MapPost("/orders/{id:guid}/fetches", FetchAsync).RequireAuthorization(create).PublishesOrder().PublishesFetch();
        api.MapPost("/orders/{id:guid}/fetches/{transferId:guid}/withdraw", WithdrawFetchAsync).RequireAuthorization(create).PublishesOrder().PublishesFetch();
        api.MapGet("/orders", ListAsync).RequireAuthorization(view);
        api.MapGet("/orders/outgoing", OutgoingAsync).RequireAuthorization(view);
        api.MapGet("/orders/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/orders/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/orders/{id:guid}/deliver", DeliverAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsDeliver))
            .PublishesOrder()
            .PublishesUnwantedFetches();
        api.MapPost("/orders/{id:guid}/return", ReturnAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsCancel))
            .PublishesOrder();
        api.MapPost("/orders/{id:guid}/extend", ExtendAsync)
            .RequireAuthorization(PermissionPolicy.For(InventoryPermissions.ReservationsExtend))
            .PublishesOrder(changesAllocation: false);
    }

    private static async Task<IResult> CreateAsync(CreateOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.CreateAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> AddLinesAsync(
        Guid id, AddOrderLinesRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.AddLinesAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> UpdateAsync(
        Guid id, UpdateOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.UpdateAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ChangePricesAsync(
        Guid id, ChangeOrderPricesRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.ChangePricesAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> OutgoingAsync(
        Guid? branchId, Guid? partyId, bool? includeReserved, string? q, int? skip, int? take, CustomerOrderService orders, CancellationToken cancellationToken)
    {
        var (page, problem) = await orders.OutgoingAsync(branchId, partyId, includeReserved ?? false, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> ConvertAsync(
        Guid id, ConvertOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.ConvertAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> AllocateAsync(
        Guid id, AllocateOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.AllocateAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ChangeQuantitiesAsync(
        Guid id, ChangeOrderQuantitiesRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.ChangeQuantitiesAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> CancelAsync(
        Guid id, CancelOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.CancelAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> FetchAsync(
        Guid id, FetchOrderRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.FetchAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> WithdrawFetchAsync(
        Guid id, Guid transferId, WithdrawFetchRequest request, CustomerOrderService orders, CancellationToken cancellationToken) =>
        (await orders.WithdrawFetchAsync(id, transferId, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ListAsync(
        Guid? branchId, Guid? partyId, CustomerOrderType? type, string? state, string? q, int? skip, int? take, CustomerOrderService orders,
        CancellationToken cancellationToken)
    {
        var (list, problem) = await orders.ListAsync(branchId, partyId, state, q, skip, take, cancellationToken, type);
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
