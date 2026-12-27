using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The stock operations over the browser's HTTP stack.</summary>
internal sealed class HttpStockOperationsClient(HttpClient http) : IStockOperationsClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<StockOperationResult>> PostAsync(StockOperationKind kind, StockOperationRequest request) =>
        api.SendAsync<StockOperationResult>(HttpMethod.Post, StockOperationRoutes.Of(kind), request);

    public Task<ApiResult<ProductStockForm>> GetFormAsync(Guid productId, CancellationToken cancellationToken = default) =>
        api.GetAsync<ProductStockForm>($"api/stock/products/{productId}/form", cancellationToken, "Kart bulunamadı.");

    public Task<ApiResult<IReadOnlyList<PickSuggestionInfo>>> SuggestAsync(
        Guid productId, decimal quantity, Guid branchId, CancellationToken cancellationToken = default) =>
        api.GetAsync<IReadOnlyList<PickSuggestionInfo>>(
            $"api/stock/suggest?productId={productId}&quantity={quantity.ToString(CultureInfo.InvariantCulture)}&branchId={branchId}", cancellationToken);

    public Task<ApiResult<LastSalePriceResult>> GetLastSalePriceAsync(Guid partyId, Guid productId, CancellationToken cancellationToken = default) =>
        api.GetAsync<LastSalePriceResult>($"api/stock/last-sale-price?partyId={partyId}&productId={productId}", cancellationToken);

    public Task<ApiResult<SalePriceDetail>> GetSalePriceAsync(Guid movementId, Guid productId) =>
        api.GetAsync<SalePriceDetail>($"api/stock/movements/{movementId}/sale-price/{productId}", notFound: "Satış bulunamadı.");

    public Task<ApiResult<IReadOnlyList<SalePriceState>>> GetSalePriceStatesAsync(Guid movementId) =>
        api.GetAsync<IReadOnlyList<SalePriceState>>($"api/stock/movements/{movementId}/sale-prices", notFound: "Satış bulunamadı.");

    public Task<ApiResult<SalePriceDetail>> SetSalePriceAsync(Guid movementId, Guid productId, SetSalePriceRequest request) =>
        api.SendAsync<SalePriceDetail>(HttpMethod.Post, $"api/stock/movements/{movementId}/sale-price/{productId}", request);

    public Task<ApiResult<IReadOnlyList<StockReasonInfo>>> GetReasonsAsync(StockReasonScope? scope, bool includeInactive = false)
    {
        var parts = new List<string>();
        if (scope is { } only)
        {
            parts.Add($"scope={only}");
        }

        if (includeInactive)
        {
            parts.Add("includeInactive=true");
        }

        return api.GetListAsync<StockReasonInfo>(parts.Count == 0 ? "api/stock/reasons" : "api/stock/reasons?" + string.Join("&", parts));
    }

    public Task<ApiResult<StockReasonInfo>> CreateReasonAsync(SaveStockReasonRequest request) =>
        api.SendAsync<StockReasonInfo>(HttpMethod.Post, "api/stock/reasons", request);

    public Task<ApiResult<StockReasonInfo>> UpdateReasonAsync(Guid id, SaveStockReasonRequest request) =>
        api.SendAsync<StockReasonInfo>(HttpMethod.Put, $"api/stock/reasons/{id}", request);
}
