using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-04, K5, K7, K11, K12: what a picking does to the stock and to the order: goods go to Gidecekler under the order, use its
/// allocation up once, never raise what it wants, and every step can be undone.
/// </summary>
public sealed class PickingEngineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static string Key => StockOperationTestData.NewKey();

    private async Task<(StockWorld World, Guid ProductId, Guid OrderId, PickListDetail List)> OpenedAsync(decimal stock, decimal wanted)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", stock);
        var order = (await world.OrderedAsync((product.Id, wanted))).Header.Id;
        return (world, product.Id, order, await world.Admin.PickListOpenedAsync(order));
    }

    private static PickLineRequest From(StockWorld world, PickListDetail list, decimal quantity, string bin = "A-01", int line = 0) =>
        new(list.Lines[line].Id, world.Bin(bin).Id, quantity);

    [Fact]
    public async Task Picked_goods_leave_the_allocation_once_and_lie_in_Gidecekler_under_the_order()
    {
        var (world, product, order, list) = await OpenedAsync(8, 5);
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));

        var picked = await world.Admin.PickedAsync(list.Header.Id, From(world, list, 3));

        // Wanted, delivered, held, allocated, waiting, free: Satılabilir was lowered when the goods were allocated, not again.
        Assert.Equal((5m, 0m, 3m, 2m, 0m, 3m), (await world.Admin.ReservationAsync(order)).State());
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));
        Assert.Equal(3m, await world.InAreaAsync(order, BinKind.Outgoing));
        var movement = await world.MovementAsync(picked.Operation.MovementId);
        Assert.Equal((MovementKind.Pick, DocumentKind.CustomerOrder, order), (movement.Kind, movement.DocumentKind, movement.DocumentId));
        Assert.All(movement.Lines, l => Assert.Null(l.UnitPrice));
        Assert.Equal(3m, (await world.InventoryAsync(db => OrderGoods.ReadAsync(db, order, TestContext.Current.CancellationToken)))[product].Picked);
    }

    [Fact]
    public async Task Free_goods_are_picked_for_what_waits_and_goods_of_other_orders_only_with_the_override()
    {
        var (world, product, order, list) = await OpenedAsync(5, 5);
        var may = world.Actor with { MayOverrideAllocation = true };
        await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 3, world.Bin("A-01").Id)], OverrideAllocation: true), may);
        Assert.Equal(2m, await world.AllocatedAsync(order, product));
        await world.ReceiveAsync(product, "A-01", 1);

        await world.Admin.PickedAsync(list.Header.Id, From(world, list, 3));
        Assert.Equal((5m, 0m, 3m, 0m, 2m, 0m), (await world.Admin.ReservationAsync(order)).State());

        await world.ReceiveAsync(product, "A-01", 2);
        var other = await world.OrderedAsync((product, 2));
        var form = new PickRequest(Key, [From(world, list, 2)]);
        using var refused = await world.Admin.PickAsync(list.Header.Id, form);
        using var picker = await world.OperatorAsync(PickingTestData.Picker);
        using var forbidden = await picker.PickAsync(list.Header.Id, form with { OverrideAllocation = true });
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Forbidden), (refused.StatusCode, forbidden.StatusCode));
        var problem = await StockOperationTestData.ProblemAsync(refused);
        Assert.Equal((other.Header.Code, "lines[0].quantity"), (problem.GetProperty("orders")[0].GetProperty("code").GetString(), problem.GetProperty("field").GetString()));

        using var taken = await world.Admin.PickAsync(list.Header.Id, form with { OverrideAllocation = true });
        Assert.Equal(HttpStatusCode.OK, taken.StatusCode);
        Assert.Equal((5m, 0m, 5m, 0m, 0m, 0m), (await world.Admin.ReservationAsync(order)).State());
        Assert.Equal(0m, await world.AllocatedAsync(other.Header.Id, product));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task More_than_the_order_wants_is_refused_and_never_raises_it()
    {
        var (world, product, order, list) = await OpenedAsync(10, 5);
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        await world.Admin.ActedAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 3)]));

        using var more = await world.Admin.PickAsync(list.Header.Id, From(world, list, 4));

        Assert.Equal(HttpStatusCode.Conflict, more.StatusCode);
        var problem = await StockOperationTestData.ProblemAsync(more);
        Assert.Equal((OrderRules.OverOrderMessage, "lines[0].quantity", 3m),
            (problem.GetProperty("detail").GetString(), problem.GetProperty("field").GetString(), problem.GetProperty("available").GetDecimal()));
        Assert.Equal((5m, 0m, 3m), ((await world.Admin.PickListAsync(list.Header.Id)).Lines[0].Planned, 0m, (await world.Admin.PickListAsync(list.Header.Id)).Lines[0].Remaining));
        Assert.Equal((3m, 0m, 0m, 3m, 0m, 7m), (await world.Admin.ReservationAsync(order)).State());

        var picked = await world.Admin.PickedAsync(list.Header.Id, From(world, list, 3));
        Assert.Equal((false, (PickCloseKind?)PickCloseKind.SourceDone), (picked.List.Header.IsOpen, picked.List.Header.CloseKind));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task A_delivery_empties_Gidecekler_before_Ayrilanlar()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order.Header;
        var order = (await world.Admin.ActedAsync(reservation.Id, "convert", new ConvertOrderRequest(Key, reservation.Version))).Order.Header;
        await world.Admin.ActedAsync(order.Id, "quantities", new ChangeOrderQuantitiesRequest(Key, order.Version, [new OrderQuantity(product.Id, 5)]));
        var list = await world.Admin.PickListOpenedAsync(order.Id);
        await world.Admin.PickedAsync(list.Header.Id, From(world, list, 3));

        await world.Admin.ActedAsync(order.Id, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product.Id, 2)]));
        Assert.Equal((1m, 2m), (await world.InAreaAsync(order.Id, BinKind.Outgoing), await world.InAreaAsync(order.Id, BinKind.Reserved)));

        await world.Admin.ActedAsync(order.Id, "deliver", new DeliverOrderRequest(Key));
        Assert.Equal((0m, 0m), (await world.InAreaAsync(order.Id, BinKind.Outgoing), await world.InAreaAsync(order.Id, BinKind.Reserved)));
        Assert.False((await world.Admin.ReservationAsync(order.Id)).Header.IsOpen);
        await world.AssertOrderHoldsAsync(order.Id, product.Id);
    }

    [Fact]
    public async Task A_picking_and_its_delivery_are_undone_one_after_the_other()
    {
        var (world, product, order, list) = await OpenedAsync(6, 4);
        var picked = await world.Admin.PickedAsync(list.Header.Id, From(world, list, 4));
        var delivered = await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key));
        Assert.False(delivered.Order.Header.IsOpen);

        await world.ReverseByApiAsync(delivered.Operation!.MovementId);
        Assert.Equal(4m, await world.InAreaAsync(order, BinKind.Outgoing));
        Assert.Equal((4m, 0m, 4m, 0m, 0m, 2m), (await world.Admin.ReservationAsync(order)).State());

        await world.ReverseByApiAsync(picked.Operation.MovementId);
        Assert.Equal((4m, 0m, 0m, 4m, 0m, 2m), (await world.Admin.ReservationAsync(order)).State());
        var after = await world.Admin.PickListAsync(list.Header.Id);
        Assert.Equal((true, 0m, 4m), (after.Header.IsOpen, after.Lines[0].Picked, after.Lines[0].Remaining));
        Assert.True(Assert.Single(after.Lines[0].Parts).IsReversed);
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task Goods_that_are_not_on_the_shelf_are_refused_with_what_there_is()
    {
        var (world, product, _, list) = await OpenedAsync(5, 5);
        await world.MoveAsync(product, "A-01", "A-02", 3);

        using var response = await world.Admin.PickAsync(list.Header.Id, From(world, list, 5));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var problem = await StockOperationTestData.ProblemAsync(response);
        Assert.Equal((2m, "lines[0].quantity"), (problem.GetProperty("available").GetDecimal(), problem.GetProperty("field").GetString()));
        await world.AssertAllocationsAsync(product);
    }
}
