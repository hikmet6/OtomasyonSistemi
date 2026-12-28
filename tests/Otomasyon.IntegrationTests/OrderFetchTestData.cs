using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods of an order fetched from another location (T2-08) for the tests. A <see cref="TransferRoute"/> is the way: the order is
/// at its target (the shop), the goods at its source (the depot).
/// </summary>
internal static class OrderFetchTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>"Depodan getir" as the order page sends it for this order.</summary>
    public static FetchOrderRequest Fetch(this TransferRoute route, OrderDetail order, params (Guid ProductId, decimal Quantity)[] lines) =>
        new(StockOperationTestData.NewKey(), order.Header.Version, route.Source.Branch.Id, [.. lines.Select(l => new OrderQuantity(l.ProductId, l.Quantity))]);

    public static Task<HttpResponseMessage> WithdrawFetchAsync(this HttpClient client, Guid orderId, Guid transferId, WithdrawFetchRequest form) =>
        client.PostAsJsonAsync($"/api/orders/{orderId}/fetches/{transferId}/withdraw", form, Ct);

    /// <summary>"İsteği geri çek" on the order as it stands; fails the test unless it was written.</summary>
    public static async Task<OrderOperationResult> WithdrawnAsync(this TransferRoute route, Guid orderId, Guid transferId)
    {
        var order = await route.Target.Admin.ReservationAsync(orderId);
        using var response = await route.Target.Admin.WithdrawFetchAsync(orderId, transferId, new(StockOperationTestData.NewKey(), order.Header.Version));
        return await StockOperationTestData.ReservationResultAsync(response);
    }

    /// <summary>Asks for the goods from the route's source; fails the test unless they were asked for. The route then names the transfer.</summary>
    public static async Task<(OrderDetail Order, TransferRoute Route)> FetchedAsync(
        this TransferRoute route, OrderDetail order, params (Guid ProductId, decimal Quantity)[] lines)
    {
        var fetched = await route.Target.Admin.ActedAsync(order.Header.Id, "fetches", route.Fetch(order, lines));
        return (fetched.Order, route with { Document = new DocumentRef(DocumentKind.Transfer, fetched.TransferId!.Value) });
    }

    /// <summary>
    /// The start of most tests: goods on A-01 of the depot, an order for them at the shop, which has none, and all of it asked for.
    /// </summary>
    public static async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> BoundAsync(this TransferRoute route, decimal stock, decimal quantity)
    {
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", stock);
        var (order, bound) = await route.FetchedAsync(await route.Target.OrderedAsync((product, quantity)), (product, quantity));
        return (order, bound, product);
    }

    /// <summary>An urgent order at the shop, for this day.</summary>
    public static async Task<OrderDetail> UrgentAsync(this TransferRoute route, Guid product, decimal quantity, DateOnly? day = null)
    {
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        return (await route.Target.Admin.ReservedAsync(OrderTestData.Order(route.Target, customer.Id, new OperationLine(product, quantity)) with
        {
            Priority = OrderPriority.Urgent, DeliveryDate = day,
        })).Order;
    }

    /// <summary>The order as the shop reads it.</summary>
    public static Task<OrderDetail> OrderAsync(this TransferRoute route, OrderDetail order) => route.Target.Admin.ReservationAsync(order.Header.Id);

    /// <summary>What the line of the product (or the only one) says of goods from elsewhere: to come and waiting.</summary>
    public static (decimal Coming, decimal Waiting) Fetching(this OrderDetail order, Guid? productId = null)
    {
        var line = order.Lines.Single(l => productId is null || l.ProductId == productId);
        return (line.Coming, line.Waiting);
    }

    /// <summary>
    /// K2, checked at the end of every test of bound transfers: at both ends the total allocated of each product is what order
    /// lines and bound transfers being prepared have there, and never more than Raf + Gelenler. Returns the depot's Satılabilir
    /// and the shop's of the first product.
    /// </summary>
    public static async Task<(decimal Source, decimal Target)> AssertAllocationsAsync(this TransferRoute route, params Guid[] products) =>
        ((await route.Source.AssertAllocationsAsync(products))[0], (await route.Target.AssertAllocationsAsync(products))[0]);
}
