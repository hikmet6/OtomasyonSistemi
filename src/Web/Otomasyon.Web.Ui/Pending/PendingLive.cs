using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.Web.Ui.Pending;

/// <summary>
/// Bekleyen İşler on live signals (issue 17, K11): while a user is signed in (<see cref="Layout.ShellLocation"/> attaches
/// and detaches it), reservation, count, device, catalog, receiving, putaway, stock and transfer signals read every source again
/// through one <see cref="LiveRefresher"/>, and the notifications of the bell with them (T2-13): work somebody finished makes its
/// notification done, and goods that arrive for an order change "Bekleyen ürünü gelen sipariş". Stock counts since T2-02: Raflanacak is counted from what Gelenler holds, so a
/// sale or a shelving changes it without any putaway signal. The sources still filter by permission, and the navigation
/// read stays as the safety net.
/// </summary>
public sealed class PendingLive(LiveUpdates live, PendingWork pending, NotificationFeed notifications, TimeProvider? clock = null) : IDisposable
{
    private LiveRefresher? refresher;

    public static IReadOnlyList<LiveTopic> Topics { get; } =
        [LiveTopic.Reservations, LiveTopic.Counts, LiveTopic.Devices, LiveTopic.Catalog, LiveTopic.Receiving, LiveTopic.Putaway, LiveTopic.Stock,
            LiveTopic.Transfers, LiveTopic.Notifications];

    public void Attach() => refresher ??= new LiveRefresher(live, Topics, _ => true, () => Task.WhenAll(pending.RefreshAsync(), notifications.RefreshAsync()), clock);

    public void Detach()
    {
        refresher?.Dispose();
        refresher = null;
    }

    public void Dispose() => Detach();
}
