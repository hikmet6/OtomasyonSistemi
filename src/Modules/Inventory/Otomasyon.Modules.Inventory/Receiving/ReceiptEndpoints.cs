using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Inventory.Receiving;

/// <summary>Mal kabul (T2-01): open, the list and the detail, the header, the lines, the control, the discrepancy decisions, cancel.</summary>
internal static class ReceiptEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(InventoryPermissions.ReceivingView);
        var perform = PermissionPolicy.For(InventoryPermissions.ReceivingPerform);
        var approve = PermissionPolicy.For(InventoryPermissions.ReceivingApprove);

        api.MapPost("/receipts", OpenAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Receiving);
        api.MapGet("/receipts", ListAsync).RequireAuthorization(view);
        api.MapGet("/receipts/lines", LinesAsync).RequireAuthorization(view);
        api.MapGet("/receipts/discrepancies", DiscrepanciesAsync).RequireAuthorization(view);
        api.MapGet("/receipts/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/receipts/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapPut("/receipts/{id:guid}", ChangeAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Receiving);
        api.MapPut("/receipts/{id:guid}/lines/{lineId:guid}", SaveLineAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Receiving);
        api.MapDelete("/receipts/{id:guid}/lines/{lineId:guid}", DeleteLineAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Receiving);
        api.MapPost("/receipts/{id:guid}/control", ControlAsync).RequireAuthorization(perform).PublishesLive(LiveTopic.Receiving);
        api.MapPost("/receipts/{id:guid}/discrepancies/{discrepancyId:guid}/decide", DecideAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Receiving);
        api.MapPost("/receipts/{id:guid}/discrepancies/{discrepancyId:guid}/returned", ReturnedAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Receiving);
        api.MapPost("/receipts/{id:guid}/discrepancies/{discrepancyId:guid}/withdraw", WithdrawAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Receiving);
        api.MapPost("/receipts/{id:guid}/discrepancies/{discrepancyId:guid}/undo", UndoAsync).RequireAuthorization(approve).PublishesLive(LiveTopic.Receiving);
        // Receiving.View guards the route; who may cancel which receipt (Kabul et: waiting, Onayla: controlled) is the handler's rule.
        api.MapPost("/receipts/{id:guid}/cancel", CancelAsync).RequireAuthorization(view).PublishesLive(LiveTopic.Receiving);
    }

    private static async Task<IResult> OpenAsync(OpenReceiptRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem, created) = await receipts.OpenAsync(request, cancellationToken);
        return problem?.ToHttp() ?? (created ? Results.Created($"/api/receipts/{detail!.Id}", detail) : Results.Ok(detail));
    }

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? state, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, string? q, int? skip, int? take,
        ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (list, problem) = await receipts.ListAsync(branchId, state, supplierId, from, to, productId, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> LinesAsync(
        Guid? branchId, string? state, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, string? q, int? skip, int? take,
        ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (list, problem) = await receipts.LinesAsync(branchId, state, supplierId, from, to, productId, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> DiscrepanciesAsync(
        Guid? branchId, string? state, DiscrepancyType? type, Guid? supplierId, DateOnly? from, DateOnly? to, Guid? productId, int? skip, int? take,
        ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (list, problem) = await receipts.DiscrepanciesAsync(branchId, state, type, supplierId, from, to, productId, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(list);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (summary, problem) = await receipts.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> DetailAsync(Guid id, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> ChangeAsync(Guid id, ChangeReceiptRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.ChangeAsync(id, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> SaveLineAsync(
        Guid id, Guid lineId, SaveReceiptLineRequest request, ReceiptService receipts, HttpContext http, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.SaveLineAsync(id, lineId, request, cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        PublishKontrolde(http, detail!, [request.ProductId]);
        return Results.Ok(detail);
    }

    private static async Task<IResult> DeleteLineAsync(Guid id, Guid lineId, ReceiptService receipts, HttpContext http, CancellationToken cancellationToken)
    {
        var (detail, problem, productId) = await receipts.DeleteLineAsync(id, lineId, cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        if (productId is { } removed)
        {
            PublishKontrolde(http, detail!, [removed]);
        }

        return Results.Ok(detail);
    }

    private static async Task<IResult> ControlAsync(Guid id, FinishControlRequest? request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.FinishControlAsync(id, request ?? new FinishControlRequest(null), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> DecideAsync(
        Guid id, Guid discrepancyId, DecideDiscrepancyRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.DecideAsync(id, discrepancyId, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> ReturnedAsync(
        Guid id, Guid discrepancyId, DiscrepancyStepRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.ReturnedAsync(id, discrepancyId, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> WithdrawAsync(
        Guid id, Guid discrepancyId, DiscrepancyStepRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.WithdrawAsync(id, discrepancyId, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> UndoAsync(
        Guid id, Guid discrepancyId, UndoDiscrepancyRequest request, ReceiptService receipts, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.UndoAsync(id, discrepancyId, request, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    // No body is the default request: a bare POST gets the Turkish answers, not the framework 400.
    private static async Task<IResult> CancelAsync(
        Guid id, CancelReceiptRequest? request, ReceiptService receipts, HttpContext http, CancellationToken cancellationToken)
    {
        var (detail, problem) = await receipts.CancelAsync(id, request ?? new CancelReceiptRequest(null), cancellationToken);
        if (problem is not null)
        {
            return problem.ToHttp();
        }

        // A controlled receipt's reversal sends Stock from the engine; one waiting for its control leaves Kontrolde here.
        if (detail!.ControlMovementId is null)
        {
            PublishKontrolde(http, detail, [.. detail.Lines.Select(l => l.ProductId).Distinct()]);
        }

        return Results.Ok(detail);
    }

    /// <summary>
    /// The lines of a receipt waiting for its control are Kontrolde on Stok Durumu (K15, ADR 0014): writing them posts no
    /// stock, so the engine sends nothing; the card and the location are sent here on the Stock topic.
    /// </summary>
    private static void PublishKontrolde(HttpContext http, ReceiptDetail receipt, IReadOnlyList<Guid> productIds)
    {
        if (productIds.Count > 0)
        {
            LiveFilters.Publish(http, new LiveSignal(LiveTopic.Stock, productIds, [], [receipt.BranchId]));
        }
    }
}
