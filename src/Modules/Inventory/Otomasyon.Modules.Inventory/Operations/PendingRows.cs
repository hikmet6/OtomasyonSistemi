using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// A row of Bekleyen İşler that is counted in the badge, by its key on the screen, what its reader must hold and where. The screens'
/// own rule is <c>PendingWork.Sources</c>, which this module cannot see; a test holds the two against each other.
/// </summary>
internal sealed record PendingRowRule(string Key, params string[] Permissions)
{
    /// <summary>The row counts only where its reader works (İşlem), not where they only look.</summary>
    public bool OnlyWhereWorking { get; init; }

    /// <summary>Those of the locations a user has access to that the row counts.</summary>
    public List<Guid> Counted(IEnumerable<UserBranchAccessEntry> places) =>
        [.. places.Where(p => !OnlyWhereWorking || p.Level == BranchAccessLevel.Operate).Select(p => p.BranchId)];

    /// <summary>The locations whose work the caller sees in the row; none when it is not shown.</summary>
    public async Task<List<Guid>> LocationsAsync(StockOperations operations, IEnumerable<UserBranchAccessEntry> places) =>
        await IsShownAsync(operations) ? Counted(places) : [];

    public async Task<bool> IsShownAsync(StockOperations operations)
    {
        foreach (var permission in Permissions)
        {
            if (!await operations.MayAsync(permission))
            {
                return false;
            }
        }

        return true;
    }
}

/// <summary>
/// The rows the server has to know (T2-13): a summary says how often its documents repeat in the badge, and what the caller does not
/// see is not in their sum (R9); a notification goes to whoever has the row of its work (R3).
/// </summary>
internal static class PendingRows
{
    public static readonly PendingRowRule ExpiredReservations = new("ayirma-suresi-dolan", InventoryPermissions.ReservationsView);

    public static readonly PendingRowRule OverdueOrders = new("siparis-teslim-gecikti", InventoryPermissions.ReservationsView);

    public static readonly PendingRowRule ArrivedOrders = new("siparis-mal-geldi", InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate);

    public static readonly PendingRowRule ToPick = new("toplanacak", InventoryPermissions.ReservationsView, PickListPermissions.Execute);

    public static readonly PendingRowRule AwaitingDelivery = new("teslim-bekleyen", InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver);

    public static readonly PendingRowRule TransfersToPick = new("transfer-toplanacak", TransferPermissions.View, PickListPermissions.Execute) { OnlyWhereWorking = true };

    public static readonly PendingRowRule TransfersAwaitingVehicle = new("transfer-arac-bekleyen", TransferPermissions.View, TransferPermissions.Create) { OnlyWhereWorking = true };

    public static readonly PendingRowRule TransfersIncoming = new("transfer-gelecek", TransferPermissions.View, TransferPermissions.Receive) { OnlyWhereWorking = true };

    public static readonly PendingRowRule TransferDifferences = new("transfer-fark", TransferPermissions.View, TransferPermissions.Resolve) { OnlyWhereWorking = true };

    public static readonly PendingRowRule OpenDiscrepancies = new("uyusmazlik-acik", InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove);

    public static readonly PendingRowRule CountsToApprove =
        new("sayim-onay", InventoryPermissions.CountsView, InventoryPermissions.BinsView, InventoryPermissions.StockView, InventoryPermissions.CountsApprove);

    /// <summary>The rows the order summary fills.</summary>
    public static IReadOnlyList<PendingRowRule> Orders { get; } = [ExpiredReservations, OverdueOrders, ArrivedOrders, ToPick, AwaitingDelivery];

    /// <summary>The rows the transfer summary fills.</summary>
    public static IReadOnlyList<PendingRowRule> Transfers { get; } = [TransfersToPick, TransfersAwaitingVehicle, TransfersIncoming, TransferDifferences];

    /// <summary>The rows whose work is told by a notification.</summary>
    public static IReadOnlyList<PendingRowRule> Notified { get; } =
        [ToPick, TransfersToPick, TransfersIncoming, OpenDiscrepancies, CountsToApprove, ArrivedOrders, AwaitingDelivery];
}
