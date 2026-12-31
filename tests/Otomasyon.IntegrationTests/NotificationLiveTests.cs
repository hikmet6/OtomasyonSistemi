using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>What a person reads on one device goes out on the others of the same person (T2-13), and to nobody else's.</summary>
public sealed class NotificationLiveTests(LiveHubApiFactory factory) : IClassFixture<LiveHubApiFactory>
{
    private static bool IsNotification(LiveSignal signal) => signal.Topic == LiveTopic.Notifications;

    [Fact]
    public async Task Reading_reaches_the_persons_other_device_and_only_when_something_was_read()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.UrgentAsync((product, 1));
        await world.UrgentAsync((product, 1));
        var names = new[] { "bildirim.ayse", "bildirim.mehmet" };
        foreach (var name in names)
        {
            var user = await LiveDevices.CreateUserAsync(admin, name, LiveDevices.Grant(InventoryPermissions.ReservationsView), LiveDevices.Grant(PickListPermissions.Execute));
            await LiveDevices.SetBranchesAsync(admin, user.Id, world.Branch.Id);
        }

        var (desk, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, names[0]);
        var (phone, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, names[0], Otomasyon.Modules.Identity.Contracts.Channels.Phone);
        var (other, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, names[1]);
        await using var onPhone = await LiveListener.ConnectAsync(factory, phone);
        await using var onOther = await LiveListener.ConnectAsync(factory, other);
        var page = await desk.Http.NotificationPageAsync();
        Assert.Equal(2, page.Items.Count);

        var told = await onPhone.WaitForNewAsync(IsNotification, async () => Assert.Equal(HttpStatusCode.NoContent, await desk.Http.ReadNotificationAsync(page.Items[0].Id)));
        Assert.Equal((0, 0, 0, null, false), (told.BranchIds.Count, told.ProductIds.Count, told.BinIds.Count, told.DocumentId, told.Wide));
        Assert.Equal(1, (await phone.Http.NotificationSummaryAsync()).Unread);
        await onPhone.WaitForNewAsync(IsNotification, async () => await desk.Http.ReadAllNotificationsAsync(page.Items[0].Id));
        Assert.Equal(0, (await phone.Http.NotificationSummaryAsync()).Unread);

        // Read already: nothing changed, so nothing is told.
        await desk.Http.ReadNotificationAsync(page.Items[0].Id);
        await desk.Http.ReadAllNotificationsAsync(page.Items[0].Id);
        await onOther.AssertNoneAsync(IsNotification);
        Assert.Equal(2, onPhone.Received.Count(IsNotification));

        // A new one is told to both.
        await world.UrgentAsync((product, 1));
        await onOther.WaitForAsync(IsNotification);
        desk.Dispose();
        phone.Dispose();
        other.Dispose();
    }

    /// <summary>
    /// "Bekleyen ürünü gelen sipariş" is read again on the orders' topic. Goods booked in change it without a change of any order, and
    /// who sees neither stock nor movements does not hear of stock: the orders' topic is told together with the notification.
    /// </summary>
    [Fact]
    public async Task Goods_that_arrive_for_an_order_reach_who_sees_orders_and_no_stock()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "A-01");
        var (wanted, other) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.OrderedAsync((wanted, 3));
        await using var listener = await ListenerAsync(admin, world, "canli.satici", InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate);

        await world.ReceiveAsync(other, "A-01", 1);
        await listener.AssertNoneAsync(s => s.Topic == LiveTopic.Reservations);
        await world.ReceiveAsync(wanted, "A-01", 1);
        var told = await listener.WaitForAsync(s => s.Topic == LiveTopic.Reservations);

        Assert.Equal((world.Branch.Id, null, false), (Assert.Single(told.BranchIds), told.DocumentId, told.Wide));
        await listener.WaitForAsync(IsNotification);
        Assert.DoesNotContain(listener.Received, s => s.Topic == LiveTopic.Stock);
    }

    /// <summary>
    /// "Raflanacak" counts what lies in Gelenler. Who shelves and sees neither stock nor movements hears of it on the topic of
    /// putaway: whatever brings goods there or takes them out, and not of goods that move between shelves or are sold from one.
    /// </summary>
    [Fact]
    public async Task Goods_into_and_out_of_Gelenler_reach_who_shelves_and_sees_no_stock()
    {
        var admin = await factory.AdministratorAsync();
        var world = await StockWorld.CreateAsync(factory, admin.Http, true, "A-01", "A-02");
        var product = (await world.BearingAsync()).Id;
        await using var listener = await ListenerAsync(admin, world, "canli.rafci", PutawayPermissions.View, PutawayPermissions.Perform);
        static bool Told(LiveSignal signal) => signal.Topic == LiveTopic.Putaway;

        await world.ReceiveAsync(product, "A-01", 5);
        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, world.Bin("A-01").Id)]));
        await listener.AssertNoneAsync(Told);

        var into = await listener.WaitForNewAsync(Told, () => world.ReceiveAsync(product, BinAreas.IncomingCode, 5));
        var outOf = await listener.WaitForNewAsync(Told, () => world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, world.Area(BinKind.Incoming).Id)])));

        Assert.All([into, outOf], s => Assert.Equal((world.Branch.Id, null, false), (Assert.Single(s.BranchIds), s.DocumentId, s.Wide)));
        Assert.DoesNotContain(listener.Received, s => s.Topic == LiveTopic.Stock);
    }

    /// <summary>The live connection of a new user with only these permissions at the world's location.</summary>
    private async Task<LiveListener> ListenerAsync(BrowserClient admin, StockWorld world, string name, params string[] permissions)
    {
        var user = await LiveDevices.CreateUserAsync(admin, name, [.. permissions.Select(p => LiveDevices.Grant(p))]);
        await LiveDevices.SetBranchesAsync(admin, user.Id, world.Branch.Id);
        var (browser, _) = await LiveDevices.SignedInOnNewDeviceAsync(factory, admin, name);
        return await LiveListener.ConnectAsync(factory, browser);
    }
}
