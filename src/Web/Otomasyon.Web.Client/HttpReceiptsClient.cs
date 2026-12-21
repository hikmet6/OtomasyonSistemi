using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The goods receipt API over the browser's HTTP stack.</summary>
internal sealed class HttpReceiptsClient(HttpClient http) : IReceiptsClient
{
    private const string NotFound = "Mal kabul bulunamadı.";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<ReceiptDetail>> OpenAsync(OpenReceiptRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, "api/receipts", request);

    public Task<ApiResult<ReceiptList>> ListAsync(ReceiptListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<ReceiptList>($"api/receipts?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<ReceiptLineList>> ListLinesAsync(ReceiptListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<ReceiptLineList>($"api/receipts/lines?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<ReceiptSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<ReceiptSummary>(branchId is { } branch ? $"api/receipts/summary?branchId={branch}" : "api/receipts/summary");

    public Task<ApiResult<ReceiptDetail>> GetAsync(Guid id) =>
        api.GetAsync<ReceiptDetail>($"api/receipts/{id}", notFound: NotFound);

    public Task<ApiResult<ReceiptDetail>> ChangeAsync(Guid id, ChangeReceiptRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Put, $"api/receipts/{id}", request);

    public Task<ApiResult<ReceiptDetail>> SaveLineAsync(Guid id, Guid lineId, SaveReceiptLineRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Put, $"api/receipts/{id}/lines/{lineId}", request);

    public Task<ApiResult<ReceiptDetail>> DeleteLineAsync(Guid id, Guid lineId) =>
        api.DeleteAsync<ReceiptDetail>($"api/receipts/{id}/lines/{lineId}");

    public Task<ApiResult<ReceiptDetail>> ControlAsync(Guid id, FinishControlRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/control", request);

    public Task<ApiResult<ReceiptDetail>> CancelAsync(Guid id, CancelReceiptRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/cancel", request);

    public Task<ApiResult<ReceiptDetail>> DecideAsync(Guid id, Guid discrepancyId, DecideDiscrepancyRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/discrepancies/{discrepancyId}/decide", request);

    public Task<ApiResult<ReceiptDetail>> ReturnedAsync(Guid id, Guid discrepancyId, DiscrepancyStepRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/discrepancies/{discrepancyId}/returned", request);

    public Task<ApiResult<ReceiptDetail>> WithdrawAsync(Guid id, Guid discrepancyId, DiscrepancyStepRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/discrepancies/{discrepancyId}/withdraw", request);

    public Task<ApiResult<ReceiptDetail>> UndoAsync(Guid id, Guid discrepancyId, UndoDiscrepancyRequest request) =>
        api.SendAsync<ReceiptDetail>(HttpMethod.Post, $"api/receipts/{id}/discrepancies/{discrepancyId}/undo", request);

    public Task<ApiResult<DiscrepancyList>> GetDiscrepanciesAsync(DiscrepancyQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<DiscrepancyList>($"api/receipts/discrepancies?{query.ToQueryString()}", cancellationToken);
}
