using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The pick list API over the browser's HTTP stack.</summary>
internal sealed class HttpPickingClient(HttpClient http) : IPickingClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<PickListDetail>> OpenAsync(OpenPickListRequest request) =>
        api.SendAsync<PickListDetail>(HttpMethod.Post, "api/picking", request);

    public Task<ApiResult<PickListPage>> ListAsync(PickListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<PickListPage>($"api/picking?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<PickListLinePage>> ListLinesAsync(PickListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<PickListLinePage>($"api/picking/lines?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<PickListDetail>> GetAsync(Guid id) =>
        api.GetAsync<PickListDetail>($"api/picking/{id}", notFound: "Toplama listesi bulunamadı.");

    public Task<ApiResult<PickResult>> PickAsync(Guid id, PickRequest request) =>
        api.SendAsync<PickResult>(HttpMethod.Post, $"api/picking/{id}/pick", request);

    public Task<ApiResult<PickListDetail>> CloseAsync(Guid id, ClosePickListRequest request) =>
        api.SendAsync<PickListDetail>(HttpMethod.Post, $"api/picking/{id}/close", request);

    public Task<ApiResult<PickListDetail>> MarkMissingAsync(Guid id, MarkMissingRequest request) =>
        api.SendAsync<PickListDetail>(HttpMethod.Post, $"api/picking/{id}/misses", request);

    public Task<ApiResult<PickListDetail>> WithdrawMissAsync(Guid id, Guid missId) =>
        api.SendAsync<PickListDetail>(HttpMethod.Post, $"api/picking/{id}/misses/{missId}/withdraw", new { });
}
