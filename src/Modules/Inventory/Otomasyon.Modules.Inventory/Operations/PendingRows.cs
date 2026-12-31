using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// A row of Bekleyen İşler that is counted in the badge, by its key on the screen, and what its reader must hold. The screens'
/// own rule is <c>PendingWork.Sources</c>, which this module cannot see; a test holds the two against each other.
/// </summary>
internal sealed record PendingRowRule(string Key, params string[] Permissions)
{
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
/// The rows a summary has to know (T2-13, R9): it says how often its documents repeat in the badge, and what the caller does not
/// see is not in their sum.
/// </summary>
internal static class PendingRows
{
    public static readonly PendingRowRule ExpiredReservations = new("ayirma-suresi-dolan", InventoryPermissions.ReservationsView);

    public static readonly PendingRowRule OverdueOrders = new("siparis-teslim-gecikti", InventoryPermissions.ReservationsView);

    public static readonly PendingRowRule ArrivedOrders = new("siparis-mal-geldi", InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate);

    public static readonly PendingRowRule ToPick = new("toplanacak", InventoryPermissions.ReservationsView, PickListPermissions.Execute);

    public static readonly PendingRowRule AwaitingDelivery = new("teslim-bekleyen", InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver);

    public static readonly PendingRowRule TransfersToPick = new("transfer-toplanacak", TransferPermissions.View, PickListPermissions.Execute);

    public static readonly PendingRowRule TransfersAwaitingVehicle = new("transfer-arac-bekleyen", TransferPermissions.View, TransferPermissions.Create);

    public static readonly PendingRowRule TransfersIncoming = new("transfer-gelecek", TransferPermissions.View, TransferPermissions.Receive);

    public static readonly PendingRowRule TransferDifferences = new("transfer-fark", TransferPermissions.View, TransferPermissions.Resolve);

    /// <summary>The rows the order summary fills.</summary>
    public static IReadOnlyList<PendingRowRule> Orders { get; } = [ExpiredReservations, OverdueOrders, ArrivedOrders, ToPick, AwaitingDelivery];

    /// <summary>The rows the transfer summary fills.</summary>
    public static IReadOnlyList<PendingRowRule> Transfers { get; } = [TransfersToPick, TransfersAwaitingVehicle, TransfersIncoming, TransferDifferences];
}
