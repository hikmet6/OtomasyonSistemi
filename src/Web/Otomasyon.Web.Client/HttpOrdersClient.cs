using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Client;

/// <summary>The customer order API over the browser's HTTP stack.</summary>
internal sealed class HttpOrdersClient(HttpClient http) : IOrdersClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<OrderOperationResult>> CreateAsync(CreateOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, "api/orders", request);

    public Task<ApiResult<OrderOperationResult>> AddLinesAsync(Guid id, AddOrderLinesRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/lines", request);

    public Task<ApiResult<OrderOperationResult>> UpdateAsync(Guid id, UpdateOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Put, $"api/orders/{id}", request);

    public Task<ApiResult<OrderOperationResult>> ConvertAsync(Guid id, ConvertOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/convert", request);

    public Task<ApiResult<OrderOperationResult>> AllocateAsync(Guid id, AllocateOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/allocate", request);

    public Task<ApiResult<OrderOperationResult>> ChangeQuantitiesAsync(Guid id, ChangeOrderQuantitiesRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/quantities", request);

    public Task<ApiResult<OrderOperationResult>> FetchAsync(Guid id, FetchOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/fetches", request);

    public Task<ApiResult<OrderOperationResult>> WithdrawFetchAsync(Guid id, Guid transferId, WithdrawFetchRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/fetches/{transferId}/withdraw", request);

    public Task<ApiResult<OrderOperationResult>> ChangePricesAsync(Guid id, ChangeOrderPricesRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Put, $"api/orders/{id}/prices", request);

    public Task<ApiResult<OrderOperationResult>> CancelAsync(Guid id, CancelOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/cancel", request);

    public Task<ApiResult<OrderOperationResult>> DeliverAsync(Guid id, DeliverOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/deliver", request);

    public Task<ApiResult<OrderOperationResult>> ReturnAsync(Guid id, ReturnOrderRequest request) =>
        api.SendAsync<OrderOperationResult>(HttpMethod.Post, $"api/orders/{id}/return", request);

    public Task<ApiResult<OrderDetail>> ExtendAsync(Guid id, ExtendOrderRequest request) =>
        api.SendAsync<OrderDetail>(HttpMethod.Post, $"api/orders/{id}/extend", request);

    public Task<ApiResult<OrderList>> ListAsync(OrderListQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<OrderList>($"api/orders?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<OutgoingOrderPage>> ListOutgoingAsync(OutgoingQuery query, CancellationToken cancellationToken = default) =>
        api.GetAsync<OutgoingOrderPage>($"api/orders/outgoing?{query.ToQueryString()}", cancellationToken);

    public Task<ApiResult<OrderSummary>> GetSummaryAsync(Guid? branchId) =>
        api.GetAsync<OrderSummary>(branchId is { } branch ? $"api/orders/summary?branchId={branch}" : "api/orders/summary");

    public Task<ApiResult<OrderDetail>> GetAsync(Guid id) =>
        api.GetAsync<OrderDetail>($"api/orders/{id}", notFound: "Sipariş ya da ayırma bulunamadı.");
}
