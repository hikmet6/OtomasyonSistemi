using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>Raf sayımı (issue 12): start, the blind reads, the lines, finish, review, approve, send back, cancel, the report.</summary>
internal static class CountEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.CountsView);
        var perform = PermissionPolicy.For(InventoryPermissions.CountsPerform);
        var approve = PermissionPolicy.For(InventoryPermissions.CountsApprove);

        api.MapPost("/counts", StartAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Counts);
        api.MapGet("/counts", ListAsync).RequireAuthorization(view);
        api.MapGet("/counts/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/counts/uncounted", UncountedAsync).RequireAuthorization(view);
        api.MapGet("/counts/tasks", TasksAsync).RequireAuthorization(view);
        api.MapGet("/counts/differences", DifferencesAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.CountsDifferences));
        api.MapGet("/counts/missing", MissingAsync).RequireAuthorization(PermissionPolicy.For(InventoryPermissions.CountsDifferences));
        api.MapGet("/counts/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPost("/counts/{id:guid}/lines", AddLinesAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Counts);
        api.MapPut("/counts/{id:guid}/lines/{lineId:guid}", ChangeLineAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Counts);
        api.MapDelete("/counts/{id:guid}/lines/{lineId:guid}", DeleteLineAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Counts);
        api.MapPost("/counts/{id:guid}/submit", SubmitAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Counts);
        api.MapGet("/counts/{id:guid}/review", ReviewAsync).RequireAuthorization(approve);
        api.MapPost("/counts/{id:guid}/approve", ApproveAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Counts);
        api.MapPost("/counts/{id:guid}/return", ReturnAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Counts);
        // Counts.View guards the route; who may cancel which count (Say: counting, Farkı onayla: also waiting) is the handler's rule.
        api.MapPost("/counts/{id:guid}/cancel", CancelAsync).RequireAuthorization(view).PublishesLive(LiveTopic.Counts);
    }

    private static async Task<IResult> StartAsync(StartCountRequest request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem, created) = await counts.StartAsync(request, cancellationToken);
        return problem?.ToHttp() ?? (created ? Results.Created($"/api/counts/{detail!.Header.Id}", detail) : Results.Ok(detail));
    }

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? state, string? q, Guid? binId, int? skip, int? take, CountService counts, CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.ListAsync(branchId, state, q, binId, skip, take, cancellationToken);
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

    private static async Task<IResult> TasksAsync(Guid? branchId, int? skip, int? take, CountService counts, CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.TasksAsync(branchId, skip, take, cancellationToken);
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

    // No body is the default request (review 12, platform N4): a bare POST gets the Turkish answers, not the framework 400.
    private static async Task<IResult> SubmitAsync(Guid id, SubmitCountRequest? request, CountService counts, HttpContext http, CancellationToken cancellationToken)
    {
        var (result, problem) = await counts.SubmitAsync(id, request ?? new SubmitCountRequest(), cancellationToken);
        LiveFilters.PublishClosedTask(http, counts.TaskClosedAt);
        return problem?.ToHttp() ?? Results.Ok(result);
    }

    private static async Task<IResult> ReviewAsync(Guid id, CountService counts, CancellationToken cancellationToken)
    {
        var (review, problem) = await counts.ReviewAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(review);
    }

    private static async Task<IResult> ApproveAsync(Guid id, ApproveCountRequest request, CountService counts, HttpContext http, CancellationToken cancellationToken)
    {
        var (result, problem) = await counts.ApproveAsync(id, request, cancellationToken);
        LiveFilters.PublishClosedTask(http, counts.TaskClosedAt);
        return problem?.ToHttp() ?? Results.Ok(result);
    }

    private static async Task<IResult> ReturnAsync(Guid id, ReturnCountRequest? request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.ReturnAsync(id, request ?? new ReturnCountRequest(string.Empty), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> CancelAsync(Guid id, CancelCountRequest? request, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.CancelAsync(id, request ?? new CancelCountRequest(), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> DifferencesAsync(
        Guid? branchId, DateOnly? from, DateOnly? to, Guid? productId, Guid? binId, int? skip, int? take, CountService counts,
        CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.DifferencesAsync(branchId, from, to, productId, binId, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> MissingAsync(
        Guid? branchId, DateOnly? from, DateOnly? to, Guid? productId, Guid? binId, string? state, int? skip, int? take, CountService counts,
        CancellationToken cancellationToken)
    {
        var (list, problem) = await counts.MissingAsync(branchId, from, to, productId, binId, state, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> DetailAsync(Guid id, CountService counts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await counts.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }
}
