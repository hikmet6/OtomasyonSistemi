using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>Toplama listeleri (T2-04): open a list for an order or a transfer, read and list them, pick its lines, close it.</summary>
internal static class PickListEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(PickListPermissions.View);
        var execute = PermissionPolicy.For(PickListPermissions.Execute);

        api.MapPost("/picking", OpenAsync).RequireAuthorization(execute).PublishesPicking();
        api.MapGet("/picking", ListAsync).RequireAuthorization(view);
        api.MapGet("/picking/lines", LinesAsync).RequireAuthorization(view);
        api.MapGet("/picking/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/picking/{id:guid}/pick", PickAsync).RequireAuthorization(execute).PublishesPicking();
        api.MapPost("/picking/{id:guid}/close", CloseAsync).RequireAuthorization(execute).PublishesPicking();
        api.MapPost("/picking/{id:guid}/misses", MarkMissingAsync).RequireAuthorization(execute).PublishesShelfMiss();
        api.MapPost("/picking/{id:guid}/misses/{missId:guid}/withdraw", WithdrawMissAsync).RequireAuthorization(execute).PublishesShelfMiss();
    }

    private static async Task<IResult> OpenAsync(OpenPickListRequest request, PickListService lists, CancellationToken cancellationToken) =>
        (await lists.OpenAsync(request, cancellationToken)).ToHttp(d => d.Header.Id);

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? state, Guid? orderId, string? q, int? skip, int? take, PickListService lists, CancellationToken cancellationToken)
    {
        var (page, problem) = await lists.ListAsync(new(branchId, state, orderId, q, skip, take), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> LinesAsync(
        Guid? branchId, string? state, Guid? orderId, string? q, int? skip, int? take, PickListService lists, CancellationToken cancellationToken)
    {
        var (page, problem) = await lists.LinesAsync(new(branchId, state, orderId, q, skip, take), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> DetailAsync(Guid id, PickListService lists, CancellationToken cancellationToken)
    {
        var (detail, problem) = await lists.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> PickAsync(Guid id, PickRequest request, PickListService lists, CancellationToken cancellationToken) =>
        (await lists.PickAsync(id, request, cancellationToken)).ToHttp(r => r.List.Header.Id);

    private static async Task<IResult> CloseAsync(Guid id, ClosePickListRequest request, PickListService lists, CancellationToken cancellationToken) =>
        (await lists.CloseAsync(id, request, cancellationToken)).ToHttp(d => d.Header.Id);

    private static async Task<IResult> MarkMissingAsync(Guid id, MarkMissingRequest request, PickListService lists, CancellationToken cancellationToken) =>
        (await lists.MarkMissingAsync(id, request, cancellationToken)).ToHttp(d => d.Header.Id);

    private static async Task<IResult> WithdrawMissAsync(Guid id, Guid missId, PickListService lists, CancellationToken cancellationToken) =>
        (await lists.WithdrawMissAsync(id, missId, cancellationToken)).ToHttp(d => d.Header.Id);
}
