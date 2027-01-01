using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The delivery slip API over the browser's HTTP stack.</summary>
internal sealed class HttpDeliveryNotesClient(HttpClient http) : IDeliveryNotesClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<DeliveryNoteList>> ListAsync(DeliveryNoteQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<DeliveryNoteList>($"api/delivery-notes?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<DeliveryNoteDetail>> GetAsync(Guid id) =>
        api.GetAsync<DeliveryNoteDetail>($"api/delivery-notes/{id}", notFound: "Teslim fişi bulunamadı.");

    public Task<ApiResult<DeliveryNoteDetail>> SetRatesAsync(Guid id, SetSlipRatesRequest request) =>
        api.SendAsync<DeliveryNoteDetail>(HttpMethod.Post, $"api/delivery-notes/{id}/rates", request);
}
