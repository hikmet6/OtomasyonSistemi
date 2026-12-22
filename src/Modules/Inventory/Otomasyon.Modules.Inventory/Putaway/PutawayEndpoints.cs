using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Putaway;

/// <summary>Raflama listeleri (T2-02): what Gelenler holds, open a list, read and list them, shelve a line, close a list.</summary>
internal static class PutawayEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(PutawayPermissions.View);
        var perform = PermissionPolicy.For(PutawayPermissions.Perform);

        api.MapGet("/putaway/incoming", IncomingAsync).RequireAuthorization(view);
        api.MapPost("/putaway", OpenAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Putaway);
        api.MapGet("/putaway", ListAsync).RequireAuthorization(view);
        api.MapGet("/putaway/lines", LinesAsync).RequireAuthorization(view);
        api.MapGet("/putaway/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/putaway/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/putaway/{id:guid}/lines/{lineId:guid}/shelve", ShelveAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Putaway);
        api.MapPost("/putaway/{id:guid}/close", CloseAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Putaway);
    }

    private static async Task<IResult> IncomingAsync(
        Guid branchId, DocumentKind? sourceKind, Guid? sourceId, PutawayService putaway, CancellationToken cancellationToken)
    {
        var (goods, problem) = await putaway.IncomingAsync(branchId, sourceKind, sourceId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(goods);
    }

    private static async Task<IResult> OpenAsync(OpenPutawayRequest request, PutawayService putaway, CancellationToken cancellationToken) =>
        (await putaway.OpenAsync(request, cancellationToken)).ToHttp(d => d.Header.Id);

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? state, Guid? productId, string? q, int? skip, int? take, PutawayService putaway, CancellationToken cancellationToken)
    {
        var (page, problem) = await putaway.ListAsync(branchId, state, productId, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> LinesAsync(
        Guid? branchId, string? state, Guid? productId, string? q, int? skip, int? take, PutawayService putaway, CancellationToken cancellationToken)
    {
        var (page, problem) = await putaway.LinesAsync(branchId, state, productId, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, PutawayService putaway, CancellationToken cancellationToken)
    {
        var (summary, problem) = await putaway.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> DetailAsync(Guid id, PutawayService putaway, CancellationToken cancellationToken)
    {
        var (detail, problem) = await putaway.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> ShelveAsync(
        Guid id, Guid lineId, ShelveRequest request, PutawayService putaway, CancellationToken cancellationToken) =>
        (await putaway.ShelveAsync(id, lineId, request, cancellationToken)).ToHttp(r => r.List.Header.Id);

    private static async Task<IResult> CloseAsync(Guid id, ClosePutawayRequest request, PutawayService putaway, CancellationToken cancellationToken) =>
        (await putaway.CloseAsync(id, request, cancellationToken)).ToHttp(d => d.Header.Id);
}
