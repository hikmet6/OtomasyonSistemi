using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Bound transfers under real SQL Server concurrency (T2-08, K6), from an async barrier. After every round the allocation
/// invariants hold at both ends, and no command may lose a deadlock: starting over would hide a second lock order.
/// </summary>
public sealed class OrderFetchConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> FetchAsync(TransferRoute route, OrderDetail order, Guid product, decimal quantity) =>
        route.Target.Admin.OrderActionAsync(order.Header.Id, "fetches", route.Fetch(order, (product, quantity)));

    /// <summary>Two orders ask for the last piece, one of them from its own shelf's side of the depot: one gets it, the other is told there is none.</summary>
    [Fact]
    public async Task Two_requests_for_the_last_piece()
    {
        var route = await TransferRoute.CreateAsync(factory);
        using var watch = await DeadlockWatch.StartAsync(route.Source);
        for (var round = 0; round < Rounds; round++)
        {
            var product = (await route.Source.BearingAsync()).Id;
            await route.Source.ReceiveAsync(product, "A-01", 1);
            var orders = new[] { await route.Target.OrderedAsync((product, 1)), await route.Target.OrderedAsync((product, 1)) };

            var answers = await StartLine.RunAsync(2, async i =>
            {
                using var response = await FetchAsync(route, orders[i], product, 1);
                return (response.StatusCode, Available: response.IsSuccessStatusCode ? 1m : (await StockOperationTestData.ProblemAsync(response)).GetProperty("available").GetDecimal());
            });

            Assert.Equal([(HttpStatusCode.OK, 1m), (HttpStatusCode.BadRequest, 0m)], answers.OrderBy(a => a.StatusCode));
            Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
        }

        Assert.Empty(watch.Lost);
    }

    /// <summary>"İsteği geri çek" against the depot's picking: either nothing is picked and the goods are free, or the picking stands and the order keeps them.</summary>
    [Fact]
    public async Task Cancel_against_picking()
    {
        var start = await TransferRoute.CreateAsync(factory);
        using var watch = await DeadlockWatch.StartAsync(start.Source);
        var picked = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var (order, route, product) = await start.BoundAsync(stock: 5, quantity: 3);
            var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
            var pick = new PickRequest(StockOperationTestData.NewKey(), [new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3)]);

            var done = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await route.Source.Admin.PickAsync(list.Header.Id, pick)
                    : await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, new(StockOperationTestData.NewKey(), order.Header.Version));
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
                return response.StatusCode == HttpStatusCode.OK;
            });

            Assert.NotEqual(done[0], done[1]);
            picked += done[0] ? 1 : 0;
            Assert.Equal(done[0] ? 3m : 0m, await route.AtSourceAsync(product, BinKind.Outgoing));
            Assert.Equal(done[0] ? (3m, 0m) : (0m, 3m), (await route.OrderAsync(order)).Fetching());
            Assert.Equal((done[0] ? 2m : 5m, 0m), await route.AssertAllocationsAsync(product));
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"The picking won {picked} of {Rounds}.");
        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// The customer gives up while the goods are taken over: they are either the order's, or all free in Gelenler, and the
    /// receipt is written in both cases.
    /// </summary>
    [Fact]
    public async Task Cancel_against_receipt()
    {
        var start = await TransferRoute.CreateAsync(factory);
        using var watch = await DeadlockWatch.StartAsync(start.Source);
        for (var round = 0; round < Rounds; round++)
        {
            var (order, route, product) = await start.BoundAsync(stock: 3, quantity: 3);
            await route.Source.PostedAsync(route.Picking(product, 3));
            await route.Source.Admin.DispatchedAsync(route.Document.Id);
            var form = (await route.ReadAsync()).Arrival();
            var version = (await route.OrderAsync(order)).Header.Version;

            var done = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await route.Target.Admin.ReceiveTransferAsync(route.Document.Id, form)
                    : await route.Target.Admin.OrderActionAsync(order.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version));
                Assert.True(
                    response.StatusCode == HttpStatusCode.OK || (i == 1 && response.StatusCode == HttpStatusCode.Conflict),
                    $"{i}: {response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
                return response.StatusCode == HttpStatusCode.OK;
            });

            var there = (await route.Target.QuantsAsync(product)).Where(q => q.BranchId == route.Target.Branch.Id).ToLookup(q => q.BinKind, q => q.Quantity);
            Assert.Equal(done[1] ? (0m, 3m) : (3m, 0m), (there[BinKind.Outgoing].Sum(), there[BinKind.Incoming].Sum()));
            Assert.Equal(done[1], (await route.Target.OrderRowAsync(order.Header.Id)).CancelledAt is not null);
            Assert.Equal((0m, done[1] ? 3m : 0m), await route.AssertAllocationsAsync(product));
        }

        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// K6: each location asks the other for two products while both take goods from their shelves past the allocations and pick:
    /// everything locks the rows of both locations in one order, so all of it goes through without a deadlock.
    /// </summary>
    [Fact]
    public async Task Two_locations_ask_each_other_while_both_sell_past_the_allocations()
    {
        var there = await TransferRoute.CreateAsync(factory);
        var back = new TransferRoute(there.Target, there.Source, default);
        var may = there.Source.Actor with { MayOverrideAllocation = true };
        using var watch = await DeadlockWatch.StartAsync(there.Source);
        for (var round = 0; round < Rounds; round++)
        {
            var (a, b) = ((await there.Source.BearingAsync()).Id, (await there.Source.BearingAsync()).Id);
            // Ordered before anything is there, so all of it waits; what each order already asked for is what the sales cut.
            var (first, second) = (await there.Target.OrderedAsync((a, 8), (b, 8)), await there.Source.OrderedAsync((b, 8), (a, 8)));
            foreach (var product in new[] { a, b })
            {
                await there.Source.ReceiveAsync(product, "A-01", 5);
                await there.Target.ReceiveAsync(product, "B-01", 5);
            }

            (first, var ours) = await there.FetchedAsync(first, (a, 4), (b, 4));
            (second, var theirs) = await back.FetchedAsync(second, (b, 4), (a, 4));

            var done = await StartLine.RunAsync(6, async i =>
            {
                switch (i)
                {
                    case 0:
                    {
                        using var response = await there.Target.Admin.OrderActionAsync(first.Header.Id, "fetches", there.Fetch(first, (b, 1), (a, 1)));
                        return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest;
                    }

                    case 1:
                    {
                        using var response = await there.Source.Admin.OrderActionAsync(second.Header.Id, "fetches", back.Fetch(second, (a, 1), (b, 1)));
                        return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest;
                    }

                    case 2:
                        return (await there.Source.PostAsync(Past(there.Source, "A-01", a, b), may)).Succeeded;
                    case 3:
                        return (await there.Target.PostAsync(Past(there.Target, "B-01", b, a), may)).Succeeded;
                    case 4:
                        return await ours.Source.PostAsync(ours.Picking(a, 1)) is { Failure: null or { Code: PostingFailureCode.Conflict } };
                    default:
                        return await theirs.Source.PostAsync(Pick(theirs, "B-01", b)) is { Failure: null or { Code: PostingFailureCode.Conflict } };
                }
            });

            Assert.All(done, Assert.True);
            await there.AssertAllocationsAsync(a, b);
        }

        Assert.Empty(watch.Lost);
    }


    /// <summary>
    /// K6: an order at each location picks past the allocations the goods the other one's transfer has there. Each picking holds
    /// its own order and cuts the other's, and no row of stock keeps the two apart: the headers have to come in one order.
    /// </summary>
    [Fact]
    public async Task Two_pickings_that_cut_each_others_order()
    {
        var there = await TransferRoute.CreateAsync(factory);
        var back = new TransferRoute(there.Target, there.Source, default);
        var may = there.Source.Actor with { MayOverrideAllocation = true };
        using var watch = await DeadlockWatch.StartAsync(there.Source);
        for (var round = 0; round < Rounds; round++)
        {
            var (a, b) = ((await there.Source.BearingAsync()).Id, (await there.Source.BearingAsync()).Id);
            var (first, second) = (await there.Target.OrderedAsync((a, 3), (b, 1)), await there.Source.OrderedAsync((b, 3), (a, 1)));
            await there.Source.ReceiveAsync(a, "A-01", 3);
            await there.Target.ReceiveAsync(b, "B-01", 3);
            (first, _) = await there.FetchedAsync(first, (a, 3));
            (second, _) = await back.FetchedAsync(second, (b, 3));

            var done = await StartLine.RunAsync(2, i => i == 0
                ? there.Source.PostAsync(Own(there.Source, "A-01", second.Header.Id, a), may)
                : there.Target.PostAsync(Own(there.Target, "B-01", first.Header.Id, b), may));

            Assert.All(done, d => Assert.True(d.Succeeded, d.Failure?.Message));
            Assert.Equal((2m, 1m), (await there.OrderAsync(first)).Fetching(a));
            Assert.Equal((0m, 0m), await there.AssertAllocationsAsync(a, b));
        }

        Assert.Empty(watch.Lost);

        static PostingRequest Own(StockWorld world, string shelf, Guid order, Guid product) => new(
            MovementKind.Pick,
            [new PostingLine(product, 1, From: new StockSource(BinId: world.Bin(shelf).Id),
                To: new StockTarget(world.Area(BinKind.Outgoing).Id, Document: new DocumentRef(DocumentKind.CustomerOrder, order)))],
            Document: new DocumentRef(DocumentKind.CustomerOrder, order),
            OverrideAllocation: true);
    }

    /// <summary>K6 without a race: a step of the depot that waits for the order holds nothing of the pick list yet, which comes after it.</summary>
    [Theory]
    [InlineData("return")]
    [InlineData("dispatch")]
    [InlineData("cancel")]
    public async Task The_order_is_locked_before_the_pick_list(string step)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 3, quantity: 3);
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        if (step != "cancel")
        {
            await route.Source.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 2));
        }

        var departure = (await route.ReadAsync()).Departure();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<HttpResponseMessage> answer;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await db.Database.SqlQuery<Guid>($"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, ROWLOCK) WHERE Id = {order.Header.Id}").ToListAsync(Ct);
            answer = step switch
            {
                "dispatch" => route.Source.Admin.DispatchTransferAsync(route.Document.Id, departure),
                "cancel" => route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok"),
                _ => route.Source.Admin.ReturnTransferAsync(route.Document.Id, new ReturnTransferRequest(
                    StockOperationTestData.NewKey(), [new TransferReturnLine(product, 1, route.Source.Bin("A-01").Id)])),
            };
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The step never reached the order.");
                await Task.Delay(50, Ct);
            }

            Assert.Equal([list.Header.Id], await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM inventory.PickLists WITH (UPDLOCK, READPAST) WHERE Id = {list.Header.Id}").ToListAsync(Ct));
            await other.RollbackAsync(Ct);
        }

        using var returned = await answer;
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.Equal((step switch { "dispatch" => 1m, "cancel" => 3m, _ => 0m }, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// K6 without a race: a picking that may cut the allocations of others takes its own transfer's header before any order's, so
    /// it already holds that one while it waits for the orders.
    /// </summary>
    [Fact]
    public async Task A_picking_that_cuts_others_locks_its_transfer_before_the_orders()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var (first, route, product) = await start.BoundAsync(stock: 3, quantity: 2);
        var second = (await start.FetchedAsync(await route.Target.OrderedAsync((product, 1)), (product, 1))).Order;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<PostedMovement> picking;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await AllocationStore.LockOrderAsync(db, first.Header.Id, Ct);
            await AllocationStore.LockOrderAsync(db, second.Header.Id, Ct);
            picking = route.Source.PostedAsync(
                route.Picking(product, 2) with { OverrideAllocation = true }, route.Source.Actor with { MayOverrideAllocation = true });
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
            {
                if (picking.IsCompleted)
                {
                    await picking;
                }

                Assert.True(DateTime.UtcNow < deadline, "The picking never reached the orders.");
                await Task.Delay(50, Ct);
            }

            Assert.Empty(await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM inventory.Transfers WITH (UPDLOCK, READPAST) WHERE Id = {route.Document.Id}").ToListAsync(Ct));
            await other.RollbackAsync(Ct);
        }

        await picking;
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// K6 without a race, for "Araç çıktı": what nobody picked is freed in its document step, so it holds the depot's row of that
    /// product as well as of the one that leaves by the time it waits for the transfer.
    /// </summary>
    [Fact]
    public async Task A_departure_holds_the_rows_of_what_stays_behind()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var (sent, left) = ((await start.Source.BearingAsync()).Id, (await start.Source.BearingAsync()).Id);
        await start.Source.ReceiveAsync(sent, "A-01", 2);
        await start.Source.ReceiveAsync(left, "A-01", 2);
        var (_, route) = await start.FetchedAsync(await start.Target.OrderedAsync((sent, 2), (left, 2)), (sent, 2), (left, 2));
        await route.Source.PostedAsync(route.Picking(sent, 2));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<TransferOperationResult> leaving;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await TransferRules.LockAsync(db, route.Document.Id, Ct);
            leaving = route.Source.Admin.DispatchedAsync(route.Document.Id);
            await db.WaitedForAsync();
            Assert.Empty(await db.Database.SqlQuery<Guid>(
                $"SELECT ProductId AS [Value] FROM inventory.ProductAllocations WITH (UPDLOCK, READPAST) WHERE ProductId IN ({sent}, {left}) AND BranchId = {route.Source.Branch.Id}").ToListAsync(Ct));
            await other.RollbackAsync(Ct);
        }

        await leaving;
        Assert.Equal((2m, 0m), await route.AssertAllocationsAsync(left, sent));
    }

    /// <summary>
    /// K6 without a race, for giving up: whoever cancels holds the allocation rows of the depot when it waits for the transfer,
    /// and the order's header not yet, with a movement or without one.
    /// </summary>
    [Theory]
    [InlineData("depot")]
    [InlineData("order")]
    [InlineData("order with goods")]
    public async Task Giving_up_takes_its_locks_in_the_one_order(string by)
    {
        var start = await TransferRoute.CreateAsync(factory);
        var (product, here) = ((await start.Source.BearingAsync()).Id, (await start.Source.BearingAsync()).Id);
        await start.Source.ReceiveAsync(product, "A-01", 3);
        await start.Target.ReceiveAsync(here, "B-01", 1);
        var (order, route) = await start.FetchedAsync(await start.Target.OrderedAsync((product, 3), (here, 1)), (product, 3));
        if (by == "order with goods")
        {
            var own = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
            await route.Target.Admin.PickedAsync(own.Header.Id, new PickLineRequest(own.Lines[0].Id, route.Target.Bin("B-01").Id, 1));
            order = await route.OrderAsync(order);
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<HttpResponseMessage> answer;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await TransferRules.LockAsync(db, route.Document.Id, Ct);
            answer = by == "depot"
                ? route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok")
                : route.Target.Admin.OrderActionAsync(order.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), order.Header.Version));
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "It never had to wait.");
                await Task.Delay(50, Ct);
            }

            Assert.Empty(await db.Database.SqlQuery<Guid>(
                $"SELECT ProductId AS [Value] FROM inventory.ProductAllocations WITH (UPDLOCK, READPAST) WHERE ProductId = {product} AND BranchId = {route.Source.Branch.Id}").ToListAsync(Ct));
            Assert.Equal([order.Header.Id], await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, READPAST) WHERE Id = {order.Header.Id}").ToListAsync(Ct));
            await other.RollbackAsync(Ct);
        }

        using var cancelled = await answer;
        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Equal((3m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// K7 against every step of the depot: whichever is first, the order's side goes through, the depot's step is written or
    /// refused, and nothing is left behind: what the transfer still has is picked and can be put back, which closes it.
    /// </summary>
    [Theory]
    [InlineData("cancel", "pick")]
    [InlineData("cancel", "dispatch")]
    [InlineData("cancel", "return")]
    [InlineData("cancel", "depot")]
    [InlineData("lower", "pick")]
    [InlineData("lower", "dispatch")]
    [InlineData("lower", "return")]
    [InlineData("lower", "depot")]
    public async Task Giving_up_against_the_depot(string side, string step)
    {
        var start = await TransferRoute.CreateAsync(factory);
        using var watch = await DeadlockWatch.StartAsync(start.Source);
        var (written, gaveUp) = (0, 0);
        for (var round = 0; round < Rounds / 2; round++)
        {
            var (order, route, product) = await start.BoundAsync(stock: 5, quantity: 3);
            if (step is "dispatch" or "return")
            {
                await route.Source.PostedAsync(route.Picking(product, 2));
            }

            order = await route.OrderAsync(order);
            var departure = (await route.ReadAsync()).Departure();

            var late = TimeSpan.FromMilliseconds(5 * round);
            var done = await StartLine.RunAsync(2, async i =>
            {
                // The depot's step is the shorter one: started a little later each round, it is the first in some and the second in others.
                if (i == 0)
                {
                    await Task.Delay(late, Ct);
                }

                if (i == 0 && step == "pick")
                {
                    return (await route.Source.PostAsync(route.Picking(product, 3))).Succeeded;
                }

                using var response = i == 1
                    ? side == "cancel"
                        ? await route.Target.Admin.OrderActionAsync(order.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), order.Header.Version))
                        : await route.Target.Admin.OrderActionAsync(order.Header.Id, "quantities", new ChangeOrderQuantitiesRequest(
                            StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(product, 1)]))
                    : step switch
                    {
                        "dispatch" => await route.Source.Admin.DispatchTransferAsync(route.Document.Id, departure),
                        "return" => await route.Source.Admin.ReturnTransferAsync(route.Document.Id, new ReturnTransferRequest(
                            StockOperationTestData.NewKey(), [new TransferReturnLine(product, 2, route.Source.Bin("A-01").Id)])),
                        _ => await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok"),
                    };
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, $"{response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
                return response.StatusCode == HttpStatusCode.OK;
            });

            (written, gaveUp) = (written + (done[0] ? 1 : 0), gaveUp + (done[1] ? 1 : 0));
            Assert.True(done[0] || done[1]);
            await route.AssertAllocationsAsync(product);
            if (!done[1])
            {
                continue; // The depot changed the order first, and its page is told to read it again.
            }

            var transfer = await route.ReadAsync();
            var left = await route.AtSourceAsync(product, BinKind.Outgoing);
            var kept = side == "cancel" ? 0m : 1m;
            var allocated = await route.Source.InventoryAsync(db => db.TransferLines.Where(l => l.TransferId == route.Document.Id).SumAsync(l => l.AllocatedQuantity, Ct));
            Assert.True(allocated <= Math.Max(0m, kept - left), $"{allocated} allocated, {left} picked");
            Assert.Equal(transfer.Header.Status == TransferStatus.Preparing, allocated + left > 0);
            if (transfer.Header.Status == TransferStatus.Preparing && left > 0)
            {
                await route.Source.PostedAsync(route.Return(product, left));
                Assert.Equal(kept == 0 ? TransferStatus.Cancelled : TransferStatus.Preparing, (await route.ReadAsync()).Header.Status);
                Assert.Equal((5m - kept, 0m), await route.AssertAllocationsAsync(product));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"Of {Rounds / 2}: the depot's step was written {written} times, the order's {gaveUp}.");
        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// K6 for a cancelling: two locations each cancel an order that holds goods there and fetches the same
    /// product from the other. Each needs the rows of both, and takes them in one order.
    /// </summary>
    [Fact]
    public async Task Two_locations_cancel_orders_that_fetch_from_each_other()
    {
        var there = await TransferRoute.CreateAsync(factory);
        var back = there with { Source = there.Target, Target = there.Source };
        using var watch = await DeadlockWatch.StartAsync(there.Source);
        for (var round = 0; round < Rounds; round++)
        {
            var product = (await there.Source.BearingAsync()).Id;
            await there.Source.ReceiveAsync(product, "A-01", 4);
            await there.Target.ReceiveAsync(product, "B-01", 4);
            var orders = new List<OrderDetail>();
            foreach (var route in new[] { there, back })
            {
                var order = await route.Target.OrderedAsync((product, 2));
                var shelf = route == there ? "B-01" : "A-01";
                await route.Target.PostedAsync(new PostingRequest(
                    MovementKind.Pick,
                    [new PostingLine(product, 2, From: new StockSource(BinId: route.Target.Bin(shelf).Id), To: new StockTarget(
                        route.Target.Area(BinKind.Outgoing).Id, Document: new DocumentRef(DocumentKind.CustomerOrder, order.Header.Id)))],
                    Document: new DocumentRef(DocumentKind.CustomerOrder, order.Header.Id)));
                orders.Add(order);
            }

            // Raised only now, so each shop's own shelf gives four and one more, which comes in afterwards, is asked of the other.
            orders = [await there.ChangedAsync(orders[0], product, 5), await back.ChangedAsync(orders[1], product, 5)];
            await there.Source.ReceiveAsync(product, "A-01", 1);
            await there.Target.ReceiveAsync(product, "B-01", 1);
            orders = [(await there.FetchedAsync(orders[0], (product, 1))).Order, (await back.FetchedAsync(orders[1], (product, 1))).Order];

            await StartLine.RunAsync(2, async i =>
            {
                var route = i == 0 ? there : back;
                using var response = await route.Target.Admin.OrderActionAsync(
                    orders[i].Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), orders[i].Header.Version));
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                return true;
            });

            // The two each of them picked stay in Gidecekler, to be put back (T2-09).
            Assert.Equal((3m, 3m), await there.AssertAllocationsAsync(product));
        }

        Assert.Empty(watch.Lost);
    }

    private static PostingRequest Past(StockWorld world, string shelf, params Guid[] products) => new(
        MovementKind.Sale, [.. products.Select(p => StockWorld.Out(p, 2, world.Bin(shelf).Id))], OverrideAllocation: true);

    private static PostingRequest Pick(TransferRoute route, string shelf, Guid product) => new(
        MovementKind.Pick,
        [new PostingLine(product, 1, From: new StockSource(BinId: route.Source.Bin(shelf).Id), To: new StockTarget(route.Source.Area(BinKind.Outgoing).Id, Document: route.Document))],
        Document: route.Document);
}
