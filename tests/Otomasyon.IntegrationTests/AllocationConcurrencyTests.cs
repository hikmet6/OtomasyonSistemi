using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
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
}
