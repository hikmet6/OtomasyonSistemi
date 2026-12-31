using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.Web.Client;

/// <summary>Bildirimler over the browser's HTTP stack.</summary>
internal sealed class HttpNotificationsClient(HttpClient http) : INotificationsClient
{
    private readonly ApiHttp api = new(http);

    public Task<ApiResult<NotificationPage>> ListAsync(long? before, int take) =>
        api.GetAsync<NotificationPage>($"api/notifications?take={take}" + (before is { } id ? $"&before={id}" : string.Empty));

    public Task<ApiResult<NotificationSummary>> GetSummaryAsync() => api.GetAsync<NotificationSummary>("api/notifications/summary");

    public Task<ApiResult> ReadAsync(long id) => api.SendAsync(HttpMethod.Post, $"api/notifications/{id}/read");

    public Task<ApiResult> ReadAllAsync(long upTo) =>
        api.SendAsync(HttpMethod.Post, "api/notifications/read-all", new ReadAllNotificationsRequest(upTo));
}
