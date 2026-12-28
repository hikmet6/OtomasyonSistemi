using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The transfer API over the browser's HTTP stack.</summary>
internal sealed class HttpTransfersClient(HttpClient http) : ITransfersClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<TransferDetail>> OpenAsync(OpenTransferRequest request) =>
        api.SendAsync<TransferDetail>(HttpMethod.Post, "api/transfers", request);

    public Task<ApiResult<TransferPage>> ListAsync(TransferQuery query) => api.GetAsync<TransferPage>($"api/transfers?{query.ToQueryString()}");

    public Task<ApiResult<OutgoingTransferPage>> ListOutgoingAsync(OutgoingTransferQuery query) =>
        api.GetAsync<OutgoingTransferPage>($"api/transfers/outgoing?{query.ToQueryString()}");

    public Task<ApiResult<TransferSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<TransferSummary>(branchId is { } branch ? $"api/transfers/summary?branchId={branch}" : "api/transfers/summary");

    public Task<ApiResult<TransferDetail>> GetAsync(Guid id) => api.GetAsync<TransferDetail>($"api/transfers/{id}", notFound: "Transfer bulunamadı.");

    public Task<ApiResult<DispatchSlip>> GetSlipAsync(Guid id, Guid slipId) =>
        api.GetAsync<DispatchSlip>($"api/transfers/{id}/slips/{slipId}", notFound: "Sevk fişi bulunamadı.");

    public Task<ApiResult<TransferOperationResult>> ReturnAsync(Guid id, ReturnTransferRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/return", request);

    public Task<ApiResult<TransferOperationResult>> DispatchAsync(Guid id, DispatchTransferRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/dispatch", request);

    public Task<ApiResult<TransferOperationResult>> ReceiveAsync(Guid id, ReceiveTransferRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/receive", request);

    public Task<ApiResult<TransferOperationResult>> SendIncomingAsync(SendIncomingRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, "api/transfers/from-incoming", request);

    public Task<ApiResult<TransferOperationResult>> KeepAsync(Guid id, KeepTransferRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/keep", request);

    public Task<ApiResult<TransferOperationResult>> LoseAsync(Guid id, LoseTransferRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/lose", request);

    public Task<ApiResult<TransferDetail>> ReportSurplusAsync(Guid id, ReportSurplusRequest request) =>
        api.SendAsync<TransferDetail>(HttpMethod.Post, $"api/transfers/{id}/surpluses", request);

    public Task<ApiResult<TransferOperationResult>> AddSurplusAsync(Guid id, Guid surplusId, AddSurplusRequest request) =>
        api.SendAsync<TransferOperationResult>(HttpMethod.Post, $"api/transfers/{id}/surpluses/{surplusId}/add", request);

    public Task<ApiResult<TransferDetail>> RejectSurplusAsync(Guid id, Guid surplusId, RejectSurplusRequest request) =>
        api.SendAsync<TransferDetail>(HttpMethod.Post, $"api/transfers/{id}/surpluses/{surplusId}/reject", request);

    public Task<ApiResult<TransferDetail>> CancelAsync(Guid id, CancelTransferRequest request) =>
        api.SendAsync<TransferDetail>(HttpMethod.Post, $"api/transfers/{id}/cancel", request);
}
