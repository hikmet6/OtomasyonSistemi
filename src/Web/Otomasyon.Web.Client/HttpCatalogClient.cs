using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Web.Ui.Catalog;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Client;

/// <summary>The Catalog API over the browser HTTP stack.</summary>
internal sealed class HttpCatalogClient(HttpClient http) : ICatalogClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<UnitSummary>>> GetUnitsAsync() => api.GetListAsync<UnitSummary>("api/units");

    public Task<ApiResult<UnitSummary>> CreateUnitAsync(SaveUnitRequest request) => api.SendAsync<UnitSummary>(HttpMethod.Post, "api/units", request);

    public Task<ApiResult<UnitSummary>> UpdateUnitAsync(Guid id, SaveUnitRequest request) => api.SendAsync<UnitSummary>(HttpMethod.Put, $"api/units/{id}", request);

    public Task<ApiResult<IReadOnlyList<BrandSummary>>> GetBrandsAsync() => api.GetListAsync<BrandSummary>("api/brands");

    public Task<ApiResult<BrandSummary>> CreateBrandAsync(SaveBrandRequest request) => api.SendAsync<BrandSummary>(HttpMethod.Post, "api/brands", request);

    public Task<ApiResult<BrandSummary>> UpdateBrandAsync(Guid id, SaveBrandRequest request) => api.SendAsync<BrandSummary>(HttpMethod.Put, $"api/brands/{id}", request);

    public Task<ApiResult<IReadOnlyList<CategorySummary>>> GetCategoriesAsync() => api.GetListAsync<CategorySummary>("api/categories");

    public Task<ApiResult<CategorySummary>> CreateCategoryAsync(SaveCategoryRequest request) => api.SendAsync<CategorySummary>(HttpMethod.Post, "api/categories", request);

    public Task<ApiResult<CategorySummary>> UpdateCategoryAsync(Guid id, SaveCategoryRequest request) => api.SendAsync<CategorySummary>(HttpMethod.Put, $"api/categories/{id}", request);

    public Task<ApiResult<IReadOnlyList<BaseCodeSummary>>> SearchBaseCodesAsync(
        string? query = null, Guid? categoryId = null, Guid? attributeId = null, decimal? min = null, decimal? max = null) =>
        api.GetListAsync<BaseCodeSummary>("api/base-codes" + Query(
            ("q", query), ("categoryId", categoryId?.ToString()), ("attributeId", attributeId?.ToString()),
            ("min", min?.ToString(CultureInfo.InvariantCulture)), ("max", max?.ToString(CultureInfo.InvariantCulture))));

    public Task<ApiResult<BaseCodeSummary>> CreateBaseCodeAsync(SaveBaseCodeRequest request) => api.SendAsync<BaseCodeSummary>(HttpMethod.Post, "api/base-codes", request);

    public Task<ApiResult<BaseCodeSummary>> UpdateBaseCodeAsync(Guid id, SaveBaseCodeRequest request) => api.SendAsync<BaseCodeSummary>(HttpMethod.Put, $"api/base-codes/{id}", request);

    public Task<ApiResult<IReadOnlyList<ProductSummary>>> SearchProductsAsync(string? query = null, Guid? categoryId = null, Guid? brandId = null) =>
        api.GetListAsync<ProductSummary>("api/products" + Query(("q", query), ("categoryId", categoryId?.ToString()), ("brandId", brandId?.ToString())));

    public Task<ApiResult<ProductSummary>> CreateProductAsync(SaveProductRequest request) => api.SendAsync<ProductSummary>(HttpMethod.Post, "api/products", request);

    public Task<ApiResult<ProductSummary>> UpdateProductAsync(Guid id, SaveProductRequest request) => api.SendAsync<ProductSummary>(HttpMethod.Put, $"api/products/{id}", request);

    private static string Query(params (string Name, string? Value)[] parameters)
    {
        var parts = parameters.Where(p => !string.IsNullOrWhiteSpace(p.Value)).Select(p => $"{p.Name}={Uri.EscapeDataString(p.Value!)}").ToList();
        return parts.Count == 0 ? string.Empty : "?" + string.Join("&", parts);
    }
}
