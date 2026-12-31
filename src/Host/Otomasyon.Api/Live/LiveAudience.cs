using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Api.Live;

/// <summary>
/// Who receives a live signal (issue 17, K7). No SignalR groups (their membership would go stale when a permission
/// changes): each send picks its recipients from the connections' current views. A connection receives when its session
/// stands, its channel holds the login permission and one of the topic's permissions, and, for a signal tied to
/// locations, its user sees one of them. A signal without locations says only "something changed"; the screen reads the
/// data from an endpoint that checks the location itself. <see cref="LiveTopic.Access"/> and unknown topics go to nobody.
/// </summary>
internal static class LiveAudience
{
    private static readonly string[] Stock = [InventoryPermissions.StockView, InventoryPermissions.MovementsView];
    private static readonly string[] Reservations = [InventoryPermissions.ReservationsView];
    private static readonly string[] Counts = [InventoryPermissions.CountsView];
    private static readonly string[] Receiving = [InventoryPermissions.ReceivingView];
    private static readonly string[] Putaway = [PutawayPermissions.View];
    private static readonly string[] Picking = [PickListPermissions.View];
    private static readonly string[] Transfers = [TransferPermissions.View];
    // The views of the kinds of notification; the reading endpoint decides exactly who sees which (T2-13).
    private static readonly string[] Notifications =
        [InventoryPermissions.ReservationsView, TransferPermissions.View, InventoryPermissions.ReceivingView, InventoryPermissions.CountsView];
    private static readonly string[] Devices = [IdentityPermissions.DevicesView];
    private static readonly string[] Jobs = [JobsPermissions.Manage];
    private static readonly string[] Catalog = [CatalogPermissions.ProductsView, CatalogPermissions.EquivalenceView];
    private static readonly string[] PartyCrm = [CrmPermissions.ContactsView, CrmPermissions.ActivitiesView];
    private static readonly string[] Quotes = [CrmPermissions.QuotesView];

    /// <summary>The permissions of which a recipient needs one.</summary>
    public static IReadOnlyList<string> PermissionsFor(LiveTopic topic) => topic switch
    {
        LiveTopic.Stock => Stock,
        LiveTopic.Reservations => Reservations,
        LiveTopic.Counts => Counts,
        LiveTopic.Receiving => Receiving,
        LiveTopic.Putaway => Putaway,
        LiveTopic.Picking => Picking,
        LiveTopic.Transfers => Transfers,
        LiveTopic.Notifications => Notifications,
        LiveTopic.Devices => Devices,
        LiveTopic.Jobs => Jobs,
        LiveTopic.Catalog => Catalog,
        LiveTopic.PartyCrm => PartyCrm,
        LiveTopic.Quotes => Quotes,
        _ => [],
    };

    /// <summary>Whether a connection of this user, which may see this much, receives the signal.</summary>
    public static bool Receives(LiveSignal signal, Guid userId, LiveAccess access) =>
        (signal.OnlyUserId is null || signal.OnlyUserId == userId) && MaySee(signal, access);

    /// <summary>The same without knowing the user: a signal that is one person's own goes to nobody.</summary>
    public static bool Receives(LiveSignal signal, LiveAccess access) => signal.OnlyUserId is null && MaySee(signal, access);

    private static bool MaySee(LiveSignal signal, LiveAccess access) =>
        access.Has(IdentityPermissions.Login)
        && PermissionsFor(signal.Topic).Any(access.Has)
        && (signal.BranchIds.Count == 0 || signal.BranchIds.Any(access.BranchIds.Contains));

    /// <summary>The keys of the connections that receive the signal.</summary>
    public static IReadOnlyList<TKey> Recipients<TKey>(LiveSignal signal, IEnumerable<KeyValuePair<TKey, LiveAccess>> connections) =>
        [.. connections.Where(pair => Receives(signal, pair.Value)).Select(pair => pair.Key)];
}
