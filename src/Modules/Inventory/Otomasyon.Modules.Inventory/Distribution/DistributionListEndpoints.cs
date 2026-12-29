using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>
/// The distribution lists (T2-09, K7): made and closed by who delivers, read and printed by who sees the orders. Its orders are
/// delivered through the orders' own endpoint.
/// </summary>
internal static class DistributionListEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReservationsView);
        var deliver = PermissionPolicy.For(InventoryPermissions.ReservationsDeliver);
        var lists = api.MapGroup("/distribution-lists").RequireAuthorization(view);

        lists.MapGet("/", ListAsync);
        lists.MapGet("/{id:guid}", ReadAsync);
        lists.MapPost("/", CreateAsync).RequireAuthorization(deliver).PublishesDistributionList();
        lists.MapPost("/{id:guid}/close", CloseAsync).RequireAuthorization(deliver).PublishesDistributionList();
    }

    private static async Task<IResult> ListAsync(
        Guid? branchId, bool? open, string? code, Guid? partyId, int? skip, int? take, DistributionListService lists, CancellationToken cancellationToken)
    {
        var (page, problem) = await lists.ListAsync(new DistributionListService.Filter(branchId, open, code, partyId, skip, take), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> ReadAsync(Guid id, DistributionListService lists, CancellationToken cancellationToken) =>
        (await lists.ReadAsync(id, cancellationToken)).ToHttp();

    private static async Task<IResult> CreateAsync(
        CreateDistributionListRequest request, DistributionListService lists, CancellationToken cancellationToken) =>
        (await lists.CreateAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> CloseAsync(Guid id, DistributionListService lists, CancellationToken cancellationToken) =>
        (await lists.CloseAsync(id, cancellationToken)).ToHttp();
}
