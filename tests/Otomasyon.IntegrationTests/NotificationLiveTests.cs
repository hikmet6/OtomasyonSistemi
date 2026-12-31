using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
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
}
