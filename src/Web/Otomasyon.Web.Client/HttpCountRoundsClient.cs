using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The full count API over the browser's HTTP stack.</summary>
internal sealed class HttpCountRoundsClient(HttpClient http) : ICountRoundsClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<CountRoundPage>> ListAsync(CountRoundQuery query) =>
        api.GetAsync<CountRoundPage>($"api/count-rounds?{query.ToQueryString()}");

    public Task<ApiResult<CountRoundDetail>> GetAsync(Guid id) =>
        api.GetAsync<CountRoundDetail>($"api/count-rounds/{id}", notFound: "Tam sayım bulunamadı.");

    public Task<ApiResult<CountRoundDetail>> StartAsync(StartCountRoundRequest request) =>
        api.SendAsync<CountRoundDetail>(HttpMethod.Post, "api/count-rounds", request);

    public Task<ApiResult<CountRoundDetail>> CloseAsync(Guid id, CloseCountRoundRequest request) =>
        api.SendAsync<CountRoundDetail>(HttpMethod.Post, $"api/count-rounds/{id}/close", request);
}
