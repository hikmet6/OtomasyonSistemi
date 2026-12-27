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

    private static async Task PickAsync(StockWorld world, Guid order, Guid product)
    {
        if ((await world.Admin.ReservationAsync(order)).OpenPickList is { } open)
        {
            using var closed = await world.Admin.ClosePickListAsync(open.Id, "Yeniden toplanacak");
            Assert.True(closed.IsSuccessStatusCode, await closed.Content.ReadAsStringAsync(Ct));
        }

        var list = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines.Single(l => l.ProductId == product).Id, world.Bin("A-01").Id, 10));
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
