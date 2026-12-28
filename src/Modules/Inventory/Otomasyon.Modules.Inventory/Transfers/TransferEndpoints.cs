using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// Transferler (T2-06): open one, send what lies in Gelenler on, list and read them, take picked goods back to a shelf, send them, take them over, decide on
/// those that did not arrive, report goods nobody sent and decide on them, cancel one, read a dispatch slip.
/// </summary>
internal static class TransferEndpoints
{
    public static void Map(IEndpointRouteBuilder api)
    {
        var view = PermissionPolicy.For(TransferPermissions.View);
        var create = PermissionPolicy.For(TransferPermissions.Create);
        var receive = PermissionPolicy.For(TransferPermissions.Receive);
        var resolve = PermissionPolicy.For(TransferPermissions.Resolve);

        api.MapPost("/transfers", OpenAsync).RequireAuthorization(create).PublishesTransfer();
        api.MapPost("/transfers/from-incoming", SendIncomingAsync).RequireAuthorization(create).PublishesTransfer();
        api.MapGet("/transfers", ListAsync).RequireAuthorization(view);
        api.MapGet("/transfers/outgoing", OutgoingAsync).RequireAuthorization(view);
        api.MapGet("/transfers/summary", SummaryAsync).RequireAuthorization(view);
        api.MapGet("/transfers/{id:guid}", DetailAsync).RequireAuthorization(view);
        api.MapGet("/transfers/{id:guid}/slips/{slipId:guid}", SlipAsync).RequireAuthorization(view);
        api.MapPost("/transfers/{id:guid}/return", ReturnAsync).RequireAuthorization(create).PublishesTransfer(changesPicking: true);
        api.MapPost("/transfers/{id:guid}/dispatch", DispatchAsync).RequireAuthorization(create).PublishesTransfer(changesPicking: true);
        api.MapPost("/transfers/{id:guid}/receive", ReceiveAsync).RequireAuthorization(receive).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/keep", KeepAsync).RequireAuthorization(resolve).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/lose", LoseAsync).RequireAuthorization(resolve).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/surpluses", ReportSurplusAsync).RequireAuthorization(receive).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/surpluses/{surplusId:guid}/add", AddSurplusAsync).RequireAuthorization(resolve).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/surpluses/{surplusId:guid}/reject", RejectSurplusAsync).RequireAuthorization(resolve).PublishesTransfer();
        api.MapPost("/transfers/{id:guid}/cancel", CancelAsync).RequireAuthorization(create).PublishesTransfer(changesPicking: true);
    }

    private static async Task<IResult> OpenAsync(OpenTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.OpenAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> SendIncomingAsync(SendIncomingRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.SendIncomingAsync(request, cancellationToken)).ToHttp();

    private static async Task<IResult> ListAsync(
        Guid? branchId, string? direction, string? state, string? q, int? skip, int? take, TransferService transfers, CancellationToken cancellationToken)
    {
        var (page, problem) = await transfers.ListAsync(new(branchId, direction, state, q, skip, take), cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> DetailAsync(Guid id, TransferService transfers, CancellationToken cancellationToken)
    {
        var (detail, problem) = await transfers.DetailAsync(id, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(detail);
    }

    private static async Task<IResult> SlipAsync(Guid id, Guid slipId, TransferService transfers, CancellationToken cancellationToken)
    {
        var (slip, problem) = await transfers.SlipAsync(id, slipId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(slip);
    }

    private static async Task<IResult> OutgoingAsync(
        Guid? branchId, string? q, int? skip, int? take, TransferService transfers, CancellationToken cancellationToken)
    {
        var (page, problem) = await transfers.OutgoingAsync(branchId, q, skip, take, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(page);
    }

    private static async Task<IResult> SummaryAsync(Guid? branchId, TransferService transfers, CancellationToken cancellationToken)
    {
        var (summary, problem) = await transfers.SummaryAsync(branchId, cancellationToken);
        return problem?.ToHttp() ?? Results.Ok(summary);
    }

    private static async Task<IResult> ReturnAsync(Guid id, ReturnTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.ReturnAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> DispatchAsync(
        Guid id, DispatchTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.DispatchAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ReceiveAsync(Guid id, ReceiveTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.ReceiveAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> KeepAsync(Guid id, KeepTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.KeepAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> LoseAsync(Guid id, LoseTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.LoseAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> ReportSurplusAsync(Guid id, ReportSurplusRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.ReportSurplusAsync(id, request, cancellationToken)).ToHttp();

    private static async Task<IResult> AddSurplusAsync(
        Guid id, Guid surplusId, AddSurplusRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.AddSurplusAsync(id, surplusId, request, cancellationToken)).ToHttp();

    private static async Task<IResult> RejectSurplusAsync(
        Guid id, Guid surplusId, RejectSurplusRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.RejectSurplusAsync(id, surplusId, request, cancellationToken)).ToHttp();

    private static async Task<IResult> CancelAsync(Guid id, CancelTransferRequest request, TransferService transfers, CancellationToken cancellationToken) =>
        (await transfers.CancelAsync(id, request, cancellationToken)).ToHttp();
}
