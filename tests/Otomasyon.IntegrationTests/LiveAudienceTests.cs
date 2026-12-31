using Otomasyon.Api.Live;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Who gets a live signal (issue 17, K7): pure. The topic's permission (any one of its keys) and the login permission on
/// the connection's channel, and for a signal tied to locations at least one location the user can see. Access never
/// leaves the server.
/// </summary>
public sealed class LiveAudienceTests
{
    private static readonly Guid Depo = Guid.NewGuid();
    private static readonly Guid Magaza = Guid.NewGuid();

    private static LiveAccess With(params string[] permissions) => WithAt([Depo], permissions);

    private static LiveAccess WithAt(Guid[] branches, params string[] permissions) =>
        new(true, new HashSet<string>([IdentityPermissions.Login, .. permissions], StringComparer.Ordinal), new HashSet<Guid>(branches));

    private static LiveSignal Signal(LiveTopic topic, params Guid[] branches) => new(topic, [Guid.NewGuid()], [], branches);

    public static TheoryData<LiveTopic, string> TopicPermissions => new()
    {
        { LiveTopic.Stock, InventoryPermissions.StockView },
        { LiveTopic.Stock, InventoryPermissions.MovementsView },
        { LiveTopic.Reservations, InventoryPermissions.ReservationsView },
        { LiveTopic.Counts, InventoryPermissions.CountsView },
        { LiveTopic.Receiving, InventoryPermissions.ReceivingView },
        { LiveTopic.Putaway, PutawayPermissions.View },
        { LiveTopic.Picking, PickListPermissions.View },
        { LiveTopic.Transfers, TransferPermissions.View },
        { LiveTopic.Notifications, InventoryPermissions.ReservationsView },
        { LiveTopic.Notifications, TransferPermissions.View },
        { LiveTopic.Notifications, InventoryPermissions.ReceivingView },
        { LiveTopic.Notifications, InventoryPermissions.CountsView },
        { LiveTopic.Devices, IdentityPermissions.DevicesView },
        { LiveTopic.Jobs, JobsPermissions.Manage },
        { LiveTopic.Catalog, CatalogPermissions.ProductsView },
        { LiveTopic.Catalog, CatalogPermissions.EquivalenceView },
        { LiveTopic.PartyCrm, CrmPermissions.ContactsView },
        { LiveTopic.PartyCrm, CrmPermissions.ActivitiesView },
        { LiveTopic.Quotes, CrmPermissions.QuotesView },
    };

    [Theory]
    [MemberData(nameof(TopicPermissions))]
    public void Each_topic_goes_to_whoever_holds_one_of_its_permissions(LiveTopic topic, string permission)
    {
        Assert.Contains(permission, LiveAudience.PermissionsFor(topic));
        Assert.True(LiveAudience.Receives(Signal(topic, Depo), With(permission)));
        Assert.False(LiveAudience.Receives(Signal(topic, Depo), With()));
    }

    [Fact]
    public void A_permission_of_another_topic_does_not_count()
    {
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Counts), With(InventoryPermissions.ReservationsView)));
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Depo), With(InventoryPermissions.CountsView, CatalogPermissions.ProductsView)));
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Devices), With(IdentityPermissions.DevicesManage)));
    }

    [Fact]
    public void Without_the_login_permission_or_a_session_nobody_receives()
    {
        var noLogin = new LiveAccess(true, new HashSet<string>([InventoryPermissions.StockView], StringComparer.Ordinal), new HashSet<Guid>([Depo]));
        var signedOut = new LiveAccess(false, With(InventoryPermissions.StockView).Permissions, new HashSet<Guid>([Depo]));

        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Depo), noLogin));
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Depo), signedOut));
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Depo), LiveAccess.SignedOut));
    }

    [Fact]
    public void A_stock_signal_goes_only_to_those_who_see_one_of_its_locations()
    {
        var depoOnly = WithAt([Depo], InventoryPermissions.StockView);
        var both = WithAt([Depo, Magaza], InventoryPermissions.StockView);
        var none = WithAt([], InventoryPermissions.StockView);

        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Magaza), depoOnly));
        Assert.True(LiveAudience.Receives(Signal(LiveTopic.Stock, Magaza), both));
        Assert.True(LiveAudience.Receives(Signal(LiveTopic.Stock, Magaza, Depo), depoOnly));
        Assert.False(LiveAudience.Receives(Signal(LiveTopic.Stock, Depo), none));
    }

    /// <summary>T2-06, K15: a transfer is both ends', so its signal names both locations.</summary>
    [Fact]
    public void A_transfers_signal_reaches_either_end_and_no_third_location()
    {
        var signal = Signal(LiveTopic.Transfers, Depo, Magaza);

        Assert.True(LiveAudience.Receives(signal, WithAt([Depo], TransferPermissions.View)));
        Assert.True(LiveAudience.Receives(signal, WithAt([Magaza], TransferPermissions.View)));
        Assert.False(LiveAudience.Receives(signal, WithAt([Guid.NewGuid()], TransferPermissions.View)));
        Assert.False(LiveAudience.Receives(signal, WithAt([Depo], InventoryPermissions.StockView, PickListPermissions.View)));
    }

    [Fact]
    public void A_signal_without_locations_asks_only_for_the_topic_permission()
    {
        var none = WithAt([], InventoryPermissions.CountsView, InventoryPermissions.StockView);

        Assert.True(LiveAudience.Receives(Signal(LiveTopic.Counts), none));
        Assert.True(LiveAudience.Receives(Signal(LiveTopic.Stock), none));
    }

    [Fact]
    public void Access_goes_to_nobody_not_even_the_administrator()
    {
        var everything = With(
            InventoryPermissions.StockView, InventoryPermissions.MovementsView, InventoryPermissions.ReservationsView, InventoryPermissions.CountsView,
            IdentityPermissions.DevicesView, CatalogPermissions.ProductsView, CatalogPermissions.EquivalenceView, IdentityPermissions.UsersManage);

        Assert.Empty(LiveAudience.PermissionsFor(LiveTopic.Access));
        Assert.False(LiveAudience.Receives(LiveSignal.Everything(LiveTopic.Access), everything));
        Assert.False(LiveAudience.Receives(LiveSignal.Everything((LiveTopic)99), everything));
    }

    [Fact]
    public void Wide_does_not_change_who_receives()
    {
        var wideAtMagaza = new LiveSignal(LiveTopic.Stock, [], [], [Magaza], null, Wide: true);

        Assert.False(LiveAudience.Receives(wideAtMagaza, With(InventoryPermissions.StockView)));
        Assert.True(LiveAudience.Receives(wideAtMagaza, WithAt([Magaza], InventoryPermissions.StockView)));
        Assert.False(LiveAudience.Receives(wideAtMagaza, WithAt([Magaza], InventoryPermissions.CountsView)));
    }

    [Fact]
    public void Recipients_are_picked_from_the_connections_views()
    {
        Dictionary<string, LiveAccess> connections = new()
        {
            ["stok"] = With(InventoryPermissions.StockView),
            ["hareket"] = With(InventoryPermissions.MovementsView),
            ["sayim"] = With(InventoryPermissions.CountsView),
            ["magaza"] = WithAt([Magaza], InventoryPermissions.StockView),
        };

        var recipients = LiveAudience.Recipients(Signal(LiveTopic.Stock, Depo), connections);

        Assert.Equal(["hareket", "stok"], recipients.Order(StringComparer.Ordinal));
    }
}
