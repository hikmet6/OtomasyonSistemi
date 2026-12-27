using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-04, K12 and K19: goods in Gidecekler go back to the shelves, the order is lowered or cancelled with them, and the page of what waits for delivery.</summary>
public sealed class PickingReturnTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>An order that was a reservation: two in Ayrılanlar from A-01, three picked into Gidecekler from A-02, one still on its open list.</summary>
    private async Task<(StockWorld World, Guid ProductId, Guid OrderId, Guid ListId)> BothAreasAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order.Header;
        await world.ReceiveAsync(product.Id, "A-02", 8);
        var order = (await world.Admin.ActedAsync(reservation.Id, "convert", new ConvertOrderRequest(Key, reservation.Version))).Order.Header;
        await world.Admin.ActedAsync(order.Id, "quantities", new ChangeOrderQuantitiesRequest(Key, order.Version, [new OrderQuantity(product.Id, 6)]));
        var list = await world.Admin.PickListOpenedAsync(order.Id);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-02").Id, 3));
        return (world, product.Id, order.Id, list.Header.Id);
    }

    [Fact]
    public async Task Goods_go_back_from_Gidecekler_first_to_the_shelf_they_were_picked_from()
    {
        var (world, product, order, list) = await BothAreasAsync();
        var line = (await world.Admin.ReservationAsync(order)).Lines[0];
        Assert.Equal((5m, 3m, "A-02"), (line.Remaining, line.InOutgoing, line.SuggestedReturnBinCode));

        var back = await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 2)]));

        Assert.Equal((1m, 2m), (await world.InAreaAsync(order, BinKind.Outgoing), await world.InAreaAsync(order, BinKind.Reserved)));
        Assert.Equal(7m, await world.QuantityAsync(product, "A-02"));
        // What went back is still wanted and allocated to the order again; the list and its line stay as they were.
        Assert.Equal((6m, 0m, 3m, 3m, 0m, 4m), back.Order.State());
        Assert.Equal((list, 1m), (back.Order.OpenPickList!.Id, (await world.Admin.PickListAsync(list)).Lines[0].Remaining));

        var rest = await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, world.Bin("A-03").Id)]));
        Assert.Equal((0m, 0m, 3m), (await world.InAreaAsync(order, BinKind.Outgoing), await world.InAreaAsync(order, BinKind.Reserved), await world.QuantityAsync(product, "A-03")));
        Assert.Equal(1, await world.InventoryAsync(db => db.StockMovements.CountAsync(m => m.Id == rest.Operation!.MovementId && m.Kind == MovementKind.Unreserve, Ct)));
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task Taking_picked_goods_back_opens_no_list()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = (await world.OrderedAsync((product.Id, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 5));

        var back = await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key));

        Assert.Null(back.Order.OpenPickList);
        Assert.Equal(PickCloseKind.Completed, (await world.Admin.PickListAsync(list.Header.Id)).Header.CloseKind);
        Assert.Equal((5m, 0m, 0m, 5m, 0m, 0m), back.Order.State());
        Assert.Equal(5m, Assert.Single((await world.Admin.PickListOpenedAsync(order)).Lines).Planned);
    }

    [Fact]
    public async Task The_quantity_goes_below_the_picked_goods_only_with_goods_taken_back()
    {
        var (world, product, order, _) = await BothAreasAsync();
        ChangeOrderQuantitiesRequest To(byte[] version, params ReturnLine[] returns) => new(Key, version, [new OrderQuantity(product, 1)], returns);
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;

        using var without = await world.Admin.OrderActionAsync(order, "quantities", To(version));
        var refused = await StockOperationTestData.FieldErrorAsync(without);
        Assert.Equal("lines[0].quantity", refused.Field);
        Assert.StartsWith("5 Ayrılanlar ve Gidecekler'de", refused.Message, StringComparison.Ordinal);

        var lowered = await world.Admin.ActedAsync(order, "quantities", To(version, new ReturnLine(product, 4)));
        Assert.Equal((1m, 0m, 1m, 0m, 0m, 9m), lowered.Order.State());
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task A_cancellation_empties_both_areas_in_one_movement_and_closes_the_list_with_it()
    {
        var (world, product, order, list) = await BothAreasAsync();
        await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 1)]));
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;

        using var response = await world.Admin.OrderActionAsync(order, "cancel", new CancelOrderRequest(Key, version, "Vazgeçti"));
        var cancelled = await PickingTestData.ReadAsync<OrderOperationResult>(response);
        var (closedAt, kind, cancelledAt) = await world.InventoryAsync(async db => (
            await db.PickLists.Where(l => l.Id == list).Select(l => l.ClosedAt).SingleAsync(Ct),
            await db.PickLists.Where(l => l.Id == list).Select(l => l.CloseKind).SingleAsync(Ct),
            await db.CustomerOrders.Where(o => o.Id == order).Select(o => o.CancelledAt).SingleAsync(Ct)));

        // Closed by the cancellation itself, not by the next read.
        Assert.Equal((PickCloseKind.SourceDone, cancelledAt), (kind, closedAt));
        Assert.Equal((6m, 1m, 0m, 0m, 0m, 9m), cancelled.Order.State());
        Assert.Equal((0m, 0m), (await world.InAreaAsync(order, BinKind.Outgoing), await world.InAreaAsync(order, BinKind.Reserved)));
        Assert.Equal(1, await world.InventoryAsync(db => db.StockMovements.CountAsync(m => m.DocumentId == order && m.Kind == MovementKind.Unreserve, Ct)));
        // The slip of what was delivered stays.
        Assert.False(Assert.Single(cancelled.Order.DeliveryNotes).IsCancelled);
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task The_cancellation_of_an_order_not_picked_yet_closes_its_list_too()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.OrderedAsync((product.Id, 5));
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);

        await world.Admin.ActedAsync(order.Header.Id, "cancel", new CancelOrderRequest(Key, (await world.Admin.ReservationAsync(order.Header.Id)).Header.Version));

        var (closed, cancelled) = await world.InventoryAsync(async db => (
            await db.PickLists.AsNoTracking().SingleAsync(l => l.Id == list.Header.Id, Ct), await db.CustomerOrders.AsNoTracking().SingleAsync(o => o.Id == order.Header.Id, Ct)));
        Assert.Equal((PickCloseKind.SourceDone, cancelled.CancelledAt), (closed.CloseKind, closed.ClosedAt));
    }

    [Fact]
    public async Task What_waits_for_delivery_is_listed_by_document_with_Ayrilanlar_when_asked()
    {
        var (world, product, order, _) = await BothAreasAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 1)))).Order.Header;
        await world.OrderedAsync((product, 1));
        async Task<OutgoingOrderPage> Page(HttpClient client, string more) =>
            (await client.GetFromJsonAsync<OutgoingOrderPage>($"/api/orders/outgoing?branchId={world.Branch.Id}{more}", Ct))!;

        var waiting = Assert.Single((await Page(world.Admin, string.Empty)).Items);
        Assert.Equal((order, CustomerOrderType.Order, 3m, 2m), (waiting.OrderId, waiting.Type, waiting.Outgoing, waiting.Reserved));
        var line = Assert.Single(waiting.Lines);
        Assert.Equal((product, 3m, 2m), (line.ProductId, line.Outgoing, line.Reserved));

        var all = await Page(world.Admin, "&includeReserved=true");
        Assert.Equal(2, all.Total);
        Assert.Equal(new[] { order, reservation.Id }.Order(), all.Items.Select(i => i.OrderId).Order());
        Assert.Equal([reservation.Id], (await Page(world.Admin, $"&includeReserved=true&partyId={customer.Id}")).Items.Select(i => i.OrderId));
        Assert.Equal([order], (await Page(world.Admin, $"&includeReserved=true&q={waiting.Code.ToLowerInvariant()}")).Items.Select(i => i.OrderId));
        Assert.Equal((2, 1), ((await Page(world.Admin, "&includeReserved=true&take=1")).Total, (await Page(world.Admin, "&includeReserved=true&take=1")).Items.Count));

        using var viewer = await world.OperatorAsync([InventoryPermissions.ReservationsView], Modules.Identity.Contracts.BranchAccessLevel.View);
        Assert.Single((await Page(viewer, string.Empty)).Items);
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "A-01");
        using var stranger = await elsewhere.OperatorAsync([InventoryPermissions.ReservationsView]);
        using var nobody = await world.OperatorAsync([InventoryPermissions.StockView]);
        using var forbidden = await stranger.GetAsync($"/api/orders/outgoing?branchId={world.Branch.Id}", Ct);
        using var noRight = await nobody.GetAsync("/api/orders/outgoing", Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (forbidden.StatusCode, noRight.StatusCode));
        Assert.Empty((await stranger.GetFromJsonAsync<OutgoingOrderPage>("/api/orders/outgoing", Ct))!.Items);
    }
}
