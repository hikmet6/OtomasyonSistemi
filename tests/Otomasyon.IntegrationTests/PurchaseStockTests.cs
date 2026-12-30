using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-12: the stock figures of the purchase suggestion. Goods and wants are followed through the whole life of transfers and
/// orders; after every step all six figures are stated, and that nothing is counted twice or left out.
/// </summary>
public sealed class PurchaseStockTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Fact]
    public async Task Shelf_and_incoming_count_in_every_condition_and_damaged_does_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "B-01");
        var product = (await world.BearingAsync()).Id;
        var never = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5, condition: world.Boxed);
        await world.ReceiveAsync(product, "A-02", 3, condition: world.Open);
        await world.ReceiveAsync(product, BinAreas.IncomingCode, 2);
        await other.ReceiveAsync(product, "B-01", 4);
        await StandsAsync(product, shelf: 14);

        await world.PostedAsync(new PostingRequest(
            MovementKind.MarkDamaged,
            [new PostingLine(product, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))],
            Reason: "Kırık"));
        await StandsAsync(product, shelf: 13);

        // Damaged goods held under their receipt until a decision do not count either; a receipt still waiting for its control is not in the ledger.
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 6, sound: 4, damaged: 2, conditionId: world.Boxed));
        await StandsAsync(product, shelf: 13);
        await world.Admin.ControlledAsync(receipt);
        await StandsAsync(product, shelf: 17);

        Assert.DoesNotContain(await AllAsync(), p => p.ProductId == never);
    }

    [Fact]
    public async Task An_allocation_is_subtracted_once_and_never_more_than_the_location_holds()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "B-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        await other.ReceiveAsync(product, "B-01", 4);

        await world.OrderedAsync((product, 3));
        await StandsAsync(product, shelf: 9, allocated: 3);

        // The engine never lets it happen; if it did, one location's allocation would not eat up another's goods.
        await other.WriteOrderAsync(product, 10, 10);
        Assert.Equal(new ProductPurchaseStock(product, 9, 7, 0, 0, 0, 0), await FiguresAsync(product));
    }

    [Fact]
    public async Task Unbound_transfer_goods_count_once_unpicked_picked_sent_and_received()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 6)));
        await StandsAsync(product, shelf: 10);

        await route.PickedAsync(product, 4);
        var second = await route.PickedAsync(product, 2);
        await StandsAsync(product, shelf: 4, outgoing: 6);
        Assert.True((await route.Source.ReverseAsync(second.MovementId, "Yanlış toplandı")).Succeeded);
        await StandsAsync(product, shelf: 6, outgoing: 4);

        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await StandsAsync(product, shelf: 6, onTheWay: 4);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, await GoodsAsync(route, product, 3));
        await StandsAsync(product, shelf: 9, onTheWay: 1);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await StandsAsync(product, shelf: 10);
    }

    [Fact]
    public async Task Missing_goods_count_until_they_are_written_off()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 15);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 10)));
        await route.PickedAsync(product, 10);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, await GoodsAsync(route, product, 4));
        await StandsAsync(product, shelf: 9, onTheWay: 6);

        using (var kept = await route.Source.Admin.KeepTransferAsync(
            route.Document.Id, new KeepTransferRequest(Key, [new TransferKeptLine(product, await ConditionAsync(route, product), 2, route.Source.Bin("A-02").Id)], "Araçtan indi")))
        {
            Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        }

        await StandsAsync(product, shelf: 11, onTheWay: 4);

        // Reported goods are still the sender's stock until it adds them.
        await ReportedAsync(route, product, 5);
        await StandsAsync(product, shelf: 11, onTheWay: 4);
        await AddedAsync(route);
        await StandsAsync(product, shelf: 6, onTheWay: 9);

        using (var lost = await route.Source.Admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [await GoodsAsync(route, product, 4)], "Yolda düşmüş")))
        {
            Assert.Equal(HttpStatusCode.OK, lost.StatusCode);
        }

        await StandsAsync(product, shelf: 6, onTheWay: 5);
    }

    [Fact]
    public async Task Bound_transfer_goods_the_order_needs_do_not_count()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 4);
        await StandsAsync(product, shelf: 10, allocated: 4);
        await route.Source.PostedAsync(route.Picking(product, 4));
        await StandsAsync(product, shelf: 6);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await StandsAsync(product, shelf: 6);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, await GoodsAsync(route, product, 3));
        await StandsAsync(product, shelf: 6);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await StandsAsync(product, shelf: 6);

        var delivery = (await route.DeliveredAsync(order, product, 4)).Operation!.MovementId;
        await StandsAsync(product, shelf: 6);
        await route.Target.ReverseByApiAsync(delivery);
        await StandsAsync(product, shelf: 6);
        await route.PutBackAsync(order, product, 4);
        await StandsAsync(product, shelf: 10, allocated: 4);
    }

    [Fact]
    public async Task Bound_goods_that_stay_behind_or_are_lost_are_waited_for_again()
    {
        var (_, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 5);
        await route.Source.PostedAsync(route.Picking(product, 4));
        await StandsAsync(product, shelf: 6, allocated: 1);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await StandsAsync(product, shelf: 6, waiting: 1);

        using (var kept = await route.Source.Admin.KeepTransferAsync(
            route.Document.Id, new KeepTransferRequest(Key, [new TransferKeptLine(product, await ConditionAsync(route, product), 1, route.Source.Bin("A-01").Id)], "Araçtan indi")))
        {
            Assert.Equal(HttpStatusCode.OK, kept.StatusCode);
        }

        await StandsAsync(product, shelf: 7, waiting: 2);
        using (var lost = await route.Source.Admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [await GoodsAsync(route, product, 1)], "Yolda düşmüş")))
        {
            Assert.Equal(HttpStatusCode.OK, lost.StatusCode);
        }

        await StandsAsync(product, shelf: 7, waiting: 3);
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await StandsAsync(product, shelf: 7, waiting: 3);
    }

    /// <summary>The order wants five: two on the way with two more that turned up, three still on the depot's shelf for it.</summary>
    [Fact]
    public async Task The_unpicked_part_of_a_bound_transfer_is_not_subtracted_twice()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        var (order, first) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 2));
        (_, var second) = await route.FetchedAsync(order, (product, 3));
        await first.Source.PostedAsync(first.Picking(product, 2));
        await first.Source.Admin.DispatchedAsync(first.Document.Id);
        await StandsAsync(product, shelf: 8, allocated: 3);

        await ReportedAsync(first, product, 2);
        await AddedAsync(first);
        await StandsAsync(product, shelf: 6, allocated: 3, onTheWay: 2);

        // One of the three is picked: of the five that move the order needs three; those that left come first.
        await second.Source.PostedAsync(second.Picking(product, 1));
        await StandsAsync(product, shelf: 5, allocated: 2, onTheWay: 1, outgoing: 1);
    }

    [Fact]
    public async Task A_surplus_added_to_a_bound_transfer_counts_and_the_order_part_does_not()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        var stranger = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Source.ReceiveAsync(stranger, "A-01", 3);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        (_, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 3));
        await StandsAsync(product, shelf: 12, allocated: 5);
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await StandsAsync(product, shelf: 9, allocated: 2);

        await ReportedAsync(route, product, 2);
        await StandsAsync(product, shelf: 9, allocated: 2);
        await AddedAsync(route);
        await StandsAsync(product, shelf: 7, allocated: 2, onTheWay: 2);

        // Of a product the order never asked for all is the business's.
        await ReportedAsync(route, stranger, 1);
        await AddedAsync(route);
        await StandsAsync(stranger, shelf: 2, onTheWay: 1);

        // What arrives takes the place of what the shop's shelf had for the order.
        await route.Target.Admin.TakenOverAsync(route.Document.Id);
        await StandsAsync(product, shelf: 7);
        await StandsAsync(stranger, shelf: 3);
    }

    [Fact]
    public async Task A_cancelled_order_frees_what_is_on_the_way_and_in_gidecekler()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 3);
        var order = await route.Target.OrderedAsync((product, 9));
        (order, var sent) = await route.FetchedAsync(order, (product, 2));
        (order, var picked) = await route.FetchedAsync(order, (product, 3));
        await PickedAtShopAsync(route, order, 3);
        await sent.Source.PostedAsync(sent.Picking(product, 2));
        await sent.Source.Admin.DispatchedAsync(sent.Document.Id);
        await picked.Source.PostedAsync(picked.Picking(product, 2));
        await StandsAsync(product, shelf: 6, allocated: 1, waiting: 1);

        await route.CancelledAsync(order);
        await StandsAsync(product, shelf: 6, onTheWay: 2, outgoing: 2, putBack: 3);

        await picked.Source.PostedAsync(picked.Return(product, 2));
        await sent.Target.Admin.TakenOverAsync(sent.Document.Id);
        await StandsAsync(product, shelf: 10, putBack: 3);
        await route.PutBackAsync(order, product, 3);
        await StandsAsync(product, shelf: 13);
    }

    [Fact]
    public async Task An_order_lowered_below_what_is_picked_frees_only_the_rest()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        var order = await route.Target.OrderedAsync((product, 6));
        (order, var sent) = await route.FetchedAsync(order, (product, 1));
        (order, var picked) = await route.FetchedAsync(order, (product, 2));
        await PickedAtShopAsync(route, order, 2);
        await sent.Source.PostedAsync(sent.Picking(product, 1));
        await sent.Source.Admin.DispatchedAsync(sent.Document.Id);
        await picked.Source.PostedAsync(picked.Picking(product, 2));
        await StandsAsync(product, shelf: 7, waiting: 1);

        // Two at the shop and one on the way; the two at the depot are over.
        order = await route.ChangedAsync(order, product, 3);
        await StandsAsync(product, shelf: 7, outgoing: 2);
        order = await route.ChangedAsync(order, product, 1);
        await StandsAsync(product, shelf: 7, onTheWay: 1, outgoing: 2, putBack: 1);
        await route.ChangedAsync(order, product, 6);
        await StandsAsync(product, shelf: 7, allocated: 0, waiting: 1);
    }

    /// <summary>
    /// An order can be served in full while another of its transfers still holds goods on the depot's shelf (ADR 0021). Nobody
    /// needs those: the figure would otherwise ask to buy what lies there.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_a_transfer_holds_for_an_order_that_needs_nothing_more_counts(bool deliver)
    {
        var start = await TransferRoute.CreateAsync(factory);
        var (order, route, product, delivery) = await start.DeliveredWithAnotherAsync(picked: false, deliver);
        await StandsAsync(product, shelf: 2);

        if (deliver)
        {
            // Undone, the goods are the customer's again and there are enough of them.
            await route.Target.ReverseByApiAsync(delivery);
            await StandsAsync(product, shelf: 2);
        }
        else
        {
            // It wants two more: one is the depot's after all, the other waits.
            await route.ChangedAsync(order, product, 5);
            await StandsAsync(product, shelf: 2, allocated: 1, waiting: 1);
        }

        await route.Source.PostedAsync(route.Picking(product, 1));
        await StandsAsync(product, shelf: 1, outgoing: deliver ? 1 : 0, waiting: deliver ? 0 : 1);
    }

    [Fact]
    public async Task Goods_to_put_back_count_and_wanted_goods_of_an_order_or_reservation_do_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var (product, order, _) = await world.PickedOrderAsync(wanted: 4, stock: 10);
        await StandsAsync(product, shelf: 6);
        var reserved = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header;
        await StandsAsync(product, shelf: 4);

        await world.QuantitySetAsync(order, product, 3);
        await StandsAsync(product, shelf: 4, putBack: 1);
        await world.QuantitySetAsync(order, product, 4);
        await StandsAsync(product, shelf: 4);
        await world.CancelledAsync(order);
        await StandsAsync(product, shelf: 4, putBack: 4);
        await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, world.Bin("A-01").Id)]));
        await StandsAsync(product, shelf: 7, putBack: 1);

        // The reservation becomes an order: its goods in Ayrılanlar are the customer's until that one is cancelled.
        await world.Admin.ActedAsync(reserved.Id, "convert", new ConvertOrderRequest(Key, await world.VersionAsync(reserved.Id)));
        await StandsAsync(product, shelf: 7, putBack: 1);
        await world.CancelledAsync(reserved.Id);
        await StandsAsync(product, shelf: 7, putBack: 3);
    }

    /// <summary>K2 of the hand-calculated example: an order for 15 that has 3 allocated, 2 picked, 5 on the way and waits for 5.</summary>
    [Fact]
    public async Task Waiting_is_what_no_allocation_transfer_or_picked_goods_cover()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 17);
        await route.Target.ReceiveAsync(product, "B-01", 5);
        var order = await route.Target.OrderedAsync((product, 15));
        await StandsAsync(product, shelf: 22, allocated: 5, waiting: 10);
        (order, var bound) = await route.FetchedAsync(order, (product, 5));
        await StandsAsync(product, shelf: 22, allocated: 10, waiting: 5);
        await PickedAtShopAsync(route, order, 2);
        await bound.Source.PostedAsync(bound.Picking(product, 5));
        await bound.Source.Admin.DispatchedAsync(bound.Document.Id);
        var unbound = route.For(await route.OpenedAsync(new TransferProduct(product, 6)));
        await unbound.PickedAsync(product, 4);
        await StandsAsync(product, shelf: 11, allocated: 3, outgoing: 4, waiting: 5);

        // Neither what is delivered nor a second customer's wait changes what the first one waits for.
        await route.DeliveredAsync(order, product, 1);
        await StandsAsync(product, shelf: 11, allocated: 3, outgoing: 4, waiting: 5);
        await route.Target.OrderedAsync((product, 2));
        await StandsAsync(product, shelf: 11, allocated: 3, outgoing: 4, waiting: 7);
    }

    [Fact]
    public async Task Cancelled_and_closed_orders_and_reservations_do_not_wait()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var product = (await world.BearingAsync()).Id;
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        await StandsAsync(product, waiting: 5);
        await world.CancelledAsync(order);
        await StandsAsync(product);

        await world.ReceiveAsync(product, "A-01", 4);
        await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 1)));
        var delivered = (await world.OrderedAsync((product, 2))).Header.Id;
        await StandsAsync(product, shelf: 3, allocated: 2);
        var delivery = await world.Admin.ActedAsync(
            delivered, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 2) { FromBinId = world.Bin("A-01").Id }]));
        Assert.False(delivery.Order.Header.IsOpen);
        await StandsAsync(product, shelf: 1);

        // The delivery is undone: the goods are on the shelf, the order's again.
        await world.ReverseByApiAsync(delivery.Operation!.MovementId);
        await StandsAsync(product, shelf: 3, allocated: 2);
    }

    /// <summary>The caller is another module with a context of its own, as the report is.</summary>
    [Fact]
    public async Task The_figures_are_read_in_the_transaction_they_are_given()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var figures = scope.ServiceProvider.GetRequiredService<IPurchaseStock>();

        var (before, after, open) = await scope.ServiceProvider.GetRequiredService<SnapshotReads<ReportingDbContext>>().ReadAsync(async () =>
        {
            var transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            var first = (await figures.ReadAsync(transaction, Ct)).Single(p => p.ProductId == product);
            await world.ReceiveAsync(product, "A-01", 7);
            await world.OrderedAsync((product, 4));
            var second = (await figures.ReadAsync(transaction, Ct)).Single(p => p.ProductId == product);
            return (first, second, transaction.Connection?.State);
        }, Ct);

        Assert.Equal(new ProductPurchaseStock(product, 5, 0, 0, 0, 0, 0), before);
        Assert.Equal(before, after);
        Assert.Equal(System.Data.ConnectionState.Open, open);
        await StandsAsync(product, shelf: 12, allocated: 4);
    }

    /// <summary>
    /// All six figures, and the check that holds in every state: what is free of the business less what customers wait for is all
    /// the sound stock less all that customers were promised and have not got.
    /// </summary>
    private async Task StandsAsync(
        Guid product, decimal shelf = 0, decimal allocated = 0, decimal onTheWay = 0, decimal outgoing = 0, decimal putBack = 0, decimal waiting = 0)
    {
        var stands = await FiguresAsync(product);
        Assert.Equal(new ProductPurchaseStock(product, shelf, allocated, onTheWay, outgoing, putBack, waiting), stands);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var quants = await db.StockQuants.AsNoTracking().Where(q => q.ProductId == product && q.BinKind != BinKind.Damaged).ToListAsync(Ct);
        // Named here: an expression cannot use the context's own names for the order tables.
        IQueryable<CustomerOrderLine> orderLines = db.OrderLines.AsNoTracking().Where(l => l.ProductId == product);
        var orders = await db.CustomerOrders.AsNoTracking()
            .Where(o => orderLines.Any(l => l.OrderId == o.Id) || db.StockQuants.Any(q => q.DocumentId == o.Id && q.ProductId == product))
            .ToListAsync(Ct);
        var lines = await orderLines.ToDictionaryAsync(l => l.OrderId, l => l.Quantity ?? 0m, Ct);
        var goods = await OrderGoods.ReadAsync(db, [.. orders.Select(o => o.Id)], Ct);
        var promised = orders.Sum(o => o.Type == CustomerOrderType.Reservation ? quants.Where(q => q.DocumentId == o.Id).Sum(q => q.Quantity)
            : o.CancelledAt is not null ? 0m
            : Math.Max(0m, lines.GetValueOrDefault(o.Id) - goods.GetValueOrDefault((o.Id, product)).Delivered));
        Assert.Equal(quants.Sum(q => q.Quantity) - promised, shelf - allocated + onTheWay + outgoing + putBack - waiting);
    }

    private async Task<ProductPurchaseStock> FiguresAsync(Guid product) =>
        (await AllAsync()).SingleOrDefault(p => p.ProductId == product) ?? new ProductPurchaseStock(product, 0, 0, 0, 0, 0, 0);

    /// <summary>Read over a connection no scope of the application knows.</summary>
    private async Task<IReadOnlyList<ProductPurchaseStock>> AllAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var connectionString = scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.GetConnectionString();
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var transaction = await connection.BeginTransactionAsync(Ct);
        return await scope.ServiceProvider.GetRequiredService<IPurchaseStock>().ReadAsync(transaction, Ct);
    }

    private static async Task<Guid> ConditionAsync(TransferRoute route, Guid product) =>
        (await route.ReadAsync()).Goods.Single(g => g.ProductId == product).ConditionId;

    private static async Task<TransferGoodsLine> GoodsAsync(TransferRoute route, Guid product, decimal quantity) =>
        new(product, await ConditionAsync(route, product), quantity);

    /// <summary>Picks goods of the shop's shelf B-01 into the order's Gidecekler.</summary>
    private static async Task PickedAtShopAsync(TransferRoute route, OrderDetail order, decimal quantity)
    {
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, quantity));
    }

    private static async Task ReportedAsync(TransferRoute route, Guid product, decimal quantity)
    {
        using var reported = await route.Target.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, quantity));
        Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
    }

    /// <summary>"Sevke ekle" of the surplus that is still open, from A-01.</summary>
    private static async Task AddedAsync(TransferRoute route)
    {
        var surplus = (await route.ReadAsync()).Surpluses.Single(s => s.State == TransferSurplusState.Open);
        using var added = await route.Source.Admin.AddSurplusAsync(route.Document.Id, surplus.Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id));
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);
    }
}
