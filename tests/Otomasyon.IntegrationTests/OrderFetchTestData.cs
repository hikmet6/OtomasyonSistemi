using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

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

    /// <summary>Asked for, picked and sent: all of <paramref name="quantity"/> is on the way.</summary>
    public static async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> OnTheWayAsync(this TransferRoute start, decimal stock, decimal quantity)
    {
        var (order, route, product) = await start.BoundAsync(stock, quantity);
        await route.Source.PostedAsync(route.Picking(product, quantity));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        return (await route.OrderAsync(order), route, product);
    }

    /// <summary>An order of five: two asked for from the depot and picked there, three from the shop's own shelf in its Gidecekler.</summary>
    public static async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> PickedOnBothSidesAsync(this TransferRoute route)
    {
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 2);
        await route.Target.ReceiveAsync(product, "B-01", 3);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 2));
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, 3));
        await route.Source.PostedAsync(route.Picking(product, 2));
        return (await route.OrderAsync(order), route, product);
    }

    /// <summary>
    /// An order delivered in full while another of its transfers is still being prepared: of three wanted, one was asked for with
    /// each and one not at all, and two more turned up in the first one's vehicle. Names the second.
    /// </summary>
    /// <param name="start">The way.</param>
    /// <param name="picked">The second one's piece lies in the depot's Gidecekler.</param>
    /// <param name="deliver">False: the three lie in the shop's Gidecekler, not given yet.</param>
    public static async Task<(OrderDetail Order, TransferRoute Route, Guid Product, Guid Delivery)> DeliveredWithAnotherAsync(
        this TransferRoute start, bool picked, bool deliver = true)
    {
        var product = (await start.Source.BearingAsync()).Id;
        await start.Source.ReceiveAsync(product, "A-01", 5);

        // Lowered before anything was asked for and raised after it: neither says that nobody waits for the transfers.
        var lowered = await start.ChangedAsync(await start.Target.OrderedAsync((product, 4)), product, 2);
        var (order, first) = await start.FetchedAsync(lowered, (product, 1));
        (order, var route) = await start.FetchedAsync(order, (product, 1));
        order = await start.ChangedAsync(order, product, 3);
        await first.Source.PostedAsync(first.Picking(product, 1));
        await first.Source.Admin.DispatchedAsync(first.Document.Id);
        using (var reported = await first.Target.Admin.ReportSurplusAsync(first.Document.Id, new ReportSurplusRequest(StockOperationTestData.NewKey(), product, 2)))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, reported.StatusCode);
        }

        using (var added = await first.Source.Admin.AddSurplusAsync(
            first.Document.Id, Assert.Single((await first.ReadAsync()).Surpluses).Id, new AddSurplusRequest(StockOperationTestData.NewKey(), first.Source.Bin("A-01").Id)))
        {
            Assert.Equal(System.Net.HttpStatusCode.OK, added.StatusCode);
        }

        if (picked)
        {
            await route.Source.PostedAsync(route.Picking(product, 1));
        }

        await first.Target.Admin.TakenOverAsync(first.Document.Id);
        var delivery = deliver ? (await route.DeliveredAsync(order, product, 3)).Operation!.MovementId : Guid.Empty;
        order = await route.OrderAsync(order);
        Assert.Equal(!deliver, order.Header.IsOpen);
        return (order, route, product, delivery);
    }

    /// <summary>What lies in one kind of place at the shop.</summary>
    public static async Task<decimal> AtShopAsync(this TransferRoute route, Guid product, BinKind kind) =>
        (await route.Target.QuantsAsync(product)).Where(q => q.BranchId == route.Target.Branch.Id && q.BinKind == kind).Sum(q => q.Quantity);

    public static Task<OrderOperationResult> DeliveredAsync(this TransferRoute route, OrderDetail order, Guid product, decimal quantity) =>
        route.Target.Admin.ActedAsync(
            order.Header.Id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product, quantity)]));

    /// <summary>Cancels the order as it stands; its goods at the shop stay where they lie.</summary>
    public static Task<OrderDetail> CancelledAsync(this TransferRoute route, OrderDetail order) => route.Target.CancelledAsync(order.Header.Id);

    /// <summary>Sets what the order as it stands wants of the product.</summary>
    public static Task<OrderDetail> ChangedAsync(this TransferRoute route, OrderDetail order, Guid product, decimal quantity) =>
        route.Target.QuantitySetAsync(order.Header.Id, product, quantity);

    /// <summary>Puts goods of the order at the shop back on B-01, or in Gelenler; the movement.</summary>
    public static async Task<Guid> PutBackAsync(this TransferRoute route, OrderDetail order, Guid product, decimal quantity, bool incoming = false) =>
        (await route.Target.Admin.ActedAsync(order.Header.Id, "return", new ReturnOrderRequest(
            StockOperationTestData.NewKey(), [new ReturnLine(product, quantity, incoming ? route.Target.Area(BinKind.Incoming).Id : route.Target.Bin("B-01").Id)])))
            .Operation!.MovementId;

    /// <summary>An urgent order at the shop, for this day.</summary>
    public static async Task<OrderDetail> UrgentAsync(this TransferRoute route, Guid product, decimal quantity, DateOnly? day = null)
    {
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        return (await route.Target.Admin.ReservedAsync(OrderTestData.Order(route.Target, customer.Id, new OperationLine(product, quantity)) with
        {
            Priority = OrderPriority.Urgent, DeliveryDate = day,
        })).Order;
    }

    /// <summary>Waits until another connection waits for a lock this transaction holds.</summary>
    public static async Task WaitedForAsync(this InventoryDbContext db)
    {
        var deadline = DateTime.UtcNow.AddSeconds(20);
        while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
        {
            Assert.True(DateTime.UtcNow < deadline, "Nobody ever had to wait.");
            await Task.Delay(50, Ct);
        }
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
