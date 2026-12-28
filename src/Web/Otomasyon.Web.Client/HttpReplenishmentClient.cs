using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The replenishment API over the browser's HTTP stack.</summary>
internal sealed class HttpReplenishmentClient(HttpClient http) : IReplenishmentClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<MinMaxList>> GetLevelsAsync(MinMaxQuery query) => api.GetAsync<MinMaxList>($"api/replenishment/levels?{query.ToQueryString()}");
}
