using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Orders whose picked goods are not wanted any more (T2-09), for the tests.</summary>
internal static class PutBackTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>An order of <paramref name="wanted"/> of a new product with <paramref name="stock"/> on A-01, all of it picked into Gidecekler.</summary>
    public static async Task<(Guid Product, Guid Order, PickListDetail List)> PickedOrderAsync(this StockWorld world, decimal wanted, decimal stock)
    {
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", stock);
        var order = (await world.OrderedAsync((product, wanted))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, wanted));
        return (product, order, await world.Admin.PickListAsync(list.Header.Id));
    }

    /// <summary>More of the product is wanted, comes in and is picked for the order; what it holds in Gidecekler grows by it.</summary>
    public static async Task PickedMoreAsync(this StockWorld world, Guid order, Guid product, decimal quantity, decimal wanted)
    {
        await world.ReceiveAsync(product, "A-01", quantity);
        await world.QuantitySetAsync(order, product, wanted);
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, quantity));
    }

    /// <summary>"Siparişi iptal et" on the order as it stands.</summary>
    public static async Task<OrderDetail> CancelledAsync(this StockWorld world, Guid order, string? reason = null) =>
        (await world.Admin.ActedAsync(order, "cancel", new CancelOrderRequest(Key, await world.VersionAsync(order), reason))).Order;

    /// <summary>"Miktarları değiştir" of one product on the order as it stands.</summary>
    public static async Task<OrderDetail> QuantitySetAsync(this StockWorld world, Guid order, Guid product, decimal quantity) =>
        (await world.Admin.ActedAsync(order, "quantities", new ChangeOrderQuantitiesRequest(
            Key, await world.VersionAsync(order), [new OrderQuantity(product, quantity)]))).Order;

    public static async Task<byte[]> VersionAsync(this StockWorld world, Guid order) => (await world.Admin.ReservationAsync(order)).Header.Version;

    /// <summary>What of the product the order holds, what of it goes back to a shelf and what can be delivered.</summary>
    public static (decimal Held, decimal PutBack, decimal Deliverable) Unwanted(this OrderDetail order, Guid product)
    {
        var line = order.Lines.Single(l => l.ProductId == product);
        return (line.Remaining, line.PutBack, line.Deliverable);
    }

    public static async Task<OrderSummary> OrderSummaryAsync(this StockWorld world) =>
        (await world.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={world.Branch.Id}", Ct))!;

    public static async Task<OutgoingOrderPage> OutgoingAsync(this StockWorld world, string more = "") =>
        (await world.Admin.GetFromJsonAsync<OutgoingOrderPage>($"/api/orders/outgoing?branchId={world.Branch.Id}{more}", Ct))!;

    public static async Task<IEnumerable<Guid>> OrdersAsync(this StockWorld world, string state) =>
        (await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?state={state}&branchId={world.Branch.Id}", Ct))!.Items.Select(o => o.Id);
}
