using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What a bound transfer has allocated at its sender is kept by the posting engine (T2-08, K3): nobody else takes it, its own
/// picking uses it up once, and what happened to the goods cuts it. The tests post straight to the engine where they can.
/// </summary>
public sealed class OrderFetchAllocationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostingRequest Exit(TransferRoute route, Guid product, decimal quantity, MovementKind kind = MovementKind.Sale, bool over = false) => new(
        kind, [StockWorld.Out(product, quantity, route.Source.Bin("A-01").Id)], Reason: kind == MovementKind.Sale ? null : "Deneme", OverrideAllocation: over);

    private static Task<decimal> AllocatedAsync(TransferRoute route, Guid product) => route.Source.InventoryAsync(
        db => db.TransferLines.Where(l => l.TransferId == route.Document.Id && l.ProductId == product).Select(l => l.AllocatedQuantity).SingleAsync(Ct));

    private async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> BoundAsync(decimal stock, decimal quantity) =>
        await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock, quantity);

    [Fact]
    public async Task A_sale_at_the_source_is_refused_naming_the_transfer()
    {
        var (order, route, product) = await BoundAsync(stock: 5, quantity: 3);

        await route.Source.PostedAsync(Exit(route, product, 2));
        var refused = await route.Source.PostAsync(Exit(route, product, 1));

        Assert.Equal((PostingFailureCode.Allocated, 0m), (refused.Failure!.Code, refused.Failure.Available));
        Assert.Equal([new AllocatedOrder(route.Document.Id, order.Fetches[0].Code, 3, DocumentKind.Transfer)], refused.Failure.Orders!);

        // Over HTTP too, so the counter's screen can name it and link to it.
        var customer = await route.Source.Admin.CreatePartyAsync(isSupplier: false);
        using var response = await route.Source.Admin.OperateAsync("/stock/sales", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product, 1, FromBinId: route.Source.Bin("A-01").Id)], PartyId: customer.Id));
        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        var named = (await StockOperationTestData.ProblemAsync(response)).GetProperty("orders").Deserialize<List<AllocatedOrder>>(JsonSerializerOptions.Web)!;
        Assert.Equal(refused.Failure.Orders!, named);
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Another_picking_cannot_take_it()
    {
        var (_, route, product) = await BoundAsync(stock: 3, quantity: 3);
        var unbound = route.For(await route.OpenedAsync(new TransferProduct(product, 1)));
        var local = await route.Source.WriteOrderAsync(product, 2, 0);

        var picked = await route.Source.PostAsync(unbound.Picking(product, 1));
        var given = await route.Source.PostAsync(new PostingRequest(
            MovementKind.Pick,
            [new PostingLine(product, 1, From: new StockSource(BinId: route.Source.Bin("A-01").Id),
                To: new StockTarget(route.Source.Area(BinKind.Outgoing).Id, Document: new DocumentRef(DocumentKind.CustomerOrder, local)))],
            Document: new DocumentRef(DocumentKind.CustomerOrder, local)));

        Assert.All([picked, given], o => Assert.Equal((PostingFailureCode.Allocated, 0m), (o.Failure!.Code, o.Failure.Available)));
        Assert.All([picked, given], o => Assert.Equal(route.Document.Id, Assert.Single(o.Failure!.Orders!).Id));
        Assert.Equal(3m, await route.Source.QuantityAsync(product, "A-01"));
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>The flow table's step 3: Satılabilir went down once, when the goods were asked for.</summary>
    [Fact]
    public async Task Its_own_picking_uses_the_allocation_up_once_and_takes_no_more()
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);

        await route.Source.PostedAsync(route.Picking(product, 2));

        Assert.Equal((1m, 2m), (await AllocatedAsync(route, product), await route.AtSourceAsync(product, BinKind.Outgoing)));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal((3m, 0m), (await route.OrderAsync(order)).Fetching());

        var over = await route.Source.PostAsync(route.Picking(product, 2));
        Assert.Equal(
            (PostingFailureCode.Conflict, PickSources.TransferOverMessage, 1m, "lines[0].quantity"),
            (over.Failure!.Code, over.Failure.Message, over.Failure.Available, over.Failure.Field));

        await route.Source.PostedAsync(route.Picking(product, 1));
        Assert.Equal((0m, 7m), (await AllocatedAsync(route, product), await route.Source.QuantityAsync(product, "A-01")));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal((3m, 0m), (await route.OrderAsync(order)).Fetching());
    }

    [Fact]
    public async Task Its_goods_are_picked_at_the_sender_only()
    {
        var (_, route, product) = await BoundAsync(stock: 3, quantity: 3);
        await route.Target.ReceiveAsync(product, "B-01", 3);

        var elsewhere = await route.Target.PostAsync(new PostingRequest(
            MovementKind.Pick,
            [new PostingLine(product, 1, From: new StockSource(BinId: route.Target.Bin("B-01").Id), To: new StockTarget(route.Target.Area(BinKind.Outgoing).Id, Document: route.Document))],
            Document: route.Document));

        Assert.Equal((PostingFailureCode.Invalid, StockPosting.SenderOnlyMessage), (elsewhere.Failure!.Code, elsewhere.Failure.Message));
        Assert.Equal((0m, 3m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task The_pick_list_takes_what_is_allocated_and_carries_the_orders_urgency()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var day = DateOnly.FromDateTime(DateTime.UtcNow).AddDays(3);
        var order = await route.UrgentAsync(product, 5, day);
        (_, route) = await route.FetchedAsync(order, (product, 5));
        await route.Source.PostedAsync(Exit(route, product, 1, MovementKind.Waste));

        var source = (await route.Source.InventoryAsync(db => PickSources.ReadAsync(db, [route.Document], Ct))).Values.Single();
        Assert.Equal((OrderPriority.Urgent, day, 4m, 4m), (source.Priority, source.DeliveryDate, source.Allocated[product], source.Takeable[product]));
        Assert.Equal(1, (await route.Source.Admin.TransferSummaryAsync(route.Source.Branch.Id)).ToPick);

        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        Assert.Equal((4m, OrderPriority.Urgent), (Assert.Single(list.Lines).Planned, list.Header.Priority));
        await route.Source.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 4));

        // One of the five was thrown away: all that is allocated is picked, so nothing of it waits to be picked any more.
        Assert.Equal((0, 1), ((await route.Source.Admin.TransferSummaryAsync(route.Source.Branch.Id)).ToPick, (await route.OrderAsync(order)).Header.WaitingCount));
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Example E: what happened is written and cuts the allocation; the order waits for the rest again and its history says why.</summary>
    [Theory]
    [InlineData(MovementKind.CountAdjustment)]
    [InlineData(MovementKind.Waste)]
    [InlineData(MovementKind.MarkDamaged)]
    [InlineData(MovementKind.Reversal)]
    public async Task A_count_shortage_cuts_the_bound_quantity(MovementKind kind)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 2);
        var entry = await route.Source.ReceiveAsync(product, "A-01", 1);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 3)), (product, 3));

        var movement = kind switch
        {
            MovementKind.Reversal => (await route.Source.ReverseAsync(entry.MovementId, "Yanlış giriş")).Posted!.MovementId,
            MovementKind.MarkDamaged => (await route.Source.PostedAsync(new PostingRequest(
                kind, [new PostingLine(product, 1, From: new StockSource(BinId: route.Source.Bin("A-01").Id), To: new StockTarget(route.Source.Area(BinKind.Damaged).Id))], Reason: "Kırık"))).MovementId,
            _ => (await route.Source.PostedAsync(Exit(route, product, 1, kind))).MovementId,
        };

        Assert.Equal(2m, await AllocatedAsync(route, product));
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
        var after = await route.OrderAsync(order);
        Assert.Equal((2m, 1m), after.Fetching());
        var trimmed = after.History[0];
        Assert.Equal(
            (OrderEventKind.AllocationTrimmed, (Guid?)product, (decimal?)3m, (decimal?)2m, (Guid?)movement, order.Fetches[0].Code),
            (trimmed.Kind, trimmed.ProductId, trimmed.Previous, trimmed.Quantity, trimmed.MovementId, trimmed.Note));
        Assert.NotEqual(order.Header.Version, after.Header.Version);

        // Goods that come in since are not the transfer's by themselves: it takes what it has left.
        await route.Source.ReceiveAsync(product, "A-01", 1);
        Assert.Equal(PickSources.TransferOverMessage, (await route.Source.PostAsync(route.Picking(product, 3))).Failure!.Message);
    }

    [Fact]
    public async Task Override_needs_its_permission()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 9);
        var today = DateOnly.FromDateTime(DateTime.UtcNow);

        // The depot's own urgent order and an order with an earlier day keep theirs; the transfer goes by its order's urgency and day.
        var urgent = await route.Source.WriteOrderAsync(OrderPriority.Urgent, null, (product, 3, 3));
        var soon = await route.Source.WriteOrderAsync(OrderPriority.Normal, today.AddDays(1), (product, 3, 3));
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 3)), (product, 3));
        var may = route.Source.Actor with { MayOverrideAllocation = true };

        var forbidden = await route.Source.PostAsync(Exit(route, product, 2, over: true));
        Assert.Equal((PostingFailureCode.Forbidden, 3m), (forbidden.Failure!.Code, await AllocatedAsync(route, product)));

        await route.Source.PostedAsync(Exit(route, product, 2, over: true), may);

        Assert.Equal((3m, 3m, 1m), (await route.Source.AllocatedAsync(urgent, product), await route.Source.AllocatedAsync(soon, product), await AllocatedAsync(route, product)));
        Assert.Equal((1m, 2m), (await route.OrderAsync(order)).Fetching());
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));

        // An urgent order's transfer stands before the depot's normal orders.
        await route.Source.ReceiveAsync(product, "A-01", 1);
        var (_, second) = await route.FetchedAsync(await route.UrgentAsync(product, 1), (product, 1));
        await route.Source.PostedAsync(Exit(route, product, 3, over: true), may);
        Assert.Equal((0m, 1m, 1m), (await AllocatedAsync(route, product), await route.Source.AllocatedAsync(soon, product), await AllocatedAsync(second, product)));
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_taken_back_to_the_shelf_are_allocated_to_it_again(bool undone)
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        var picked = await route.Source.PostedAsync(route.Picking(product, 3));

        if (undone)
        {
            Assert.True((await route.Source.ReverseAsync(picked.MovementId, "Yanlış toplandı")).Succeeded);
        }
        else
        {
            await route.Source.PostedAsync(route.Return(product, 3));
        }

        Assert.Equal((3m, 0m), (await AllocatedAsync(route, product), await route.AtSourceAsync(product, BinKind.Outgoing)));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal((3m, 0m), (await route.OrderAsync(order)).Fetching());
        await route.Source.PostedAsync(route.Picking(product, 3));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// Goods put back at the depot are allocated again only as far as the order waits beside what its own shelf has set aside for
    /// it. Lowering an order cuts its own shelf first, so the engine is given an order that wants less by hand.
    /// </summary>
    [Fact]
    public async Task Goods_taken_back_count_what_the_shops_shelf_has_for_the_order()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 3);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 3));
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Target.InventoryAsync(db => db.OrderLines.Where(l => l.OrderId == order.Header.Id).ExecuteUpdateAsync(set => set.SetProperty(l => l.Quantity, 4m), Ct));

        await route.Source.PostedAsync(route.Return(product, 3));

        order = await route.OrderAsync(order);
        Assert.Equal((2m, 2m, 0m), (order.State().Allocated, order.Fetching().Coming, order.State().Waiting));
        Assert.Equal((1m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(null, 0)] // Cancelled meanwhile.
    public async Task Goods_taken_back_that_the_order_no_longer_wants_are_free(int? wanted, int kept)
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        order = await route.OrderAsync(order);
        await (wanted is { } quantity
            ? route.Target.Admin.ActedAsync(order.Header.Id, "quantities", new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(product, quantity)]))
            : route.Target.Admin.ActedAsync(order.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), order.Header.Version)));

        await route.Source.PostedAsync(route.Return(product, 3));

        Assert.Equal(kept, await AllocatedAsync(route, product));
        Assert.Equal((10m - kept, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task A_request_is_not_given_back_once_it_is_picked()
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 1));
        order = await route.OrderAsync(order);

        using var refused = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, new(StockOperationTestData.NewKey(), order.Header.Version));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Depo topladı; rafa geri almayı depo yapar.", (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString());
        Assert.Equal((TransferStatus.Preparing, 2m), ((await route.ReadAsync()).Header.Status, await AllocatedAsync(route, product)));
        await route.Source.PostedAsync(route.Return(product, 1));
        await route.WithdrawnAsync(order.Header.Id, route.Document.Id);
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>K3: once picked, no permission takes the goods: they move only by the steps of their own document.</summary>
    [Fact]
    public async Task Picked_and_travelling_goods_move_only_by_their_document()
    {
        var (_, route, product) = await BoundAsync(stock: 3, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        var may = route.Source.Actor with { MayOverrideAllocation = true };
        var stranger = new DocumentRef(DocumentKind.Transfer, (await route.OpenedAsync(new TransferProduct(product, 3))).Header.Id);

        async Task HeldAsync(BinKind area, MovementKind own)
        {
            var sold = await route.Source.PostAsync(new PostingRequest(
                MovementKind.Sale, [StockWorld.Out(product, 1, route.Source.Area(area).Id)], OverrideAllocation: true), may);
            var anywhere = await route.Source.PostAsync(new PostingRequest(
                MovementKind.Sale, [StockWorld.Out(product, 1, branchId: route.Source.Branch.Id)], OverrideAllocation: true), may);
            var other = await route.Source.PostAsync((route with { Document = stranger }).Dispatch(product, 1) with { Kind = own }, may);
            Assert.All([sold, anywhere, other], o => Assert.False(o.Succeeded));
            Assert.Equal(3m, await route.AtSourceAsync(product, area));
            Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
        }

        await HeldAsync(BinKind.Outgoing, MovementKind.TransferDispatch);
        await route.SentAsync(product, 3);
        await HeldAsync(BinKind.InTransit, MovementKind.TransferLoss);
    }
}
