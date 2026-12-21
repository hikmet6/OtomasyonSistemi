using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The stock reads over the browser's HTTP stack.</summary>
internal sealed class HttpStockClient(HttpClient http) : IStockClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<ProductStockDetail>> GetProductStockAsync(Guid productId) =>
        api.GetAsync<ProductStockDetail>($"api/stock/products/{productId}");

    public Task<ApiResult<IReadOnlyList<StockBranchSummary>>> GetStockBranchesAsync() => api.GetListAsync<StockBranchSummary>("api/stock/branches");

    public Task<ApiResult<BinContents>> GetBinContentsAsync(Guid binId, int skip, int take, CancellationToken cancellationToken = default) =>
        api.GetAsync<BinContents>($"api/stock/bins/{binId}/contents?skip={skip}&take={take}", cancellationToken);

    public Task<ApiResult<BatchCostDetail>> GetBatchCostAsync(Guid batchId) =>
        api.GetAsync<BatchCostDetail>($"api/stock/batches/{batchId}/cost", notFound: "Parti bulunamadı.");

    public Task<ApiResult<BatchCostDetail>> SetBatchCostAsync(Guid batchId, SetBatchCostRequest request) =>
        api.SendAsync<BatchCostDetail>(HttpMethod.Post, $"api/stock/batches/{batchId}/cost", request);
}
