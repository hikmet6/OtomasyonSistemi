using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The putaway API over the browser's HTTP stack.</summary>
internal sealed class HttpPutawayClient(HttpClient http) : IPutawayClient
{
    private const string NotFound = "Raflama listesi bulunamadı.";

    private readonly ApiHttp api = new(http);

    public Task<ApiResult<IncomingGoods>> GetIncomingAsync(Guid branchId, DocumentRef? source = null) =>
        api.GetAsync<IncomingGoods>(
            $"api/putaway/incoming?branchId={branchId}" + (source is { IsNone: false } s ? $"&sourceKind={(int)s.Kind}&sourceId={s.Id}" : string.Empty));

    public Task<ApiResult<PutawayDetail>> OpenAsync(OpenPutawayRequest request) =>
        api.SendAsync<PutawayDetail>(HttpMethod.Post, "api/putaway", request);

    public Task<ApiResult<PutawayListPage>> ListAsync(PutawayListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<PutawayListPage>($"api/putaway?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<PutawayLinePage>> ListLinesAsync(PutawayListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<PutawayLinePage>($"api/putaway/lines?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<PutawaySummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<PutawaySummary>(branchId is { } branch ? $"api/putaway/summary?branchId={branch}" : "api/putaway/summary");

    public Task<ApiResult<PutawayDetail>> GetAsync(Guid id) =>
        api.GetAsync<PutawayDetail>($"api/putaway/{id}", notFound: NotFound);

    public Task<ApiResult<ShelveResult>> ShelveAsync(Guid id, Guid lineId, ShelveRequest request) =>
        api.SendAsync<ShelveResult>(HttpMethod.Post, $"api/putaway/{id}/lines/{lineId}/shelve", request);

    public Task<ApiResult<PutawayDetail>> CloseAsync(Guid id, ClosePutawayRequest request) =>
        api.SendAsync<PutawayDetail>(HttpMethod.Post, $"api/putaway/{id}/close", request);
}
