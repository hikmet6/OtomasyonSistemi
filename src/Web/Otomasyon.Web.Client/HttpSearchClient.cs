using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Client;

/// <summary>The search API over the browser's HTTP stack.</summary>
internal sealed class HttpSearchClient(HttpClient http) : ISearchClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<SearchResponse>> SearchAsync(SearchQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<SearchResponse>($"api/search?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<SearchResolveResult>> ResolveAsync(string code, CancellationToken cancellationToken = default) =>
        api.GetAsync<SearchResolveResult>($"api/search/resolve?code={Uri.EscapeDataString(code.Trim())}", cancellationToken);

    public Task<ApiResult<ProductSummary>> GetProductAsync(Guid id) => api.GetAsync<ProductSummary>($"api/products/{id}");

    public Task<ApiResult<CurrentDeviceResponse>> GetCurrentDeviceAsync() => api.GetAsync<CurrentDeviceResponse>("api/devices/current");
}
