using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The engine holds allocated goods (T2-03, K9, K10): a sale and the like leave them to the orders, what already happened
/// (waste, damage, a count, a reversal) cuts the allocation, and an order's own goods never lower Satılabilir twice.
/// </summary>
public sealed class AllocationEngineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostingRequest Exit(StockWorld world, Guid productId, decimal quantity, MovementKind kind = MovementKind.Sale, string? key = null, bool over = false) =>
        new(kind, [StockWorld.Out(productId, quantity, world.Bin("A-01").Id)], key,
            Reason: kind is MovementKind.Sale ? null : "Deneme", OverrideAllocation: over);

    private static PostingLine IntoArea(StockWorld world, Guid productId, decimal quantity, BinKind area, DocumentRef document = default) =>
        new(productId, quantity, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(area).Id, Document: document));

    [Theory]
    [InlineData(MovementKind.Sale)]
    [InlineData(MovementKind.InternalUse)]
    [InlineData(MovementKind.Reserve)]
    public async Task What_is_a_choice_takes_the_free_goods_and_is_refused_past_them(MovementKind kind)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var order = await world.WriteOrderAsync(product.Id, 9, 7);
        PostingRequest Request(decimal quantity) => kind == MovementKind.Reserve
            ? new PostingRequest(kind, [IntoArea(world, product.Id, quantity, BinKind.Reserved, new DocumentRef(DocumentKind.CustomerOrder, Guid.NewGuid()))])
            : Exit(world, product.Id, quantity, kind);

        await world.PostedAsync(Request(1));
        var movements = await world.MovementCountAsync();
        var refused = await world.PostAsync(Request(3));

        Assert.Equal((PostingFailureCode.Allocated, 2m, "lines[0].quantity"), (refused.Failure!.Code, refused.Failure.Available, refused.Failure.Field));
        var holder = Assert.Single(refused.Failure.Orders!);
        Assert.Equal((order, (await world.OrderRowAsync(order)).Code, 7m), (holder.Id, holder.Code, holder.Quantity));
        Assert.Equal(movements, await world.MovementCountAsync());
        Assert.Equal((9m, 7m), (await world.QuantityAsync(product.Id, "A-01"), await world.AllocatedAsync(order, product.Id)));

        await world.PostedAsync(Request(2));
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task A_refused_line_refuses_the_whole_posting()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (free, held) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(free.Id, "A-01", 5);
        await world.ReceiveAsync(held.Id, "A-01", 5);
        await world.WriteOrderAsync(held.Id, 5, 5);

        var refused = await world.PostAsync(new PostingRequest(MovementKind.Sale,
            [StockWorld.Out(free.Id, 1, world.Bin("A-01").Id), StockWorld.Out(held.Id, 1, branchId: world.Branch.Id)]));

        Assert.Equal((PostingFailureCode.Allocated, 0m, 1), (refused.Failure!.Code, refused.Failure.Available, refused.Failure.LineIndex));
        Assert.Equal(5m, await world.QuantityAsync(free.Id, "A-01"));
        await world.AssertAllocationsAsync(free.Id, held.Id);
    }

    [Fact]
    public async Task With_the_permission_the_right_order_gives_way()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 12);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        var urgent = await world.WriteOrderAsync(OrderPriority.Urgent, null, (product.Id, 3, 3));
        var soon = await world.WriteOrderAsync(OrderPriority.Normal, today.AddDays(1), (product.Id, 3, 3));
        var older = await world.WriteOrderAsync(OrderPriority.Normal, null, (product.Id, 3, 3));
        var newer = await world.WriteOrderAsync(OrderPriority.Normal, null, (product.Id, 3, 3));
        var version = (await world.OrderRowAsync(newer)).RowVersion;
        var asker = world.Actor;
        var may = world.Actor with { MayOverrideAllocation = true };

        var forbidden = await world.PostAsync(Exit(world, product.Id, 5, over: true), asker);
        var refused = await world.PostAsync(Exit(world, product.Id, 5), may);
        var sold = await world.PostedAsync(Exit(world, product.Id, 5, over: true), may);

        Assert.Equal((PostingFailureCode.Forbidden, PostingFailureCode.Allocated), (forbidden.Failure!.Code, refused.Failure!.Code));
        Assert.Equal([3m, 3m, 1m, 0m], new[]
        {
            await world.AllocatedAsync(urgent, product.Id), await world.AllocatedAsync(soon, product.Id),
            await world.AllocatedAsync(older, product.Id), await world.AllocatedAsync(newer, product.Id),
        });
        var entry = Assert.Single(await world.EventsAsync(newer));
        Assert.Equal((OrderEventKind.AllocationTrimmed, product.Id, 3m, 0m, sold.MovementId, world.AdminId),
            (entry.Kind, entry.ProductId!.Value, entry.PreviousQuantity!.Value, entry.Quantity!.Value, entry.MovementId!.Value, entry.CreatedBy!.Value));
        Assert.NotEqual(version, (await world.OrderRowAsync(newer)).RowVersion);
        Assert.Empty(await world.EventsAsync(soon));
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task The_override_is_not_part_of_the_forms_body()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.WriteOrderAsync(product.Id, 5, 5);
        var may = world.Actor with { MayOverrideAllocation = true };
        var key = StockOperationTestData.NewKey();

        var refused = await world.PostAsync(Exit(world, product.Id, 2, key: key), may);
        var sold = await world.PostedAsync(Exit(world, product.Id, 2, key: key, over: true), may);
        // The same form again, with the flag, without it, and from one who may not override: all are answered from the movement.
        var again = await world.PostedAsync(Exit(world, product.Id, 2, key: key, over: true), world.Actor);
        var plain = await world.PostedAsync(Exit(world, product.Id, 2, key: key), may);

        Assert.Equal(PostingFailureCode.Allocated, refused.Failure!.Code);
        Assert.Equal((sold.MovementId, sold.MovementId, true, true), (again.MovementId, plain.MovementId, again.AlreadyPosted, plain.AlreadyPosted));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
        await world.AssertAllocationsAsync(product.Id);
    }

    [Theory]
    [InlineData(MovementKind.Waste)]
    [InlineData(MovementKind.MarkDamaged)]
    [InlineData(MovementKind.CountAdjustment)]
    [InlineData(MovementKind.Reversal)]
    public async Task What_happened_is_written_and_cuts_the_allocation(MovementKind kind)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var entry = await world.ReceiveAsync(product.Id, "A-01", 3);
        var order = await world.WriteOrderAsync(product.Id, 9, 7);

        var movement = kind switch
        {
            MovementKind.Reversal => (await world.ReverseAsync(entry.MovementId, "Yanlış giriş")).Posted!.MovementId,
            MovementKind.MarkDamaged => (await world.PostedAsync(new PostingRequest(kind, [IntoArea(world, product.Id, 3, BinKind.Damaged)], Reason: "Kırık"))).MovementId,
            _ => (await world.PostedAsync(Exit(world, product.Id, 3, kind))).MovementId,
        };

        Assert.Equal(5m, await world.AllocatedAsync(order, product.Id));
        var trimmed = Assert.Single(await world.EventsAsync(order));
        Assert.Equal((OrderEventKind.AllocationTrimmed, 7m, 5m, movement), (trimmed.Kind, trimmed.PreviousQuantity!.Value, trimmed.Quantity!.Value, trimmed.MovementId!.Value));
        Assert.Null((await world.OrderRowAsync(order)).ClosedAt);
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task A_counted_shortage_and_a_cancelled_receipt_cut_the_allocation_too()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (counted, received) = (await world.GreaseAsync(), await world.BearingAsync());
        await world.ReceiveAsync(counted.Id, "A-01", 6);
        var onCount = await world.WriteOrderAsync(counted.Id, 6, 6);
        var (_, approval) = await world.CountedAndApprovedAsync("A-01", CountTestData.Pile(counted.Id, 4));
        Assert.NotNull(approval);
        Assert.Equal(4m, await world.AllocatedAsync(onCount, counted.Id));

        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(received.Id, 5, sound: 5, damaged: 0)));
        var onReceipt = await world.WriteOrderAsync(received.Id, 5, 5);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        using (var cancelled = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id)))
        {
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }

        Assert.Equal(0m, await world.AllocatedAsync(onReceipt, received.Id));
        await world.AssertAllocationsAsync(counted.Id, received.Id);
    }

    [Fact]
    public async Task Goods_moved_within_shelves_and_Gelenler_leave_the_allocation_alone()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReceiveIntoIncomingAsync(product.Id, 2);
        var order = await world.WriteOrderAsync(product.Id, 7, 7);
        var version = (await world.OrderRowAsync(order)).RowVersion;

        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 5, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));
        await world.PostedAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(product.Id, 5, From: new StockSource(BinId: world.Bin("A-02").Id),
                To: new StockTarget(world.Bin("A-02").Id, world.Open))]));
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("A-01").Id, 2);

        Assert.Equal(7m, await world.AllocatedAsync(order, product.Id));
        Assert.Equal(version, (await world.OrderRowAsync(order)).RowVersion);
        Assert.Empty(await world.EventsAsync(order));
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task Goods_an_order_takes_from_a_shelf_use_up_its_own_allocation_once()
    {
        // What issue 04 writes: a delivery from the shelf, and goods picked into Ayrılanlar, under the order.
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var other = await world.WriteOrderAsync(product.Id, 3, 3);
        var order = await world.WriteOrderAsync(product.Id, 6, 5);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order);
        Assert.Equal([2m], await world.AssertAllocationsAsync(product.Id));

        await world.PostedAsync(new PostingRequest(MovementKind.Reserve, [IntoArea(world, product.Id, 2, BinKind.Reserved, document)], Document: document));
        Assert.Equal((3m, 2m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0]));

        // Back to the shelf without giving them up: allocated again. Then all of it out, the last one from the free goods.
        var back = await world.PostedAsync(new PostingRequest(MovementKind.Unreserve,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document), To: new StockTarget(world.Bin("A-01").Id))], Document: document));
        Assert.Equal((5m, 2m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0]));
        Assert.Equal([(OrderEventKind.AllocationReleased, 5m, 3m), (OrderEventKind.Allocated, 3m, 5m)], await AllocationHistoryAsync());
        var reversed = await world.ReverseAsync(back.MovementId, "Yanlış");
        Assert.True(reversed.Succeeded, reversed.Failure?.Message);
        // The history explains the figure after every step, the undone return too, and names the movement.
        Assert.Equal((OrderEventKind.AllocationReleased, 5m, 3m), (await AllocationHistoryAsync())[^1]);
        Assert.Equal(reversed.Posted!.MovementId, (await world.EventsAsync(order))[^1].MovementId);
        Assert.Equal((3m, 2m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0]));

        await world.PostedAsync(new PostingRequest(MovementKind.Reserve, [IntoArea(world, product.Id, 4, BinKind.Reserved, document)], Document: document));
        Assert.Equal((0m, 1m, 3m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0], await world.AllocatedAsync(other, product.Id)));
        Assert.Equal((OrderEventKind.AllocationReleased, 3m, 0m), (await AllocationHistoryAsync())[^1]);
        Assert.Equal([OrderHistory.PickedNote, null, OrderHistory.ReturnUndoneNote, OrderHistory.PickedNote],
            (await world.EventsAsync(order)).Select(e => e.Note));
        Assert.Null((await world.OrderRowAsync(order)).ClosedAt);

        await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 6, From: new StockSource(world.Branch.Id, Document: document))], Document: document));
        Assert.NotNull((await world.OrderRowAsync(order)).ClosedAt);
        Assert.Equal([1m], await world.AssertAllocationsAsync(product.Id));

        async Task<List<(OrderEventKind, decimal, decimal)>> AllocationHistoryAsync() =>
            [.. (await world.EventsAsync(order)).Select(e => (e.Kind, e.PreviousQuantity!.Value, e.Quantity!.Value))];
    }

    [Fact]
    public async Task An_allocation_at_one_location_leaves_the_same_product_elsewhere_alone()
    {
        var (here, there) = (await StockWorld.CreateAsync(factory, true, "A-01"), await StockWorld.CreateAsync(factory, true, "A-01"));
        var product = await here.BearingAsync();
        await here.ReceiveAsync(product.Id, "A-01", 5);
        await there.ReceiveAsync(product.Id, "A-01", 5);
        var order = await here.WriteOrderAsync(product.Id, 4, 4);
        var other = await there.WriteOrderAsync(product.Id, 2, 2);

        // Three are free there though only one is here; waste there trims the order there alone.
        await there.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, branchId: there.Branch.Id)]));
        await there.PostedAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product.Id, 1, there.Bin("A-01").Id)], Reason: "Kırık"));
        var refused = await here.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, branchId: here.Branch.Id)]));

        Assert.Equal((PostingFailureCode.Allocated, 1m), (refused.Failure!.Code, refused.Failure.Available));
        Assert.Equal([order], refused.Failure.Orders!.Select(o => o.Id));
        Assert.Equal((4m, 1m), (await here.AllocatedAsync(order, product.Id), await there.AllocatedAsync(other, product.Id)));
        Assert.Equal((1m, 0m), ((await here.AssertAllocationsAsync(product.Id))[0], (await there.AssertAllocationsAsync(product.Id))[0]));
    }

    [Fact]
    public async Task An_undone_delivery_opens_the_order_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 4);
        var order = await world.WriteOrderAsync(product.Id, 4, 4);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve, [IntoArea(world, product.Id, 4, BinKind.Reserved, document)], Document: document));
        var delivery = await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 4, From: new StockSource(world.Branch.Id, Document: document))], Document: document));
        Assert.NotNull((await world.OrderRowAsync(order)).ClosedAt);

        var undone = await world.ReverseAsync(delivery.MovementId, "Müşteri almadı");

        Assert.True(undone.Succeeded, undone.Failure?.Message);
        Assert.Null((await world.OrderRowAsync(order)).ClosedAt);
        Assert.Equal((0m, 0m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0]));
    }

    [Fact]
    public async Task Goods_that_come_back_to_a_cancelled_order_open_it_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.WriteOrderAsync(product.Id, 4, 4);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve, [IntoArea(world, product.Id, 4, BinKind.Reserved, document)], Document: document));
        var cancelling = PostingDocumentHeader.ForMovement(async (db, _, ct) =>
        {
            await db.CustomerOrders.Where(o => o.Id == order).ExecuteUpdateAsync(set => set.SetProperty(o => o.CancelledAt, DateTimeOffset.UtcNow), ct);
            return null;
        });
        var cancel = await world.PostedAsync(new PostingRequest(MovementKind.Unreserve,
            [new PostingLine(product.Id, 4, From: new StockSource(world.Branch.Id, Document: document), To: new StockTarget(world.Bin("A-01").Id))],
            Document: document, NewDocument: cancelling));
        var cancelled = await world.OrderRowAsync(order);
        Assert.True(cancelled.CancelledAt is not null && cancelled.ClosedAt is not null);
        Assert.Equal((0m, 5m), (await world.AllocatedAsync(order, product.Id), (await world.AssertAllocationsAsync(product.Id))[0]));

        var undone = await world.ReverseAsync(cancel.MovementId, "Müşteri vazgeçmedi");

        Assert.True(undone.Succeeded, undone.Failure?.Message);
        var open = await world.OrderRowAsync(order);
        Assert.Equal(((DateTimeOffset?)null, (DateTimeOffset?)null), (open.CancelledAt, open.ClosedAt));
        Assert.Equal(OrderEventKind.Reopened, (await world.EventsAsync(order))[^1].Kind);
        Assert.Equal([1m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task Goods_an_undone_return_brings_back_past_the_wanted_quantity_raise_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, extra) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReceiveAsync(extra.Id, "A-01", 5);
        var order = await world.WriteOrderAsync(product.Id, 4, 0);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
            [IntoArea(world, product.Id, 4, BinKind.Reserved, document), IntoArea(world, extra.Id, 1, BinKind.Reserved, document)], Document: document));
        Assert.Equal(1m, (await world.OrderLineAsync(order, extra.Id)).Quantity);
        var back = await world.PostedAsync(new PostingRequest(MovementKind.Unreserve,
            [new PostingLine(product.Id, 3, From: new StockSource(world.Branch.Id, Document: document), To: new StockTarget(world.Bin("A-01").Id))], Document: document));
        await world.InventoryAsync(async db => await db.OrderLines.Where(l => l.OrderId == order && l.ProductId == product.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.Quantity, 1m).SetProperty(l => l.AllocatedQuantity, 0m), Ct));
        await world.InventoryAsync(async db => await db.ProductAllocations.Where(a => a.ProductId == product.Id)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.Quantity, 0m), Ct));

        var undone = await world.ReverseAsync(back.MovementId, "Yanlış rafa");

        Assert.True(undone.Succeeded, undone.Failure?.Message);
        Assert.Equal(4m, (await world.OrderLineAsync(order, product.Id)).Quantity);
        var raised = (await world.EventsAsync(order))[^1];
        Assert.Equal((OrderEventKind.QuantityChanged, 1m, 4m), (raised.Kind, raised.PreviousQuantity!.Value, raised.Quantity!.Value));
        await world.AssertAllocationsAsync(product.Id, extra.Id);
    }

    [Fact]
    public async Task The_forms_answer_with_the_orders_and_let_only_the_permitted_go_on()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var order = await world.WriteOrderAsync(product.Id, 4, 4);
        var code = (await world.OrderRowAsync(order)).Code;
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        using var seller = await world.OperatorAsync([InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsView]);
        using var manager = await world.OperatorAsync(
            [InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsView, InventoryPermissions.AllocationOverride]);
        var form = new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2, FromBinId: world.Bin("A-01").Id)], PartyId: customer.Id);

        using (var refused = await seller.OperateAsync(SaleUrl, form))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            var problem = await StockOperationTestData.ProblemAsync(refused);
            Assert.Equal((1m, "lines[0].quantity"), (problem.GetProperty("available").GetDecimal(), problem.GetProperty("field").GetString()));
            var named = problem.GetProperty("orders").Deserialize<List<AllocatedOrder>>(JsonSerializerOptions.Web)!;
            Assert.Equal([new AllocatedOrder(order, code, 4)], named);
        }

        using (var forbidden = await seller.OperateAsync(SaleUrl, form with { OverrideAllocation = true }))
        {
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        await manager.OperatedAsync(SaleUrl, form with { OverrideAllocation = true });
        Assert.Equal(3m, await world.AllocatedAsync(order, product.Id));

        // A reservation takes goods off the shelf like a sale does.
        var reservation = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1));
        using (var refused = await manager.ReserveAsync(reservation))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
            Assert.True((await StockOperationTestData.ProblemAsync(refused)).TryGetProperty("orders", out _));
        }

        await manager.ReservedAsync(reservation with { OverrideAllocation = true });
        Assert.Equal(2m, await world.AllocatedAsync(order, product.Id));
        await world.AssertAllocationsAsync(product.Id);
    }

    private const string SaleUrl = "/stock/sales";
}
