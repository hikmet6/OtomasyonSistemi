using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The Inventory API over the browser's HTTP stack.</summary>
internal sealed class HttpInventoryClient(HttpClient http) : IInventoryClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<BinBranchSummary>>> GetBinBranchesAsync() => api.GetListAsync<BinBranchSummary>("api/bins/branches");

    public Task<ApiResult<IReadOnlyList<BinInfo>>> GetBinsAsync(Guid branchId) => api.GetListAsync<BinInfo>($"api/branches/{branchId}/bins");

    public Task<ApiResult<IReadOnlyList<BinInfo>>> SearchShelvesAsync(Guid branchId, string? query, bool? isActive, string? prefix) =>
        api.GetListAsync<BinInfo>($"api/branches/{branchId}/bins?kind={BinKind.Shelf}"
            + (string.IsNullOrWhiteSpace(query) ? string.Empty : $"&q={Uri.EscapeDataString(query.Trim())}")
            + (isActive is { } active ? $"&isActive={active}" : string.Empty)
            + (string.IsNullOrEmpty(prefix) ? string.Empty : $"&prefix={Uri.EscapeDataString(prefix)}"));

    public Task<ApiResult<BinInfo>> ResolveBinAsync(string label, CancellationToken cancellationToken = default) =>
        api.GetAsync<BinInfo>($"api/bins/resolve?label={Uri.EscapeDataString(label.Trim())}", cancellationToken, notFound: $"Raf bulunamadı: {label.Trim()}");

    public Task<ApiResult<BinInfo>> CreateBinAsync(Guid branchId, CreateBinRequest request) =>
        api.SendAsync<BinInfo>(HttpMethod.Post, $"api/branches/{branchId}/bins", request);

    public Task<ApiResult<BinInfo>> UpdateBinAsync(Guid id, UpdateBinRequest request) =>
        api.SendAsync<BinInfo>(HttpMethod.Put, $"api/bins/{id}", request);

    public Task<ApiResult> DeleteBinAsync(Guid id) => api.DeleteAsync($"api/bins/{id}");

    public Task<ApiResult<BinBatchResult>> CreateBinsAsync(Guid branchId, BinBatchRequest request) =>
        api.SendAsync<BinBatchResult>(HttpMethod.Post, $"api/branches/{branchId}/bins/batch", request);

    public Task<ApiResult<List<BinLabelInfo>>> GetLabelsAsync(BinLabelRequest request) =>
        api.SendAsync<List<BinLabelInfo>>(HttpMethod.Post, "api/bins/labels", request);

    public Task<ApiResult<IReadOnlyList<StorageConditionInfo>>> GetStorageConditionsAsync() =>
        api.GetListAsync<StorageConditionInfo>("api/stock/conditions");

    public Task<ApiResult<StorageConditionInfo>> CreateStorageConditionAsync(SaveStorageConditionRequest request) =>
        api.SendAsync<StorageConditionInfo>(HttpMethod.Post, "api/stock/conditions", request);

    public Task<ApiResult<StorageConditionInfo>> UpdateStorageConditionAsync(Guid id, SaveStorageConditionRequest request) =>
        api.SendAsync<StorageConditionInfo>(HttpMethod.Put, $"api/stock/conditions/{id}", request);
}
