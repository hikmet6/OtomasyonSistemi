using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The reservation API over the browser's HTTP stack.</summary>
internal sealed class HttpReservationsClient(HttpClient http) : IReservationsClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<ReservationOperationResult>> CreateAsync(CreateReservationRequest request) =>
        api.SendAsync<ReservationOperationResult>(HttpMethod.Post, "api/reservations", request);

    public Task<ApiResult<ReservationOperationResult>> AddLinesAsync(Guid id, AddReservationLinesRequest request) =>
        api.SendAsync<ReservationOperationResult>(HttpMethod.Post, $"api/reservations/{id}/lines", request);

    public Task<ApiResult<ReservationOperationResult>> DeliverAsync(Guid id, DeliverReservationRequest request) =>
        api.SendAsync<ReservationOperationResult>(HttpMethod.Post, $"api/reservations/{id}/deliver", request);

    public Task<ApiResult<ReservationOperationResult>> CancelAsync(Guid id, CancelReservationRequest request) =>
        api.SendAsync<ReservationOperationResult>(HttpMethod.Post, $"api/reservations/{id}/cancel", request);

    public Task<ApiResult<ReservationDetail>> ExtendAsync(Guid id, ExtendReservationRequest request) =>
        api.SendAsync<ReservationDetail>(HttpMethod.Post, $"api/reservations/{id}/extend", request);

    public Task<ApiResult<ReservationList>> ListAsync(ReservationListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<ReservationList>($"api/reservations?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<ReservationSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<ReservationSummary>(branchId is { } branch ? $"api/reservations/summary?branchId={branch}" : "api/reservations/summary");

    public Task<ApiResult<ReservationDetail>> GetAsync(Guid id) =>
        api.GetAsync<ReservationDetail>($"api/reservations/{id}", notFound: "Ayırma bulunamadı.");
}
