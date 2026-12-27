using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Undoing a movement of an order may bring its quantity back up to what it was when that movement was written, never beyond
/// (engine review of T2-04, E-1): the goods would otherwise be given twice and the order grow by itself.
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
        var back = await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product.Id, 10, world.Bin("A-01").Id)]));
        return (world, product.Id, order, back.Operation!.MovementId);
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

    private static async Task<(HttpStatusCode Status, string Text)> ReverseAsync(StockWorld world, Guid movement)
    {
        var reason = (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movement}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        return (response.StatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<OrderLine> LineAsync(StockWorld world, Guid order, Guid product) =>
        (await world.Admin.ReservationAsync(order)).Lines.Single(l => l.ProductId == product);

    [Fact]
    public async Task A_return_is_not_undone_once_the_order_was_given_its_goods_another_way()
    {
        var (world, product, order, back) = await ReturnedAsync();
        var given = await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 10) { FromBinId = world.Bin("A-01").Id }]));

        var (status, text) = await ReverseAsync(world, back);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("bu arada teslim edildi", System.Text.RegularExpressions.Regex.Unescape(text), StringComparison.Ordinal);
        var line = await LineAsync(world, order, product);
        Assert.Equal((10m, 10m, 0m), (line.Quantity, line.Delivered, line.Remaining));
        Assert.Equal(20m, await world.QuantityAsync(product, "A-01"));
        await world.AssertOrderHoldsAsync(order, product);

        // With that delivery undone the return can be undone as well.
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, given.Operation!.MovementId)).Status);
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, back)).Status);
        line = await LineAsync(world, order, product);
        Assert.Equal((10m, 0m, 10m), (line.Quantity, line.Delivered, line.Remaining));
    }

    [Fact]
    public async Task Two_returns_of_the_same_goods_are_not_both_undone()
    {
        var (world, product, order, first) = await ReturnedAsync();
        await PickAsync(world, order, product);
        var second = await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 10, world.Bin("A-01").Id)]));

        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, first)).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await ReverseAsync(world, second.Operation!.MovementId)).Status);

        Assert.Equal((10m, 10m), await LineAsync(world, order, product) is var line ? (line.Quantity, line.Remaining) : default);
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Theory]
    [InlineData(4, 0, true)] // lowered since: what it was comes back
    [InlineData(0, 0, true)] // taken off the order since
    [InlineData(4, 4, false)] // lowered and delivered: 14 is more than it ever wanted
    public async Task A_quantity_lowered_since_comes_back_to_what_it_was_and_no_further(decimal lowered, decimal delivered, bool undone)
    {
        var (world, product, order, back) = await ReturnedAsync();
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        await world.Admin.ActedAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, lowered)]));
        if (delivered > 0)
        {
            await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, delivered) { FromBinId = world.Bin("A-01").Id }]));
        }

        Assert.Equal(undone ? HttpStatusCode.OK : HttpStatusCode.Conflict, (await ReverseAsync(world, back)).Status);

        var line = await LineAsync(world, order, product);
        Assert.Equal(undone ? (10m, 0m, 10m) : (lowered, delivered, 0m), (line.Quantity ?? 0m, line.Delivered, line.Remaining));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task A_return_written_with_the_smaller_quantity_brings_the_larger_one_back()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 10);
        var order = (await world.OrderedAsync((product, 10))).Header.Id;
        await PickAsync(world, order, product);
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        var lowered = await world.Admin.ActedAsync(order, "quantities",
            new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 6)], [new ReturnLine(product, 4, world.Bin("A-01").Id)]));

        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, lowered.Operation!.MovementId)).Status);

        var line = await LineAsync(world, order, product);
        Assert.Equal((10m, 10m), (line.Quantity, line.Remaining));
        await world.AssertOrderHoldsAsync(order, product);
    }

    /// <summary>An order of ten, all picked, lowered to six with four taken back; the return's movement.</summary>
    private async Task<(StockWorld World, Guid Product, Guid Order, Guid Return)> LoweredAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 10);
        var order = (await world.OrderedAsync((product, 10))).Header.Id;
        await PickAsync(world, order, product);
        return (world, product, order, await LowerAsync(world, order, product, 6, 4));
    }

    private static async Task<Guid> LowerAsync(StockWorld world, Guid order, Guid product, decimal quantity, decimal back)
    {
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        return (await world.Admin.ActedAsync(order, "quantities", new ChangeOrderQuantitiesRequest(
            Key, version, [new OrderQuantity(product, quantity)], [new ReturnLine(product, back, world.Bin("A-01").Id)]))).Operation!.MovementId;
    }

    /// <summary>Engine review 2, E-9: the undone ones count too, so the order they are undone in does not matter.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_lowerings_are_undone_in_either_order(bool oldestFirst)
    {
        var (world, product, order, first) = await LoweredAsync();
        var second = await LowerAsync(world, order, product, 3, 3);

        foreach (var movement in oldestFirst ? new[] { first, second } : [second, first])
        {
            var (status, text) = await ReverseAsync(world, movement);
            Assert.True(status == HttpStatusCode.OK, text);
        }

        var line = await LineAsync(world, order, product);
        Assert.Equal((10m, 10m), (line.Quantity, line.Remaining));
        await world.AssertOrderHoldsAsync(order, product);
    }

    [Fact]
    public async Task A_lowering_and_the_cancellation_after_it_are_undone_oldest_first()
    {
        var (world, product, order, lowering) = await LoweredAsync();
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        var cancellation = (await world.Admin.ActedAsync(order, "cancel", new CancelOrderRequest(Key, version))).Operation!.MovementId;

        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, lowering)).Status);
        var (status, text) = await ReverseAsync(world, cancellation);
        Assert.True(status == HttpStatusCode.OK, text);

        var line = await LineAsync(world, order, product);
        Assert.Equal((10m, 10m), (line.Quantity, line.Remaining));
        await world.AssertOrderHoldsAsync(order, product);
    }

    /// <summary>Engine review 2, E-10: within the limit, but the goods were replaced from the shelf already.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_replaced_from_the_shelf_do_not_come_back_as_well(bool delivered)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 20);
        var order = (await world.OrderedAsync((product, 10))).Header.Id;
        await PickAsync(world, order, product, 6);
        var back = (await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 6, world.Bin("A-01").Id)]))).Operation!.MovementId;
        var version = (await world.Admin.ReservationAsync(order)).Header.Version;
        await world.Admin.ActedAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 4)]));
        var taking = delivered
            ? (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 4) { FromBinId = world.Bin("A-01").Id }]))).Operation!.MovementId
            : await PickAsync(world, order, product, 4);

        var (status, text) = await ReverseAsync(world, back);

        Assert.Equal(HttpStatusCode.Conflict, status);
        Assert.Contains("bu arada teslim edildi", System.Text.RegularExpressions.Regex.Unescape(text), StringComparison.Ordinal);
        Assert.Equal(4m, (await LineAsync(world, order, product)).Quantity);

        // Once that taking is undone nothing is given twice.
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, taking)).Status);
        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, back)).Status);
        var line = await LineAsync(world, order, product);
        Assert.Equal((6m, 6m), (line.Quantity, line.Remaining));
        await world.AssertOrderHoldsAsync(order, product);
    }

    /// <summary>P-24: goods taken since that went back as well replaced nothing; what they are followed by does not count for them.</summary>
    [Fact]
    public async Task Goods_taken_since_and_given_back_do_not_keep_an_older_return_from_being_undone()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 20);
        var order = (await world.OrderedAsync((product, 10))).Header.Id;
        await PickAsync(world, order, product, 6);
        var first = await ReturnAsync(6);
        await PickAsync(world, order, product, 5);
        var second = await ReturnAsync(5);
        await QuantityAsync(4);

        var (status, text) = await ReverseAsync(world, first);
        Assert.True(status == HttpStatusCode.OK, text);
        Assert.Equal((6m, 6m), await LineAsync(world, order, product) is var line ? (line.Quantity, line.Remaining) : default);
        Assert.Equal(HttpStatusCode.Conflict, (await ReverseAsync(world, second)).Status); // 11 is more than it ever wanted
        await world.AssertOrderHoldsAsync(order, product);

        // Given back first and taken again after it: that taking stands for the goods, so nothing comes back beside it.
        var third = await ReturnAsync(3);
        await ReturnAsync(3);
        await QuantityAsync(3);
        await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 3) { FromBinId = world.Bin("A-01").Id }]));
        Assert.Equal(HttpStatusCode.Conflict, (await ReverseAsync(world, third)).Status);
        Assert.Equal((3m, 3m), await LineAsync(world, order, product) is var closed ? (closed.Quantity, closed.Delivered) : default);

        async Task<Guid> ReturnAsync(decimal quantity) =>
            (await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, quantity, world.Bin("A-01").Id)]))).Operation!.MovementId;

        async Task QuantityAsync(decimal quantity) => await world.Admin.ActedAsync(
            order, "quantities", new ChangeOrderQuantitiesRequest(Key, (await world.Admin.ReservationAsync(order)).Header.Version, [new OrderQuantity(product, quantity)]));
    }

    [Fact]
    public async Task A_return_of_a_reservation_that_is_an_order_by_now_is_held_to_what_the_reservation_held()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 20);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 10)))).Order.Header.Id;
        var first = await world.Admin.ActedAsync(reservation, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 4, world.Bin("A-01").Id)]));
        var version = (await world.Admin.ReservationAsync(reservation)).Header.Version;
        var order = (await world.Admin.ActedAsync(reservation, "convert", new ConvertOrderRequest(Key, version))).Order.Header;

        Assert.Equal(HttpStatusCode.OK, (await ReverseAsync(world, first.Operation!.MovementId)).Status);

        Assert.Equal((10m, 10m), await LineAsync(world, order.Id, product) is var line ? (line.Quantity, line.Remaining) : default);
        await world.AssertOrderHoldsAsync(order.Id, product);
    }
}
