using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Organization;

namespace Otomasyon.Web.Client;

/// <summary>The general rates of the Organization API over the browser's HTTP stack.</summary>
internal sealed class HttpGeneralRatesClient(HttpClient http) : IGeneralRatesClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IReadOnlyList<GeneralRateInfo>>> GetNewestAsync() => api.GetListAsync<GeneralRateInfo>("api/general-rates");

    public Task<ApiResult<GeneralRateInfo>> EnterAsync(EnterGeneralRateRequest request) =>
        api.SendAsync<GeneralRateInfo>(HttpMethod.Post, "api/general-rates", request);

    public Task<ApiResult<GeneralRateHistory>> GetHistoryAsync(int skip, int take) =>
        api.GetAsync<GeneralRateHistory>($"api/general-rates/history?skip={skip}&take={take}");
}
