using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Ui.Pending;

/// <summary>
/// Bekleyen İşler on live signals (issue 17, K11): while a user is signed in (<see cref="Layout.ShellLocation"/> attaches
/// and detaches it), reservation, count, device and catalog signals read every source again through one
/// <see cref="LiveRefresher"/>. Stock signals do not: no source depends on stock. The sources still filter by permission,
/// and the navigation read stays as the safety net.
/// </summary>
public sealed class PendingLive(LiveUpdates live, PendingWork pending, TimeProvider? clock = null) : IDisposable
{
    private LiveRefresher? refresher;

    public static IReadOnlyList<LiveTopic> Topics { get; } = [LiveTopic.Reservations, LiveTopic.Counts, LiveTopic.Devices, LiveTopic.Catalog, LiveTopic.Receiving];

    public void Attach() => refresher ??= new LiveRefresher(live, Topics, _ => true, pending.RefreshAsync, clock);

    public void Detach()
    {
        refresher?.Dispose();
        refresher = null;
    }

    public void Dispose() => Detach();
}
