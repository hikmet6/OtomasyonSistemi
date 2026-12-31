using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;

namespace Otomasyon.Web.Ui.Notifications;

/// <summary>Bildirimler (T2-13): what the signed-in person sees, how many are unread, and reading them.</summary>
public interface INotificationsClient
{
    /// <summary>The newest <paramref name="take"/> notifications before <paramref name="before"/>, or the newest of all.</summary>
    Task<ApiResult<NotificationPage>> ListAsync(long? before, int take);

    Task<ApiResult<NotificationSummary>> GetSummaryAsync();

    /// <summary>Reads one; also succeeds when it was read before.</summary>
    Task<ApiResult> ReadAsync(long id);

    /// <summary>Reads everything up to the newest one the person has seen.</summary>
    Task<ApiResult> ReadAllAsync(long upTo);
}
