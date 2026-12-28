using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// From "Araç çıktı" to the order's Gidecekler (T2-08, K3, K5): the departure frees what was not picked, the receipt gives the
/// order what it still needs and leaves the rest free in Gelenler, and what did not come stays bound until the sender decides.
/// </summary>
public sealed class OrderFetchReceiptTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private async Task<(OrderDetail Order, TransferRoute Route, Guid Product)> BoundAsync(decimal stock, decimal quantity) =>
        await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock, quantity);

    private static async Task<TransferGoodsLine> GoodsAsync(TransferRoute route, Guid product, decimal quantity) =>
        new(product, (await route.ReadAsync()).Goods.First(g => g.ProductId == product).ConditionId, quantity);

    /// <summary>The flow table of the brief, step by step: the shop's Satılabilir never rises and the customer's goods are sold once.</summary>
    [Fact]
    public async Task Goods_go_to_the_orders_Gidecekler_and_are_sold_once()
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));

        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        Assert.Equal((3m, 0m), (await route.OrderAsync(order)).Fetching());
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));

        var taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);

        Assert.Equal([new OrderQuantity(product, 3)], taken.ForOrder);
        Assert.Equal(TransferStatus.Received, taken.Transfer.Header.Status);
        Assert.Equal((3m, 0m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        var there = await route.OrderAsync(order);
        Assert.Equal(((3m, 0m, 3m, 0m, 0m, 0m), (0m, 0m)), (there.State(), there.Fetching()));
        var arrived = there.History[0];
        Assert.Equal(
            (OrderEventKind.Arrived, (Guid?)product, (decimal?)3m, (Guid?)taken.Operation.MovementId, order.Fetches[0].Code),
            (arrived.Kind, arrived.ProductId, arrived.Quantity, arrived.MovementId, arrived.Note));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));

        // Goods of a customer are nobody else's to sell at the shop either.
        Assert.False((await route.Target.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, branchId: route.Target.Branch.Id)]))).Succeeded);

        var closed = (await route.DeliveredAsync(order, product, 3)).Order;
        Assert.Equal((3m, 3m, 0m, 0m, 0m, 0m), closed.State());
        Assert.NotNull((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);
        Assert.Equal(1, await route.Target.InventoryAsync(db => db.StockMovements.CountAsync(m => m.DocumentId == order.Header.Id && m.Kind == MovementKind.Deliver, Ct)));
        Assert.Equal(7m, (await route.Source.QuantsAsync(product)).Sum(q => q.Quantity));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task The_departure_frees_what_was_not_picked()
    {
        var (order, route, product) = await BoundAsync(stock: 10, quantity: 3);
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        await route.Source.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 2));
        var before = await route.OrderAsync(order);

        await route.Source.Admin.DispatchedAsync(route.Document.Id);

        Assert.Equal(0m, await route.Source.InventoryAsync(db => db.TransferLines.Where(l => l.TransferId == route.Document.Id).SumAsync(l => l.AllocatedQuantity, Ct)));
        Assert.Equal((8m, 0m), await route.AssertAllocationsAsync(product));
        var after = await route.OrderAsync(order);
        Assert.Equal((2m, 1m), after.Fetching());
        Assert.Equal(
            (OrderEventKind.RequestReleased, (Guid?)product, (decimal?)1m, $"{order.Fetches[0].Code} · Gönderilmedi"),
            (after.History[0].Kind, after.History[0].ProductId, after.History[0].Quantity, after.History[0].Note));
        Assert.NotEqual(before.Header.Version, after.Header.Version);

        // The rest is asked for again, from there or elsewhere.
        await route.FetchedAsync(after, (product, 1));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Nothing_leaves_for_an_order_that_was_cancelled()
    {
        var (order, route, product) = await BoundAsync(stock: 3, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        var form = (await route.ReadAsync()).Departure();
        await route.CancelledAsync(order);

        using var refused = await route.Source.Admin.DispatchTransferAsync(route.Document.Id, form);

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal("Bu transferin siparişi iptal edildi; malı rafa geri alın.", (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString());
        Assert.Equal((TransferStatus.Preparing, 3m), ((await route.ReadAsync()).Header.Status, await route.AtSourceAsync(product, BinKind.Outgoing)));
        await route.Source.PostedAsync(route.Return(product, 3));
        Assert.Equal((3m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Example D, and goods added to the vehicle afterwards: the order gets what it still needs, the rest is anybody's.</summary>
    [Fact]
    public async Task Surplus_and_excess_go_to_Gelenler()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 9, quantity: 3);
        await route.ChangedAsync(order, product, 1);

        var taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);

        Assert.Equal([new OrderQuantity(product, 1)], taken.ForOrder);
        Assert.Equal((1m, 2m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((6m, 2m), await route.AssertAllocationsAsync(product));

        // Those two are allocated to it when it wants four after all; four more turn up in the vehicle.
        order = await route.ChangedAsync(order, product, 4);
        Assert.Equal((4m, 0m, 1m, 2m, 1m, 0m), order.State());
        using (var reported = await route.Target.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 4)))
        {
            Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
        }

        var surplus = Assert.Single((await route.ReadAsync()).Surpluses);
        using (var added = await route.Source.Admin.AddSurplusAsync(route.Document.Id, surplus.Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id)))
        {
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        }

        Assert.Equal((4m, 0m), (await route.OrderAsync(order)).Fetching());
        taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);

        // It holds four and wants four, so nothing stays allocated to it: the goods in Gelenler are free.
        Assert.Equal([new OrderQuantity(product, 3)], taken.ForOrder);
        var after = await route.OrderAsync(order);
        Assert.Equal(((4m, 0m, 4m, 0m, 0m), (0m, 0m)), ((after.State().Quantity, after.State().Delivered, after.State().Held, after.State().Allocated, after.State().Waiting), after.Fetching()));
        Assert.Equal((4m, 3m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((2m, 3m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Example C: the customer gave up while the vehicle was on its way; the goods are free at the shop and the order stays cancelled.</summary>
    [Fact]
    public async Task Goods_of_a_cancelled_order_are_free_where_they_arrive()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 3, quantity: 3);
        await route.CancelledAsync(order);

        var taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);

        Assert.Empty(taken.ForOrder);
        Assert.Equal((0m, 3m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        var row = await route.Target.OrderRowAsync(order.Header.Id);
        Assert.NotNull(row.CancelledAt);
        Assert.NotNull(row.ClosedAt);
        Assert.DoesNotContain(await route.Target.EventsAsync(order.Header.Id), e => e.Kind is OrderEventKind.Reopened or OrderEventKind.Arrived);
        Assert.Equal((0m, 3m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>K5: the split was made for what the order needed then; the same form later is answered with that, not split again.</summary>
    [Fact]
    public async Task A_receipt_sent_again_is_answered_as_written()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.ChangedAsync(order, product, 4);
        var form = new ReceiveTransferRequest(Key, [await GoodsAsync(route, product, 2), await GoodsAsync(route, product, 3)]);

        var answers = await StartLine.RunAsync(6, async _ =>
        {
            using var response = await route.Target.Admin.ReceiveTransferAsync(route.Document.Id, form);
            return await PickingTestData.ReadAsync<TransferOperationResult>(response);
        });
        await route.DeliveredAsync(order, product, 4);
        using var late = await route.Target.Admin.ReceiveTransferAsync(route.Document.Id, form);
        var again = await PickingTestData.ReadAsync<TransferOperationResult>(late);

        Assert.All([.. answers, again], a => Assert.Equal([new OrderQuantity(product, 4)], a.ForOrder));
        Assert.Single(answers.Append(again).Select(a => a.Operation.MovementId).Distinct());
        Assert.True(again.Operation.AlreadyPosted);
        Assert.Equal((0m, 1m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));

        using var other = await route.Target.Admin.ReceiveTransferAsync(route.Document.Id, form with { Lines = [await GoodsAsync(route, product, 5)] });
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), (other.StatusCode, (await StockOperationTestData.ProblemAsync(other)).GetProperty("title").GetString()));
        Assert.Equal((0m, 1m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>A refusal speaks of the form's line, not of the two the receipt was split into.</summary>
    [Fact]
    public async Task More_than_is_on_the_way_is_refused_on_the_line_of_the_form()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.ChangedAsync(order, product, 2);

        using var refused = await route.Target.Admin.ReceiveTransferAsync(
            route.Document.Id, new ReceiveTransferRequest(Key, [await GoodsAsync(route, product, 1), await GoodsAsync(route, product, 6)]));

        var problem = await StockOperationTestData.ProblemAsync(refused);
        Assert.Equal(
            (HttpStatusCode.Conflict, "En çok 4 yolda.", 4m, "lines[1].quantity"),
            (refused.StatusCode, problem.GetProperty("title").GetString(), problem.GetProperty("available").GetDecimal(), problem.GetProperty("field").GetString()));
        Assert.Equal(5m, await route.AtSourceAsync(product, BinKind.InTransit));
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Example B: two of three came; the third is neither waited for nor given again until the sender says what became of it.</summary>
    [Theory]
    [InlineData("found")]
    [InlineData("lost")]
    [InlineData("kept")]
    public async Task Missing_goods_stay_bound_until_decided(string answer)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 3, quantity: 3);
        var one = await GoodsAsync(route, product, 1);
        await route.Target.Admin.TakenOverAsync(route.Document.Id, one with { Quantity = 2 });
        Assert.Equal((2m, 1m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.InTransit)));
        Assert.Equal((1m, 0m), (await route.OrderAsync(order)).Fetching());

        var delivered = (await route.DeliveredAsync(order, product, 2)).Order;
        Assert.Equal((3m, 2m, 0m, 0m, 0m, 0m), delivered.State());
        Assert.Null((await route.Target.OrderRowAsync(order.Header.Id)).ClosedAt);

        if (answer == "found")
        {
            Assert.Equal([new OrderQuantity(product, 1)], (await route.Target.Admin.TakenOverAsync(route.Document.Id)).ForOrder);
            Assert.Equal((3m, 2m, 1m, 0m, 0m, 0m), (await route.OrderAsync(order)).State());
        }
        else
        {
            using var decided = answer == "lost"
                ? await route.Source.Admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [one], "Kayboldu"))
                : await route.Source.Admin.KeepTransferAsync(
                    route.Document.Id, new KeepTransferRequest(Key, [new TransferKeptLine(product, one.ConditionId, 1, route.Source.Bin("A-01").Id)], "Depoda kalmış"));
            Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
            var after = await route.OrderAsync(order);
            Assert.Equal((0m, 1m), after.Fetching());
            Assert.Equal(
                (OrderEventKind.RequestReleased, (Guid?)product, (decimal?)1m, $"{order.Fetches[0].Code} · {(answer == "lost" ? "Kayıp" : "Gönderende kaldı")}"),
                (after.History[0].Kind, after.History[0].ProductId, after.History[0].Quantity, after.History[0].Note));
            Assert.NotNull(after.History[0].MovementId);
            Assert.NotEqual(delivered.Header.Version, after.Header.Version);
        }

        Assert.Equal((answer == "kept" ? 1m : 0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>K3: the rules are the engine's, whoever writes the movement.</summary>
    [Fact]
    public async Task The_engine_gives_goods_only_to_the_transfers_own_order_and_no_more_than_it_needs()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 9, quantity: 3);
        var stranger = await route.Target.WriteOrderAsync(product, 5, 0);
        var plain = route.For(await route.OpenedAsync(new TransferProduct(product, 2)));
        await plain.Source.PostedAsync(plain.Picking(product, 2));
        await plain.SentAsync(product, 2);

        PostingRequest Give(TransferRoute from, Guid to, decimal quantity, BinKind area = BinKind.Outgoing) => new(
            MovementKind.TransferReceipt,
            [from.Arrival(product, quantity) with { To = new StockTarget(from.Target.Area(area).Id, Document: new DocumentRef(DocumentKind.CustomerOrder, to)) }],
            Document: from.Document);

        foreach (var wrong in new[] { Give(route, stranger, 1), Give(plain, order.Header.Id, 1), Give(plain, stranger, 1) })
        {
            var refused = await route.Source.PostAsync(wrong);
            Assert.Equal((PostingFailureCode.Invalid, StockPosting.OwnOrderMessage, "lines[0].to"), (refused.Failure!.Code, refused.Failure.Message, refused.Failure.Field));
        }

        Assert.Equal(PostingFailureCode.Invalid, (await route.Source.PostAsync(Give(route, order.Header.Id, 1, BinKind.Incoming))).Failure!.Code);
        Assert.Equal(PostingFailureCode.Invalid, (await route.Source.PostAsync(Give(route, order.Header.Id, 1) with
        {
            Lines = [route.Arrival(product, 1) with { To = new StockTarget(route.Target.Area(BinKind.Outgoing).Id) }],
        })).Failure!.Code);

        await route.ChangedAsync(order, product, 2);
        var over = await route.Source.PostAsync(Give(route, order.Header.Id, 3));
        Assert.Equal((PostingFailureCode.Conflict, StockPosting.OrderNeedChangedMessage), (over.Failure!.Code, over.Failure.Message));

        // Nor less than it needs, while the goods are there.
        var kept = await route.Source.PostAsync(new PostingRequest(MovementKind.TransferReceipt, [route.Arrival(product, 1)], Document: route.Document));
        Assert.Equal((PostingFailureCode.Conflict, StockPosting.OrderNeedChangedMessage), (kept.Failure!.Code, kept.Failure.Message));

        await route.CancelledAsync(order);
        var gone = await route.Source.PostAsync(Give(route, order.Header.Id, 1));
        Assert.Equal((PostingFailureCode.Conflict, StockPosting.OrderNeedChangedMessage), (gone.Failure!.Code, gone.Failure.Message));
        Assert.Equal((0m, 0m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((4m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// The split is made before the locks. Without a race: while the receipt waits for the order, the order is lowered to one;
    /// the receipt is refused by the engine, split again and written.
    /// </summary>
    [Fact]
    public async Task An_order_lowered_meanwhile_gets_what_it_needs_now()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 3, quantity: 3);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<TransferOperationResult> receiving;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await db.Database.ExecuteSqlAsync($"UPDATE inventory.Reservations SET UpdatedAt = UpdatedAt WHERE Id = {order.Header.Id}", Ct);
            receiving = route.Target.Admin.TakenOverAsync(route.Document.Id);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The receipt never reached the order.");
                await Task.Delay(50, Ct);
            }

            // K6: it holds the shop's allocation row by now, which its settling of the order may change.
            Assert.Empty(await db.Database.SqlQuery<Guid>(
                $"SELECT ProductId AS [Value] FROM inventory.ProductAllocations WITH (UPDLOCK, READPAST) WHERE ProductId = {product} AND BranchId = {route.Target.Branch.Id}").ToListAsync(Ct));

            await db.Database.ExecuteSqlAsync($"UPDATE inventory.CustomerOrderLines SET Quantity = 1 WHERE OrderId = {order.Header.Id}", Ct);
            await other.CommitAsync(Ct);
        }

        Assert.Equal([new OrderQuantity(product, 1)], (await receiving).ForOrder);
        Assert.Equal((1m, 2m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((0m, 2m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>The mirror: lowered to three the receipt was split three and two, and the order wants its five again before the receipt gets its lock.</summary>
    [Fact]
    public async Task An_order_raised_meanwhile_gets_what_it_needs_now()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.ChangedAsync(order, product, 3);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<TransferOperationResult> receiving;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await AllocationStore.LockOrderAsync(db, order.Header.Id, Ct);
            receiving = route.Target.Admin.TakenOverAsync(route.Document.Id);
            await db.WaitedForAsync();
            await db.Database.ExecuteSqlAsync($"UPDATE inventory.CustomerOrderLines SET Quantity = 5 WHERE OrderId = {order.Header.Id}", Ct);
            await other.CommitAsync(Ct);
        }

        Assert.Equal([new OrderQuantity(product, 5)], (await receiving).ForOrder);
        Assert.Equal((5m, 0m, 5m, 0m, 0m, 0m), (await route.OrderAsync(order)).State());
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>The split is made anew once: an order that changes under the second one too ends the step with a clear refusal, and nothing is written.</summary>
    [Fact]
    public async Task An_order_that_changes_twice_meanwhile_ends_in_a_refusal()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(stock: 5, quantity: 5);
        await route.ChangedAsync(order, product, 3);
        var arrival = (await route.ReadAsync()).Arrival();
        await using var scopes = factory.Services.CreateAsyncScope();
        await using var laterScope = factory.Services.CreateAsyncScope();
        var db = scopes.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var later = laterScope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await using var second = await later.Database.BeginTransactionAsync(Ct);
        var session = await later.Database.SqlQuery<short>($"SELECT @@SPID AS [Value]").SingleAsync(Ct);
        Task<HttpResponseMessage> receiving;
        Task<CustomerOrder?> next;
        await using (var first = await db.Database.BeginTransactionAsync(Ct))
        {
            await AllocationStore.LockOrderAsync(db, order.Header.Id, Ct);
            receiving = route.Target.Admin.ReceiveTransferAsync(route.Document.Id, arrival);
            await db.WaitedForAsync();

            // The second change stands in line behind the receipt, so it has the order before the receipt comes back to it.
            next = AllocationStore.LockOrderAsync(later, order.Header.Id, Ct);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE session_id = {session} AND blocking_session_id <> 0").SingleAsync(Ct) == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The second change never stood in line.");
                await Task.Delay(50, Ct);
            }

            await db.Database.ExecuteSqlAsync($"UPDATE inventory.CustomerOrderLines SET Quantity = 5 WHERE OrderId = {order.Header.Id}", Ct);
            await first.CommitAsync(Ct);
        }

        await next;
        await later.WaitedForAsync();
        await later.Database.ExecuteSqlAsync($"UPDATE inventory.CustomerOrderLines SET Quantity = 4 WHERE OrderId = {order.Header.Id}", Ct);
        await second.CommitAsync(Ct);

        using var refused = await receiving;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains(StockPosting.OrderNeedChangedMessage, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal((0m, 0m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));

        // Sent again it is split by what the order wants now, and what nobody needs is free.
        Assert.Equal([new OrderQuantity(product, 4)], (await route.Target.Admin.TakenOverAsync(route.Document.Id)).ForOrder);
        Assert.Equal((0m, 1m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// Goods added to the vehicle are the order's too: with them more comes than it asked for, so what the shop's shelf had set
    /// aside is not given on top, the refusal says why, and it is free once goods arrive.
    /// </summary>
    [Fact]
    public async Task Added_goods_on_the_way_take_the_place_of_the_shops_own()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 5)), (product, 3));
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        using (var reported = await route.Target.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 2)))
        {
            Assert.Equal(HttpStatusCode.OK, reported.StatusCode);
        }

        using (var added = await route.Source.Admin.AddSurplusAsync(
            route.Document.Id, Assert.Single((await route.ReadAsync()).Surpluses).Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id)))
        {
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        }

        using (var delivered = await route.Target.Admin.OrderActionAsync(order.Header.Id, "deliver", new DeliverOrderRequest(
            Key, [new DeliverLine(product, 2) { FromBinId = route.Target.Bin("B-01").Id }])))
        {
            Assert.Equal(HttpStatusCode.Conflict, delivered.StatusCode);
            Assert.Contains("bu üründen 5 başka lokasyondan geliyor", await delivered.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        await route.Target.Admin.TakenOverAsync(route.Document.Id, await GoodsAsync(route, product, 1));

        order = await route.OrderAsync(order);
        Assert.Equal(((5m, 0m, 1m, 0m, 0m, 2m), 4m), (order.State(), order.Fetching().Coming));
        Assert.Equal((5m, 2m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>An unbound transfer's receipt says nothing of an order.</summary>
    [Fact]
    public async Task Any_other_transfer_arrives_in_Gelenler_as_before()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 2);
        var waiting = await route.Target.OrderedAsync((product, 2));
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 2)));
        await route.Source.PostedAsync(route.Picking(product, 2));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);

        var taken = await route.Target.Admin.TakenOverAsync(route.Document.Id);

        Assert.Empty(taken.ForOrder);
        Assert.Equal((0m, 2m), (await route.AtShopAsync(product, BinKind.Outgoing), await route.AtShopAsync(product, BinKind.Incoming)));
        Assert.Equal((0m, 2m), (await route.OrderAsync(waiting)).Fetching());
        Assert.Equal((0m, 2m), await route.AssertAllocationsAsync(product));
    }
}
