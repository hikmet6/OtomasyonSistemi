using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.Web.Ui.Pending;

/// <summary>
/// Bekleyen İşler on live signals (issue 17, K11): while a user is signed in (<see cref="Layout.ShellLocation"/> attaches
/// and detaches it), reservation, count, device, catalog, receiving, putaway, stock, transfer and job signals read every source again
/// through one <see cref="LiveRefresher"/>. The notifications of the bell have one of their own (T2-13): work somebody finished makes its
/// notification done, but a new notification, or one that was read, changes no work. Stock counts since T2-02: Raflanacak is counted from what Gelenler holds, so a
/// sale or a shelving changes it without any putaway signal. The sources still filter by permission, and the navigation
/// read stays as the safety net.
/// </summary>
public sealed class PendingLive(LiveUpdates live, PendingWork pending, NotificationFeed notifications, TimeProvider? clock = null) : IDisposable
{
    private LiveRefresher? work;
    private LiveRefresher? told;

    /// <summary>What changes the work.</summary>
    public static IReadOnlyList<LiveTopic> Topics { get; } =
        [LiveTopic.Reservations, LiveTopic.Counts, LiveTopic.Devices, LiveTopic.Catalog, LiveTopic.Receiving, LiveTopic.Putaway, LiveTopic.Stock,
            LiveTopic.Transfers, LiveTopic.Jobs];

    public void Attach()
    {
        work ??= new LiveRefresher(live, Topics, _ => true, pending.RefreshAsync, clock);
        told ??= new LiveRefresher(live, NotificationFeed.Topics, _ => true, notifications.RefreshAsync, clock);
    }

    public void Detach()
    {
        work?.Dispose();
        told?.Dispose();
        (work, told) = (null, null);
    }

    public void Dispose() => Detach();
}
