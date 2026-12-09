using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>Raf sayımı (issue 12): start, the blind reads, the lines, finish, review, approve, send back, cancel, the report.</summary>
internal static class CountEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.CountsView);
        var perform = PermissionPolicy.For(InventoryPermissions.CountsPerform);

        api.MapPost("/counts", StartAsync).RequireAuthorization(perform);
        api.MapGet("/counts", ListAsync).RequireAuthorization(view);
        api.MapGet("/counts/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/counts/uncounted", UncountedAsync).RequireAuthorization(view);
        api.MapGet("/counts/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/counts/{id:guid}/lines", AddLinesAsync).RequireAuthorization(perform);
        api.MapPut("/counts/{id:guid}/lines/{lineId:guid}", ChangeLineAsync).RequireAuthorization(perform);
        api.MapDelete("/counts/{id:guid}/lines/{lineId:guid}", DeleteLineAsync).RequireAuthorization(perform);
    }

    private static async Task<IResult> StartAsync(StartCountRequest request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem, created) = await counts.StartAsync(request, cancellationToken);
        return problem?.ToHttp() ?? (created ? Results.Created($"/api/counts/{detail!.Header.Id}", detail) : Results.Ok(detail));
    }

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? state, string? q, int? skip, int? take, CountService counts, CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.ListAsync(branchId, state, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, CountService counts, CancellationToken cancellationToken)
    {
        var (summary, problem) = await counts.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> UncountedAsync(
        Guid? branchId, int? olderThanDays, bool? includeEmpty, CountService counts, CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.UncountedAsync(branchId, olderThanDays, includeEmpty, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> AddLinesAsync(Guid id, AddCountLinesRequest request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.AddLinesAsync(id, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> ChangeLineAsync(
        Guid id, Guid lineId, ChangeCountLineRequest request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.ChangeLineAsync(id, lineId, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> DeleteLineAsync(Guid id, Guid lineId, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.DeleteLineAsync(id, lineId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> DetailAsync(Guid id, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }
}
