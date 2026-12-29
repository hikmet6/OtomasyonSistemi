using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Counts;

/// <summary>The full count of a location (Tam sayım, T2-10): begun and ended by who approves counts, read by who sees them.</summary>
internal static class CountRoundEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.CountsView);
        var approve = PermissionPolicy.For(InventoryPermissions.CountsApprove);
        var rounds = api.MapGroup("/count-rounds").RequireAuthorization(view);

        rounds.MapGet("/", ListAsync);
        rounds.MapGet("/{id:guid}", ReadAsync);
        rounds.MapPost("/", StartAsync).RequireAuthorization(approve).PublishesCountRound();
        rounds.MapPost("/{id:guid}/close", CloseAsync).RequireAuthorization(approve).PublishesCountRound();
    }

    private static async Task<IResult> ListAsync(Guid? branchId, int? skip, int? take, CountRoundService rounds, CancellationToken cancellationToken)
    {
        var (page, problem) = await rounds.ListAsync(branchId, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> ReadAsync(Guid id, CountRoundService rounds, CancellationToken cancellationToken) =>
        (await rounds.ReadAsync(id, cancellationToken)).ToHttp();

    private static async Task<IResult> StartAsync(StartCountRoundRequest request, CountRoundService rounds, CancellationToken cancellationToken) =>
        (await rounds.StartAsync(request, cancellationToken)).ToHttp();

    // No body is the default request, as with the counts: a bare POST gets the Turkish answers, not the framework's 400.
    private static async Task<IResult> CloseAsync(Guid id, CloseCountRoundRequest? request, CountRoundService rounds, CancellationToken cancellationToken) =>
        (await rounds.CloseAsync(id, request?.ConfirmUncounted ?? false, cancellationToken)).ToHttp();
}
