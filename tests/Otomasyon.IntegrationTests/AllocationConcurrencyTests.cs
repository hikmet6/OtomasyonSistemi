using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Allocation under real SQL Server concurrency (T2-03, K9). Every scenario runs 20 rounds from an async barrier, and
/// after every round the invariants hold: the total is the sum of the lines, it is no more than Raf + Gelenler, and no
/// balance is below zero. An exception in a runner fails the test.
/// </summary>
public sealed class AllocationConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostingRequest Sale(StockWorld world, decimal quantity, bool over, params Guid[] products) =>
        new(MovementKind.Sale, [.. products.Select(p => StockWorld.Out(p, quantity, branchId: world.Branch.Id))], OverrideAllocation: over);

    [Fact]
    public async Task Sixteen_sales_take_the_free_goods_and_none_of_the_allocated_ones()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);
            await world.ReceiveAsync(product.Id, "A-02", 5);
            var order = await world.WriteOrderAsync(product.Id, 6, 6);

            var outcomes = await StartLine.RunAsync(16, _ => world.PostAsync(Sale(world, 1, false, product.Id)));

            Assert.Equal(4, outcomes.Count(o => o.Succeeded));
            Assert.All(outcomes.Where(o => !o.Succeeded), o => Assert.Equal((PostingFailureCode.Allocated, 0m), (o.Failure!.Code, o.Failure.Available)));
            Assert.Equal(6m, await world.AllocatedAsync(order, product.Id));
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    [Fact]
    public async Task Overriding_sales_and_waste_cut_the_orders_by_exactly_what_they_take()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var may = world.Actor with { MayOverrideAllocation = true };
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 10);
            var first = await world.WriteOrderAsync(product.Id, 5, 5);
            var second = await world.WriteOrderAsync(product.Id, 5, 5);

            var outcomes = await StartLine.RunAsync(4, i => i < 2
                ? world.PostAsync(Sale(world, 2, true, product.Id), may)
                : world.PostAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)], Reason: "Kırık")));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            Assert.Equal(4m, await world.AllocatedAsync(first, product.Id) + await world.AllocatedAsync(second, product.Id));
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    /// <summary>T2-06, K19: "Depoya gönder" past the orders, beside sales past them.</summary>
    [Fact]
    public async Task Goods_sent_on_from_Gelenler_cut_the_orders_by_exactly_what_they_take()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Source;
        var may = world.Actor with { MayOverrideAllocation = true };
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, BinAreas.IncomingCode, 6);
            await world.ReceiveAsync(product.Id, "A-01", 4);
            var first = await world.WriteOrderAsync(product.Id, 5, 5);
            var second = await world.WriteOrderAsync(product.Id, 5, 5);

            var written = await StartLine.RunAsync(4, async i =>
            {
                if (i >= 2)
                {
                    return (await world.PostAsync(new PostingRequest(
                        MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)], OverrideAllocation: true), may)).Succeeded;
                }

                using var response = await world.Admin.SendIncomingAsync(new SendIncomingRequest(
                    StockOperationTestData.NewKey(), world.Branch.Id, route.Target.Branch.Id, [new(product.Id, 2)], OverrideAllocation: true));
                return response.StatusCode == HttpStatusCode.OK;
            });

            Assert.All(written, Assert.True);
            Assert.Equal(4m, await world.AllocatedAsync(first, product.Id) + await world.AllocatedAsync(second, product.Id));
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    [Fact]
    public async Task Two_products_sold_in_opposite_order_against_two_orders_all_go_through()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var may = world.Actor with { MayOverrideAllocation = true };
        for (var round = 0; round < Rounds; round++)
        {
            var (a, b) = (await world.BearingAsync(), await world.BearingAsync());
            await world.ReceiveAsync(a.Id, "A-01", 20);
            await world.ReceiveAsync(b.Id, "A-01", 20);
            await world.WriteOrderAsync(OrderPriority.Normal, null, (a.Id, 10, 10), (b.Id, 10, 10));
            await world.WriteOrderAsync(OrderPriority.Normal, null, (b.Id, 10, 10), (a.Id, 10, 10));

            var outcomes = await StartLine.RunAsync(6, i => world.PostAsync(i % 2 == 0 ? Sale(world, 2, true, a.Id, b.Id) : Sale(world, 2, true, b.Id, a.Id), may));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            Assert.Equal([0m, 0m], await world.AssertAllocationsAsync(a.Id, b.Id));
        }
    }

    [Fact]
    public async Task Postings_under_an_order_and_sales_of_its_product_keep_the_invariants()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 8);
            var order = await world.WriteOrderAsync(product.Id, 6, 4);
            var document = new DocumentRef(DocumentKind.CustomerOrder, order);
            var bin = world.Bin("A-01").Id;

            var outcomes = await StartLine.RunAsync(8, i => i % 2 == 0
                ? world.PostAsync(Sale(world, 1, false, product.Id))
                : world.PostAsync(new PostingRequest(MovementKind.Reserve,
                    [new PostingLine(product.Id, 1, From: new StockSource(BinId: bin), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: document))], Document: document)));

            // Four free and four allocated: every sale and every pick finds its own.
            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            Assert.Equal(0m, await world.AllocatedAsync(order, product.Id));
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    [Fact]
    public async Task The_first_allocation_row_of_a_product_opened_by_many_at_once_is_one_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 16);

            var outcomes = await StartLine.RunAsync(16, _ => world.PostAsync(Sale(world, 1, false, product.Id)));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            Assert.Equal(1, await world.InventoryAsync(db => db.StockQuants.CountAsync(q => q.ProductId == product.Id, Ct)));
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    /// <summary>Every answer is one of these; a 500 or a lost retry fails the test with its body.</summary>
    private static async Task AssertStatusAsync(HttpResponseMessage[] responses, params HttpStatusCode[] expected)
    {
        foreach (var response in responses)
        {
            Assert.True(expected.Contains(response.StatusCode), $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        }
    }

    [Fact]
    public async Task Sixteen_orders_for_five_pieces_allocate_five()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);

            var responses = await StartLine.RunAsync(16, _ => world.Admin.ReserveAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 1))));

            await AssertStatusAsync(responses, HttpStatusCode.Created);
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
            Assert.Equal(5m, await world.InventoryAsync(db => db.ProductAllocations.Where(a => a.ProductId == product.Id).Select(a => a.Quantity).SingleAsync(Ct)));
            Assert.Equal(16, await world.InventoryAsync(db => db.OrderLines.CountAsync(l => l.ProductId == product.Id, Ct)));
        }
    }

    [Fact]
    public async Task Orders_and_sales_of_the_same_goods_share_them_without_overlap()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 6);
            var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 1));

            var sold = await StartLine.RunAsync(12, async i =>
            {
                if (i % 2 == 0)
                {
                    var outcome = await world.PostAsync(Sale(world, 1, false, product.Id));
                    Assert.True(outcome.Succeeded || outcome.Failure!.Code is PostingFailureCode.Allocated or PostingFailureCode.InsufficientStock, outcome.Failure?.Message);
                    return outcome.Succeeded ? 1m : 0m;
                }

                using var response = await world.Admin.ReserveAsync(form with { IdempotencyKey = StockOperationTestData.NewKey() });
                await AssertStatusAsync([response], HttpStatusCode.Created);
                return 0m;
            });

            // Everything there is went to a sale or to an order, nothing to both.
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
            Assert.Equal(6m, sold.Sum() + await world.InventoryAsync(db => db.ProductAllocations.Where(a => a.ProductId == product.Id).Select(a => a.Quantity).SingleAsync(Ct)));
        }
    }

    [Fact]
    public async Task Orders_and_the_approval_of_a_count_that_found_less_keep_the_invariants()
    {
        var world = await StockWorld.CreateAsync(factory, false, [.. Enumerable.Range(0, Rounds).Select(i => $"S-{i:00}")]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        for (var round = 0; round < Rounds; round++)
        {
            var bin = world.Bin($"S-{round:00}");
            var product = await world.GreaseAsync();
            await world.ReceiveAsync(product.Id, bin.Code, 10);
            var count = await world.Admin.StartedAsync(bin.Id);
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product.Id, 4));
            await world.Admin.SubmittedAsync(count.Header.Id);
            var stamp = (await world.Admin.ReviewAsync(count.Header.Id)).Stamp;

            var responses = await StartLine.RunAsync(5, i => i == 0
                ? world.Admin.ApproveCountAsync(count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), stamp, reason.Id))
                : world.Admin.ReserveAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 2))));

            await AssertStatusAsync(responses[..1], HttpStatusCode.OK);
            await AssertStatusAsync(responses[1..], HttpStatusCode.Created);
            Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
            Assert.Equal(4m, await world.QuantityAsync(product.Id, bin.Code));
        }
    }

    [Fact]
    public async Task Orders_naming_two_products_in_opposite_order_all_go_through()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        for (var round = 0; round < Rounds; round++)
        {
            var (a, b) = (await world.BearingAsync(), await world.BearingAsync());
            await world.ReceiveAsync(a.Id, "A-01", 5);
            await world.ReceiveAsync(b.Id, "A-01", 5);
            OperationLine[] lines = [new(a.Id, 2), new(b.Id, 2)];

            var responses = await StartLine.RunAsync(8, i =>
                world.Admin.ReserveAsync(OrderTestData.Order(world, customer.Id, i % 2 == 0 ? lines : [lines[1], lines[0]])));

            await AssertStatusAsync(responses, HttpStatusCode.Created);
            Assert.Equal([0m, 0m], await world.AssertAllocationsAsync(a.Id, b.Id));
        }
    }

    [Fact]
    public async Task Of_two_changes_to_the_version_both_read_one_is_written()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 500);
        for (var round = 0; round < Rounds; round++)
        {
            var order = await world.OrderedAsync((product.Id, 5));
            var (id, version) = (order.Header.Id, order.Header.Version);

            var responses = await StartLine.RunAsync(2, i => i == 0
                ? world.Admin.OrderActionAsync(id, "quantities", new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), version, [new OrderQuantity(product.Id, 3)]))
                : round % 2 == 0
                    ? world.Admin.OrderActionAsync(id, "quantities", new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), version, [new OrderQuantity(product.Id, 8)]))
                    : world.Admin.OrderActionAsync(id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), version)));

            // "Sipariş değişti", or "Bu sipariş kapandı" when the cancellation was through before the other one was read.
            await AssertStatusAsync(responses, HttpStatusCode.OK, HttpStatusCode.Conflict, HttpStatusCode.BadRequest);
            Assert.Single(responses, r => r.StatusCode == HttpStatusCode.OK);
            await world.AssertAllocationsAsync(product.Id);
        }
    }

    [Fact]
    public async Task One_form_sent_twice_at_once_is_one_order_and_one_change()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);
            var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
            var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 3));

            var opened = await StartLine.RunAsync(2, _ => world.Admin.ReserveAsync(form));
            await AssertStatusAsync(opened, HttpStatusCode.Created, HttpStatusCode.OK);
            Assert.Single(opened, r => r.StatusCode == HttpStatusCode.Created);
            Assert.Equal(1, await world.InventoryAsync(db => db.CustomerOrders.CountAsync(o => o.PartyId == customer.Id, Ct)));
            var header = (await StockOperationTestData.ReservationResultAsync(opened[0])).Order.Header;

            var more = new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), header.Version, [new OrderQuantity(product.Id, 4)]);
            var changed = await StartLine.RunAsync(2, _ => world.Admin.OrderActionAsync(header.Id, "quantities", more));
            await AssertStatusAsync(changed, HttpStatusCode.OK);
            Assert.Single(await world.EventsAsync(header.Id), e => e.Kind == OrderEventKind.QuantityChanged);
            Assert.Equal([1m], await world.AssertAllocationsAsync(product.Id));
        }
    }

    [Fact]
    public async Task An_order_changed_while_its_goods_are_sold_and_taken_back_keeps_the_invariants()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 10);
            var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 4)))).Order;
            var id = reservation.Header.Id;
            var order = (await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), reservation.Header.Version))).Order;

            var responses = await StartLine.RunAsync(4, async i => i switch
            {
                0 => await world.Admin.OrderActionAsync(id, "return", new ReturnOrderRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 2)])),
                1 => await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)])),
                2 => await world.Admin.OrderActionAsync(id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), order.Header.Version)),
                _ => await SaleAsync(world, product.Id),
            });

            // Whoever came late is told so; nothing is left half done.
            await AssertStatusAsync(responses, HttpStatusCode.OK, HttpStatusCode.BadRequest, HttpStatusCode.Conflict);
            await world.AssertAllocationsAsync(product.Id);
            var after = await world.Admin.ReservationAsync(id);
            Assert.True(after.Header.IsOpen || after.State() is { Held: 0m, Allocated: 0m }, "closed with goods held");
        }
    }

    /// <summary>
    /// Everything that changes an allocation, at random and at once, over orders that share their products (review T2-03 M5).
    /// Whatever is refused, the invariants hold after every round, and the history of each order adds up to what it has
    /// allocated now (review I1). The seed is in the message of a failure.
    /// </summary>
    [Fact]
    public async Task Mixed_operations_over_orders_that_share_products_keep_the_invariants_and_the_history()
    {
        const int MixedRounds = 5, Workers = 8, Steps = 8;
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var may = world.Actor with { MayOverrideAllocation = true };
        for (var round = 0; round < MixedRounds; round++)
        {
            Guid[] products = [(await world.BearingAsync()).Id, (await world.BearingAsync()).Id, (await world.BearingAsync()).Id];
            foreach (var product in products)
            {
                await world.ReceiveAsync(product, "A-01", 15);
                await world.ReceiveAsync(product, "A-02", 15);
            }

            // Two with goods in Ayrılanlar, two with an allocation alone.
            var ids = new List<Guid>();
            for (var i = 0; i < 4; i++)
            {
                OperationLine[] lines = [.. products.Select(p => new OperationLine(p, 4))];
                var opened = (await world.Admin.ReservedAsync(i < 2
                    ? StockOperationTestData.Reservation(world, customer.Id, lines) : OrderTestData.Order(world, customer.Id, [.. lines.Reverse()]))).Order;
                ids.Add(opened.Header.Id);
                if (i < 2)
                {
                    await world.Admin.ActedAsync(opened.Header.Id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), opened.Header.Version));
                }
            }

            var seed = Random.Shared.Next();
            await StartLine.RunAsync(Workers, async worker =>
            {
                var random = new Random(seed + worker);
                for (var step = 0; step < Steps; step++)
                {
                    await StepAsync(world, may, products, ids, random, $"round {round}, seed {seed}, worker {worker}, step {step}");
                }

                return 0;
            });

            await world.AssertAllocationsAsync(products);
            foreach (var id in ids)
            {
                var row = await world.OrderRowAsync(id);
                var events = await world.EventsAsync(id);
                foreach (var product in products)
                {
                    var line = await world.OrderLineAsync(id, product);
                    var told = events.Where(e => e.ProductId == product && e.Kind is OrderEventKind.Allocated or OrderEventKind.AllocationReleased or OrderEventKind.AllocationTrimmed)
                        .Sum(e => e.Quantity!.Value - e.PreviousQuantity!.Value);
                    Assert.True(told == line.AllocatedQuantity, $"seed {seed}: the history of {row.Code} says {told}, allocated is {line.AllocatedQuantity}");
                    Assert.True(row.ClosedAt is null || line.AllocatedQuantity == 0, $"seed {seed}: {row.Code} is closed with an allocation");
                }
            }
        }
    }

    /// <summary>One random operation; a refusal (400, 409) is an answer like any other, an error is not.</summary>
    private static async Task StepAsync(StockWorld world, PostingActor may, Guid[] products, List<Guid> ids, Random random, string at)
    {
        var (product, id) = (products[random.Next(products.Length)], ids[random.Next(ids.Count)]);
        string Key() => StockOperationTestData.NewKey();
        HttpResponseMessage? response = null;
        switch (random.Next(10))
        {
            case 0:
                await PostedOrShortAsync(Sale(world, 1, false, products));
                break;
            case 1:
                await PostedOrShortAsync(Sale(world, 2, true, product), may);
                break;
            case 2:
                await PostedOrShortAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product, 1, world.Bin("A-01").Id)], Reason: "Kırık"));
                break;
            case 3:
                await world.ReceiveAsync(product, "A-02", 1);
                break;
            case 4 or 5:
                var order = await world.Admin.ReservationAsync(id);
                var line = order.Lines.FirstOrDefault(l => l.ProductId == product);
                var wanted = random.Next(1, 9);
                var back = line is null ? 0m : Math.Min(line.Remaining, Math.Max(0m, line.Delivered + line.Remaining - wanted));
                response = await world.Admin.OrderActionAsync(id, "quantities", new ChangeOrderQuantitiesRequest(
                    Key(), order.Header.Version, [new OrderQuantity(product, wanted)], back > 0 ? [new ReturnLine(product, back)] : null));
                break;
            case 6:
                response = await world.Admin.OrderActionAsync(id, "allocate", new AllocateOrderRequest(Key(), (await world.Admin.ReservationAsync(id)).Header.Version));
                break;
            case 7:
                response = await world.Admin.OrderActionAsync(id, "deliver", new DeliverOrderRequest(Key(), [new DeliverLine(product, 1)]));
                break;
            case 8 when random.Next(6) == 0:
                response = await world.Admin.OrderActionAsync(id, "cancel", new CancelOrderRequest(Key(), (await world.Admin.ReservationAsync(id)).Header.Version));
                break;
            default:
                response = await world.Admin.OrderActionAsync(id, "return", new ReturnOrderRequest(Key(), [new ReturnLine(product, 1)]));
                if (response.IsSuccessStatusCode && random.Next(2) == 0)
                {
                    var undone = await world.ReverseAsync((await StockOperationTestData.ReservationResultAsync(response)).Operation!.MovementId, "Yanlış");
                    Assert.True(undone.Succeeded || undone.Failure!.Code is not PostingFailureCode.Invalid, $"{at}: {undone.Failure?.Message}");
                }

                break;
        }

        if (response is not null)
        {
            Assert.True((int)response.StatusCode < 500, $"{at}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
            response.Dispose();
        }

        async Task PostedOrShortAsync(PostingRequest request, PostingActor? actor = null)
        {
            var outcome = await world.PostAsync(request, actor);
            Assert.True(outcome.Succeeded || outcome.Failure!.Code is PostingFailureCode.Allocated or PostingFailureCode.InsufficientStock, $"{at}: {outcome.Failure?.Message}");
        }
    }

    private static async Task<HttpResponseMessage> SaleAsync(StockWorld world, Guid productId)
    {
        var outcome = await world.PostAsync(Sale(world, 3, false, productId));
        Assert.True(outcome.Succeeded || outcome.Failure!.Code is PostingFailureCode.Allocated or PostingFailureCode.InsufficientStock, outcome.Failure?.Message);
        return new HttpResponseMessage(HttpStatusCode.OK);
    }
}
