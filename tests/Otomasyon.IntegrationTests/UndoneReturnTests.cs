using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Undoing "Rafa geri al" brings the goods back to the order and changes nothing it wants (T2-09, K3): what is over of it is
/// to be put back again, so nothing is given twice and the order does not grow by itself (engine review of T2-04, E-1).
/// </summary>
public sealed class UndoneReturnTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>An order of ten whose goods were picked and went back to the shelf; 30 on the shelf in all.</summary>
    private async Task<(StockWorld World, Guid Product, Guid Order, Guid Return)> ReturnedAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, other) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(product.Id, "A-01", 30);
        await world.ReceiveAsync(other.Id, "A-01", 5);
        var order = (await world.OrderedAsync((product.Id, 10), (other.Id, 1))).Header.Id;
        await PickAsync(world, order, product.Id);
        return (world, product.Id, order, await ReturnAsync(world, order, product.Id, 10));
    }

    private static async Task<Guid> PickAsync(StockWorld world, Guid order, Guid product, decimal quantity = 10)
    {
        if ((await world.Admin.ReservationAsync(order)).OpenPickList is { } open)
        {
            using var closed = await world.Admin.ClosePickListAsync(open.Id, "Yeniden toplanacak");
            Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync(Ct));
        }

        var list = await world.Admin.PickListOpenedAsync(order);
        return (await world.Admin.PickedAsync(
            list.Header.Id, new PickLineRequest(list.Lines.Single(l => l.ProductId == product).Id, world.Bin("A-01").Id, quantity))).Operation.MovementId;
    }

    private static async Task<Guid> ReturnAsync(StockWorld world, Guid order, Guid product, decimal quantity) =>
        (await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, quantity, world.Bin("A-01").Id)]))).Operation!.MovementId;

    private static async Task<Guid> DeliverFromShelfAsync(StockWorld world, Guid order, Guid product, decimal quantity) =>
        (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, quantity) { FromBinId = world.Bin("A-01").Id }]))).Operation!.MovementId;

    private static async Task UndoneAsync(StockWorld world, Guid movement)
    {
        var reason = (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movement}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(decimal Wanted, decimal Delivered, decimal Held, decimal PutBack)> LineAsync(StockWorld world, Guid order, Guid product)
    {
        var line = (await world.Admin.ReservationAsync(order)).Lines.Single(l => l.ProductId == product);
        return (line.Quantity ?? 0m, line.Delivered, line.Remaining, line.PutBack);
    }

    [Fact]
    public async Task Goods_the_order_was_given_another_way_since_come_back_to_be_put_back_again()
    {
        var (world, product, order, back) = await ReturnedAsync();
        var given = await DeliverFromShelfAsync(world, order, product, 10);

        await UndoneAsync(world, back);

        Assert.Equal((10m, 10m, 10m, 10m), await LineAsync(world, order, product));
        Assert.Equal(10m, await world.QuantityAsync(product, "A-01"));
        await world.AssertOrderHoldsAsync(order, 10m, product);

        // With that delivery undone as well, the order wants what lies there.
        await UndoneAsync(world, given);
        Assert.Equal((10m, 0m, 10m, 0m), await LineAsync(world, order, product));
    }

    [Fact]
    public async Task Two_returns_of_the_same_goods_undone_leave_what_is_over_to_be_put_back()
    {
        var (world, product, order, first) = await ReturnedAsync();
        await PickAsync(world, order, product);
        var second = await ReturnAsync(world, order, product, 10);

        await UndoneAsync(world, first);
        Assert.Equal((10m, 0m, 10m, 0m), await LineAsync(world, order, product));
        await UndoneAsync(world, second);

        Assert.Equal((10m, 0m, 20m, 10m), await LineAsync(world, order, product));
        await world.AssertOrderHoldsAsync(order, 10m, product);
    }

    [Theory]
    [InlineData(4, 0, 6)] // lowered since
    [InlineData(0, 0, 10)] // taken off the order since
    [InlineData(4, 4, 10)] // lowered and delivered
    public async Task A_quantity_lowered_since_stays_as_it_is(decimal lowered, decimal delivered, decimal putBack)
    {
        var (world, product, order, back) = await ReturnedAsync();
        await world.QuantitySetAsync(order, product, lowered);
        if (delivered > 0)
        {
            await DeliverFromShelfAsync(world, order, product, delivered);
        }

        await UndoneAsync(world, back);

        Assert.Equal((lowered, delivered, 10m, putBack), await LineAsync(world, order, product));
        await world.AssertOrderHoldsAsync(order, putBack, product);
    }

    /// <summary>An order of ten, all picked, lowered to six with four put back; the return's movement.</summary>
    private async Task<(StockWorld World, Guid Product, Guid Order, Guid Return)> LoweredAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, order, _) = await world.PickedOrderAsync(10, 10);
        await world.QuantitySetAsync(order, product, 6);
        return (world, product, order, await ReturnAsync(world, order, product, 4));
    }

    /// <summary>Engine review 2, E-9: the order they are undone in does not matter.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_lowerings_are_undone_in_either_order(bool oldestFirst)
    {
        var (world, product, order, first) = await LoweredAsync();
        await world.QuantitySetAsync(order, product, 3);
        var second = await ReturnAsync(world, order, product, 3);

        foreach (var movement in oldestFirst ? new[] { first, second } : [second, first])
        {
            await UndoneAsync(world, movement);
        }

        Assert.Equal((3m, 0m, 10m, 7m), await LineAsync(world, order, product));
        await world.AssertOrderHoldsAsync(order, 7m, product);
    }

    [Fact]
    public async Task What_went_back_before_and_after_a_cancellation_comes_back_to_the_cancelled_order()
    {
        var (world, product, order, lowering) = await LoweredAsync();
        await world.CancelledAsync(order);
        var cancellation = await ReturnAsync(world, order, product, 6);
        Assert.False((await world.Admin.ReservationAsync(order)).Header.IsOpen);

        await UndoneAsync(world, lowering);
        await UndoneAsync(world, cancellation);

        Assert.Equal((6m, 0m, 10m, 10m), await LineAsync(world, order, product));
        Assert.True((await world.Admin.ReservationAsync(order)).Header is { IsOpen: true, CancelledAt: not null });
        await world.AssertOrderHoldsAsync(order, 10m, product);
    }

    /// <summary>Engine review 2, E-10: the goods were replaced from the shelf already, so all that comes back is over.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_replaced_from_the_shelf_come_back_to_be_put_back(bool delivered)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 20);
        var order = (await world.OrderedAsync((product, 10))).Header.Id;
        await PickAsync(world, order, product, 6);
        var back = await ReturnAsync(world, order, product, 6);
        await world.QuantitySetAsync(order, product, 4);
        await (delivered ? DeliverFromShelfAsync(world, order, product, 4) : PickAsync(world, order, product, 4));

        await UndoneAsync(world, back);

        Assert.Equal(delivered ? (4m, 4m, 6m, 6m) : (4m, 0m, 10m, 6m), await LineAsync(world, order, product));
        Assert.True((await world.Admin.ReservationAsync(order)).Header.IsOpen);
        await world.AssertOrderHoldsAsync(order, 6m, product);
    }

    [Fact]
    public async Task A_return_of_a_reservation_that_is_an_order_by_now_leaves_it_what_it_wants()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 20);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 10)))).Order.Header.Id;
        var back = await ReturnAsync(world, order, product, 4);
        await world.Admin.ActedAsync(order, "convert", new ConvertOrderRequest(Key, await world.VersionAsync(order)));

        await UndoneAsync(world, back);

        Assert.Equal((6m, 0m, 10m, 4m), await LineAsync(world, order, product));
        await world.AssertOrderHoldsAsync(order, 4m, product);
    }
}
