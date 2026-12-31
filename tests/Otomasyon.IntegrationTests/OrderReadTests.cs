using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The list of orders and reservations (T2-03, K17): by type, past their delivery date, waiting for goods that are there;
/// and that no read closes an order that is only allocated or waiting (K15).
/// </summary>
public sealed class OrderReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<Guid>> IdsAsync(StockWorld world, string query) =>
        [.. (await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?branchId={world.Branch.Id}{query}", Ct))!.Items.Select(o => o.Id)];

    [Fact]
    public async Task The_list_filters_by_type_overdue_and_arrived_goods_and_puts_the_late_and_urgent_first()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (scarce, plenty) = (await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(plenty.Id, "A-01", 50);
        async Task<Guid> OrderAsync(Guid product, OrderPriority priority, int? days) => (await world.Admin.ReservedAsync(
            OrderTestData.Order(world, customer.Id, new OperationLine(product, 2)) with
            {
                Priority = priority, DeliveryDate = days is { } d ? OrderTestData.Today.AddDays(d) : null,
            })).Order.Header.Id;

        var noDate = await OrderAsync(plenty.Id, OrderPriority.Normal, null);
        var soon = await OrderAsync(plenty.Id, OrderPriority.Normal, 1);
        var urgent = await OrderAsync(scarce.Id, OrderPriority.Urgent, 30);
        var late = await OrderAsync(scarce.Id, OrderPriority.Normal, 0);
        await world.MoveDeliveryAsync(late, OrderTestData.Today.AddDays(-1));
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(plenty.Id, 1)))).Order.Header.Id;

        Assert.Equal([late, urgent, soon, reservation, noDate], await IdsAsync(world, string.Empty));
        Assert.Equal([late, urgent, soon, noDate], await IdsAsync(world, "&type=Order"));
        Assert.Equal([reservation], await IdsAsync(world, "&type=Reservation"));
        Assert.Equal([late], await IdsAsync(world, "&state=overdue"));
        Assert.Empty(await IdsAsync(world, "&state=arrived"));
        await world.ReceiveAsync(scarce.Id, "A-01", 1);
        Assert.Equal([late, urgent], await IdsAsync(world, "&state=arrived"));
        Assert.Equal([urgent], await IdsAsync(world, "&state=arrived&take=1&skip=1"));
        Assert.Empty(await IdsAsync(world, "&state=expired"));

        var rows = (await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?branchId={world.Branch.Id}&state=arrived", Ct))!.Items;
        Assert.Equal([(true, 1, 1), (false, 1, 1)], rows.Select(r => (r.IsOverdue, r.WaitingCount, r.ArrivedCount)));
    }

    [Fact]
    public async Task No_read_closes_an_order_that_is_allocated_or_waits()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (there, missing) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(there.Id, "A-01", 5);
        var allocated = (await world.OrderedAsync((there.Id, 2))).Header.Id;
        var waiting = (await world.OrderedAsync((missing.Id, 2))).Header.Id;

        foreach (var state in new[] { "open", "all", "closed", "expired", "overdue", "arrived", "topick" })
        {
            await IdsAsync(world, "&state=" + state);
        }

        await world.Admin.GetFromJsonAsync<OrderSummary>("/api/orders/summary", Ct);
        foreach (var id in new[] { allocated, waiting })
        {
            Assert.True((await world.Admin.ReservationAsync(id)).Header.IsOpen);
            Assert.Null((await world.OrderRowAsync(id)).ClosedAt);
        }
    }

    [Fact]
    public async Task An_order_is_shown_and_changed_only_where_the_user_may()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 7));
        var (id, version) = (order.Header.Id, order.Header.Version);
        string[] all = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsCancel];
        var elsewhere = await other.OperatorAsync(all);
        var viewer = await world.OperatorAsync(all, BranchAccessLevel.View);

        using var hidden = await elsewhere.GetAsync($"/api/orders/{id}", Ct);
        using var hiddenCancel = await elsewhere.OrderActionAsync(id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version));
        using var seen = await viewer.GetAsync($"/api/orders/{id}", Ct);
        using var viewerCancel = await viewer.OrderActionAsync(id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version));
        using var viewerCreate = await viewer.ReserveAsync(OrderTestData.Order(world, order.Header.PartyId, new OperationLine(product.Id, 1)));
        using var unknown = await world.Admin.OrderActionAsync(Guid.NewGuid(), "allocate", new AllocateOrderRequest(StockOperationTestData.NewKey(), version));

        Assert.Equal(HttpStatusCode.Forbidden, hidden.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, hiddenCancel.StatusCode);
        Assert.Equal(HttpStatusCode.OK, seen.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, viewerCreate.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.DoesNotContain(id, (await elsewhere.GetFromJsonAsync<OrderList>("/api/orders?state=all", Ct))!.Items.Select(o => o.Id));
    }

    [Fact]
    public async Task The_summary_counts_each_order_once_and_a_reservation_only_by_its_last_day()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (a, b, there) = (await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(there.Id, "A-01", 5);
        var both = (await world.OrderedAsync((a.Id, 2), (b.Id, 2))).Header.Id;
        await world.OrderedAsync((there.Id, 1));
        await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(there.Id, 1)));
        Task<OrderSummary?> SummaryAsync() => world.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={world.Branch.Id}", Ct);

        Assert.Equal(new OrderSummary(3, 0, 0, 0, ToPick: 1), await SummaryAsync());
        await world.ReceiveAsync(a.Id, "A-01", 1);
        await world.ReceiveAsync(b.Id, BinAreas.IncomingCode, 1);
        await world.MoveDeliveryAsync(both, OrderTestData.Today.AddDays(-1));

        Assert.Equal(new OrderSummary(3, 0, 1, 1, ToPick: 1, Repeated: 1), await SummaryAsync());
        await world.Admin.ActedAsync(both, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), (await world.Admin.ReservationAsync(both)).Header.Version));
        Assert.Equal(new OrderSummary(2, 0, 0, 0, ToPick: 1), await SummaryAsync());
    }

    [Fact]
    public async Task A_receipt_names_the_open_orders_that_wait_for_its_products_to_whoever_sees_orders()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (wanted, other) = (await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var normal = await world.OrderedAsync((wanted.Id, 2));
        var urgent = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(wanted.Id, 1)) with { Priority = OrderPriority.Urgent })).Order;
        await world.OrderedAsync((other.Id, 1));
        var receiver = await world.OperatorAsync([InventoryPermissions.ReceivingView]);

        var receipt = await world.Admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        receipt = await world.Admin.SavedLineAsync(receipt.Id, Guid.NewGuid(), ReceiptTestData.Line(wanted.Id, 5));
        var plain = await receiver.ReceiptAsync(receipt.Id);
        Assert.Equal([(urgent.Header.Code, OrderPriority.Urgent), (normal.Header.Code, OrderPriority.Normal)], receipt.WaitingOrders.Select(w => (w.Code, w.Priority)));
        Assert.Empty(plain.WaitingOrders);
        await world.Admin.ActedAsync(urgent.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), urgent.Header.Version));
        Assert.Equal([normal.Header.Id], (await world.Admin.ReceiptAsync(receipt.Id)).WaitingOrders.Select(w => w.Id));
    }
}
