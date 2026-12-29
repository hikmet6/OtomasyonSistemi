using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The distribution list API over the browser's HTTP stack.</summary>
internal sealed class HttpDistributionListsClient(HttpClient http) : IDistributionListsClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<DistributionListPage>> ListAsync(DistributionListQuery query) =>
        api.GetAsync<DistributionListPage>($"api/distribution-lists?{query.ToQueryString()}");

    public Task<ApiResult<DistributionListDetail>> GetAsync(Guid id) =>
        api.GetAsync<DistributionListDetail>($"api/distribution-lists/{id}", notFound: "Dağıtım listesi bulunamadı.");

    public Task<ApiResult<DistributionListDetail>> CreateAsync(CreateDistributionListRequest request) =>
        api.SendAsync<DistributionListDetail>(HttpMethod.Post, "api/distribution-lists", request);

    public Task<ApiResult<DistributionListDetail>> CloseAsync(Guid id) =>
        api.SendAsync<DistributionListDetail>(HttpMethod.Post, $"api/distribution-lists/{id}/close", new { });
}
