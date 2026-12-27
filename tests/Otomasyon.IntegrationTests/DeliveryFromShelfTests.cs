using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-04, K17 and K18 (S13): an order nobody picked is delivered straight from a shelf, bounded by what it wants, and a
/// delivery like that undone gives the order its goods back.
/// </summary>
public sealed class DeliveryFromShelfTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static DeliverLine Shelf(StockWorld world, Guid productId, decimal quantity, string bin = "A-01") =>
        new(productId, quantity) { FromBinId = world.Bin(bin).Id };

    private async Task<(StockWorld World, Guid ProductId)> StockedAsync(decimal quantity)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", quantity);
        return (world, product.Id);
    }

    private static async Task<HttpStatusCode> ReverseAsync(StockWorld world, Guid movementId)
    {
        var reason = (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        return response.StatusCode;
    }

    [Fact]
    public async Task An_order_nobody_picked_is_delivered_from_the_shelf_out_of_its_own_allocation()
    {
        var (world, product) = await StockedAsync(8);
        var order = await world.OrderedAsync((product, 5));

        var result = await world.Admin.ActedAsync(order.Header.Id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 3)]));

        Assert.Equal((5m, 3m, 0m, 2m, 0m, 3m), result.Order.State());
        Assert.Equal((world.Bin("A-01").Id, (Guid?)null, 3m), (Assert.Single(result.Operation!.Lines).FromBinId!.Value, result.Operation.Lines[0].ToBinId, result.Operation.Lines[0].Quantity));
        Assert.NotNull(result.Operation.DeliveryNoteCode);
        var movement = await world.MovementAsync(result.Operation.MovementId);
        Assert.Equal((MovementKind.Deliver, DocumentKind.CustomerOrder, order.Header.Id, (Guid?)order.Header.PartyId),
            (movement.Kind, movement.DocumentKind, movement.DocumentId, movement.PartyId));
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));

        var done = await world.Admin.ActedAsync(order.Header.Id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 2)]));
        Assert.False(done.Order.Header.IsOpen);
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Goods_set_aside_and_goods_of_a_shelf_go_in_one_movement_with_one_slip()
    {
        var (world, product) = await StockedAsync(10);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header;
        var order = (await world.Admin.ActedAsync(reservation.Id, "convert", new ConvertOrderRequest(Key, reservation.Version))).Order.Header;
        await world.Admin.ActedAsync(order.Id, "quantities", new ChangeOrderQuantitiesRequest(Key, order.Version, [new OrderQuantity(product, 6)]));

        var form = new DeliverOrderRequest(Key, [new DeliverLine(product, 2), Shelf(world, product, 3)]);
        var result = await world.Admin.ActedAsync(order.Id, "deliver", form);
        var again = await world.Admin.ActedAsync(order.Id, "deliver", form);

        Assert.Equal((6m, 5m, 0m, 1m, 0m, 4m), result.Order.State());
        Assert.Equal([3m, 2m], result.Operation!.Lines.Select(l => l.Quantity).OrderDescending());
        Assert.Single(result.Order.DeliveryNotes);
        Assert.Equal((result.Operation.MovementId, true, result.Operation.DeliveryNoteCode),
            (again.Operation!.MovementId, again.Operation.AlreadyPosted, again.Operation.DeliveryNoteCode));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task More_than_the_order_wants_is_refused_and_never_raises_it()
    {
        var (world, product) = await StockedAsync(20);
        var order = await world.OrderedAsync((product, 5));
        var id = order.Header.Id;
        await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 2)]));
        var before = await world.MovementCountAsync();

        using var more = await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 4)]));
        using var split = await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 2), Shelf(world, product, 2)]));

        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (more.StatusCode, split.StatusCode));
        var problem = await StockOperationTestData.ProblemAsync(more);
        Assert.Equal((OrderRules.OverOrderMessage, "lines[0].quantity", 3m),
            (problem.GetProperty("detail").GetString(), problem.GetProperty("field").GetString(), problem.GetProperty("available").GetDecimal()));
        Assert.Equal((5m, 2m, 0m, 3m, 0m, 15m), (await world.Admin.ReservationAsync(id)).State());
        Assert.Equal(before, await world.MovementCountAsync());
    }

    [Fact]
    public async Task Free_goods_go_to_a_line_that_waits_but_goods_allocated_to_others_need_the_override()
    {
        var (world, product) = await StockedAsync(4);
        var other = await world.OrderedAsync((product, 3));
        var order = await world.OrderedAsync((product, 5));
        Assert.Equal(1m, order.State().Allocated);
        await world.ReceiveAsync(product, "A-01", 2);
        var id = order.Header.Id;

        var freeOnes = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 3)]));
        var form = new DeliverOrderRequest(Key, [Shelf(world, product, 1)]);
        using var refused = await world.Admin.OrderActionAsync(id, "deliver", form);
        using var seller = await world.OperatorAsync([InventoryPermissions.ReservationsDeliver, InventoryPermissions.ReservationsView]);
        using var forbidden = await seller.OrderActionAsync(id, "deliver", form with { OverrideAllocation = true });
        var taken = await world.Admin.ActedAsync(id, "deliver", form with { OverrideAllocation = true });

        Assert.Equal((5m, 3m, 0m, 0m, 2m, 0m), freeOnes.Order.State());
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Forbidden), (refused.StatusCode, forbidden.StatusCode));
        Assert.Equal(other.Header.Code, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("orders")[0].GetProperty("code").GetString());
        Assert.Equal(4m, taken.Order.State().Delivered);
        Assert.Equal(2m, await world.AllocatedAsync(other.Header.Id, product));
        await world.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task Only_an_order_gives_from_a_shelf_and_only_its_products_from_a_shelf_that_may_give()
    {
        var (world, product) = await StockedAsync(10);
        var stranger = await world.BearingAsync();
        await world.ReceiveAsync(stranger.Id, "A-01", 2);
        await world.ReceiveAsync(product, "A-02", 5);
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header.Id;
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        await world.SetCountLockAsync("A-02", Guid.NewGuid());

        async Task<(HttpStatusCode, string?)> Refused(Guid id, params DeliverLine[] lines)
        {
            using var response = await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(Key, lines));
            return response.StatusCode == HttpStatusCode.BadRequest
                ? (response.StatusCode, (await StockOperationTestData.FieldErrorAsync(response)).Field)
                : (response.StatusCode, null);
        }

        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].fromBinId"), await Refused(reservation, Shelf(world, product, 1)));
        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].productId"), await Refused(order, Shelf(world, stranger.Id, 1)));
        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].fromBinId"), await Refused(order, new DeliverLine(product, 1) { FromBinId = elsewhere.Bin("A-01").Id }));
        Assert.Equal(HttpStatusCode.BadRequest, (await Refused(order, new DeliverLine(product, 1) { FromBinId = world.Area(BinKind.Reserved).Id })).Item1);
        Assert.Equal(HttpStatusCode.BadRequest, (await Refused(order, new DeliverLine(product, 1) { FromBinId = world.Area(BinKind.Damaged).Id })).Item1);
        Assert.False((int)(await Refused(order, Shelf(world, product, 1, "A-02"))).Item1 < 400);
        // Without lines it is what lies in the areas, and this order has nothing there.
        using var rest = await world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key));
        Assert.Equal(("reservation", CustomerOrderService.NothingHeldMessage), await StockOperationTestData.FieldErrorAsync(rest));
        Assert.Equal(0m, (await world.Admin.ReservationAsync(order)).State().Delivered);
    }

    [Fact]
    public async Task A_batch_and_a_condition_may_be_named_on_the_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3, condition: world.Open);
        await world.ReceiveAsync(product.Id, "A-01", 3, OrderTestData.Today.AddDays(-9), world.Boxed);
        var boxed = (await world.QuantsAsync(product.Id)).Single(q => q.ConditionId == world.Boxed);
        var order = await world.OrderedAsync((product.Id, 2));

        var result = await world.Admin.ActedAsync(order.Header.Id, "deliver",
            new DeliverOrderRequest(Key, [Shelf(world, product.Id, 2) with { BatchId = boxed.BatchId, ConditionId = world.Boxed }]));

        var line = Assert.Single(result.Operation!.Lines);
        Assert.Equal((boxed.BatchId, (Guid?)world.Boxed), (line.BatchId, line.FromConditionId));
    }

    [Fact]
    public async Task A_delivery_from_the_shelf_undone_gives_the_order_its_goods_back()
    {
        var (world, product) = await StockedAsync(5);
        var order = await world.OrderedAsync((product, 5));
        var id = order.Header.Id;
        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 5)]));
        Assert.False(delivered.Order.Header.IsOpen);

        Assert.Equal(HttpStatusCode.OK, await ReverseAsync(world, delivered.Operation!.MovementId));

        // K18: as with picked goods, they are the order's again; else someone else could buy them meanwhile.
        var after = await world.Admin.ReservationAsync(id);
        Assert.Equal((true, (5m, 0m, 0m, 5m, 0m, 0m)), (after.Header.IsOpen, after.State()));
        Assert.True(after.DeliveryNotes.Single().IsCancelled);
        Assert.Equal([0m], await world.AssertAllocationsAsync(product));
        Assert.Contains(await world.EventsAsync(id), e => e.Kind == OrderEventKind.Allocated && e.PreviousQuantity == 0m && e.Quantity == 5m);
    }

    [Fact]
    public async Task What_comes_back_is_bounded_by_what_is_still_wanted_and_nothing_when_cancelled()
    {
        var (world, product) = await StockedAsync(6);
        var lowered = (await world.OrderedAsync((product, 4))).Header.Id;
        var first = await world.Admin.ActedAsync(lowered, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 2)]));
        await world.Admin.ActedAsync(lowered, "quantities",
            new ChangeOrderQuantitiesRequest(Key, first.Order.Header.Version, [new OrderQuantity(product, 3)]));
        await ReverseAsync(world, first.Operation!.MovementId);
        Assert.Equal((3m, 0m, 0m, 3m, 0m, 3m), (await world.Admin.ReservationAsync(lowered)).State());

        var cancelled = (await world.OrderedAsync((product, 3))).Header.Id;
        var second = await world.Admin.ActedAsync(cancelled, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product, 1)]));
        await world.Admin.ActedAsync(cancelled, "cancel", new CancelOrderRequest(Key, second.Order.Header.Version));
        await ReverseAsync(world, second.Operation!.MovementId);

        var after = await world.Admin.ReservationAsync(cancelled);
        Assert.False(after.Header.IsOpen);
        Assert.Equal((0m, 0m), (after.State().Allocated, after.State().Held));
        Assert.Equal([3m], await world.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Deliveries_from_the_shelf_at_once_never_give_more_than_the_order_wants()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        for (var round = 0; round < 20; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 10);
            var order = (await world.OrderedAsync((product.Id, 3))).Header.Id;

            var responses = await StartLine.RunAsync(4, _ => world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key, [Shelf(world, product.Id, 2)])));

            Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
            Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.OK), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
            Assert.Equal((3m, 2m, 0m, 1m, 0m, 7m), (await world.Admin.ReservationAsync(order)).State());
            Assert.Equal(1, await world.InventoryAsync(db => db.DeliveryNotes.CountAsync(n => n.OrderId == order, Ct)));
            await world.AssertAllocationsAsync(product.Id);
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }
}
