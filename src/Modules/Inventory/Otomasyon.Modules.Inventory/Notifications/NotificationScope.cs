using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Notifications;

/// <summary>
/// Whose notifications are asked for, and where they see which kind (T2-13, R3): exactly where they have the row of Bekleyen İşler the
/// notification is about, with the permissions they hold now on this device's channel.
/// </summary>
internal sealed record NotificationScope(
    Guid Me, DateTimeOffset Since, List<Guid> Orders, List<Guid> Requests, List<Guid> Incoming, List<Guid> Discrepancies, List<Guid> Counts, List<Guid> Arrived, List<Guid> Fetched)
{
    /// <summary>How long a notification is shown and counted.</summary>
    public static readonly TimeSpan Shown = TimeSpan.FromDays(30);

    public static async Task<NotificationScope> ReadAsync(
        StockOperations operations, IReadOnlyList<UserBranchAccessEntry> places, Guid me, DateTimeOffset now)
    {
        Task<List<Guid>> OfAsync(PendingRowRule row) => row.LocationsAsync(operations, places);
        return new(me, now - Shown,
            await OfAsync(PendingRows.ToPick), await OfAsync(PendingRows.TransfersToPick), await OfAsync(PendingRows.TransfersIncoming),
            await OfAsync(PendingRows.OpenDiscrepancies), await OfAsync(PendingRows.CountsToApprove),
            await OfAsync(PendingRows.ArrivedOrders), await OfAsync(PendingRows.AwaitingDelivery));
    }

    /// <summary>
    /// The one question of what somebody sees: the list, the number and both ways of reading ask it. Not what they caused themselves,
    /// except goods that arrived: who books goods in usually does not know that an order waits for them. Of a document told again
    /// only the last; what became free and what was fetched for an order are told apart, and so is every vehicle.
    /// </summary>
    public IQueryable<Notification> Visible(InventoryDbContext db)
    {
        // The locations of all kinds together: they narrow the index before the kinds are looked at.
        List<Guid> anywhere = [.. new[] { Orders, Requests, Incoming, Discrepancies, Counts, Arrived, Fetched }.SelectMany(b => b).Distinct()];
        IQueryable<Notification> all = db.Notifications;
        return all.Where(n => anywhere.Contains(n.BranchId) && n.CreatedAt >= Since
            && (n.Kind == NotificationKind.ArrivedGoods || n.CreatedBy == null || n.CreatedBy != Me)
            && ((n.Kind == NotificationKind.UrgentOrder && n.DocumentKind == DocumentKind.CustomerOrder && Orders.Contains(n.BranchId))
                || (n.Kind == NotificationKind.UrgentOrder && n.DocumentKind == DocumentKind.Transfer && Requests.Contains(n.BranchId))
                || (n.Kind == NotificationKind.IncomingTransfer && Incoming.Contains(n.BranchId))
                || (n.Kind == NotificationKind.ReceiptDiscrepancy && Discrepancies.Contains(n.BranchId))
                || (n.Kind == NotificationKind.CountApproval && Counts.Contains(n.BranchId))
                || (n.Kind == NotificationKind.ArrivedGoods && n.MovementId == null && Arrived.Contains(n.BranchId))
                || (n.Kind == NotificationKind.ArrivedGoods && n.MovementId != null && Fetched.Contains(n.BranchId)))
            && (n.Kind == NotificationKind.IncomingTransfer
                || !all.Any(later => later.DocumentId == n.DocumentId && later.Kind == n.Kind && later.BranchId == n.BranchId && later.Sequence > n.Sequence
                    && (n.Kind != NotificationKind.ArrivedGoods || (later.MovementId == null) == (n.MovementId == null)))));
    }
}
