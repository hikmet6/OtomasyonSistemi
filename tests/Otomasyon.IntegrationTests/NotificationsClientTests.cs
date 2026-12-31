using System.Reflection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Notifications;

namespace Otomasyon.IntegrationTests;

/// <summary>The web client's calls of the notifications against the real API (T2-13), made by reflection as in <see cref="TransferClientTests"/>.</summary>
public sealed class NotificationsClientTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task Every_call_reaches_its_endpoint()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        using var reader = await world.OperatorAsync([InventoryPermissions.ReservationsView, PickListPermissions.Execute]);
        var type = Assembly.Load("Otomasyon.Web.Client").GetType("Otomasyon.Web.Client.HttpNotificationsClient", throwOnError: true)!;
        var client = (INotificationsClient)Activator.CreateInstance(type, reader)!;
        Assert.Equal(new NotificationSummary(0, 0), (await client.GetSummaryAsync()).Value);

        List<Guid> orders = [];
        for (var i = 0; i < 3; i++)
        {
            orders.Add((await world.UrgentAsync((product.Id, 1))).Order.Header.Id);
        }

        var first = (await client.ListAsync(null, 2)).Value!;
        Assert.Equal([orders[2], orders[1]], first.Items.Select(i => i.DocumentId));
        var last = (await client.ListAsync(first.Next, 2)).Value!;
        Assert.Equal([orders[0]], last.Items.Select(i => i.DocumentId));
        Assert.Null(last.Next);

        Assert.True((await client.ReadAsync(first.Items[0].Id)).Succeeded);
        Assert.Equal(new NotificationSummary(2, first.Items[0].Id), (await client.GetSummaryAsync()).Value);
        Assert.False((await client.ReadAsync(long.MaxValue)).Succeeded);

        Assert.True((await client.ReadAllAsync(last.Items[0].Id)).Succeeded);
        Assert.Equal(1, (await client.GetSummaryAsync()).Value!.Unread);
    }
}
