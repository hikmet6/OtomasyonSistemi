using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock search reads (issue 10 → 08): Satılabilir is shelves plus Gelenler, the areas apart, split by condition in
/// priority order, only at the locations the caller may see, and nothing without the permission or without a caller.
/// </summary>
public sealed class StockAvailabilityTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private Task<IReadOnlyDictionary<Guid, ProductStockLevels>> AsAsync(Guid userId, params Guid[] productIds) =>
        AsUser.RunAsync(factory, userId, services => services.GetRequiredService<IStockAvailability>().GetAsync(productIds, TestContext.Current.CancellationToken));

    [Fact]
    public async Task Available_is_shelves_and_Gelenler_and_the_areas_stand_apart()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 8);
        await world.ReceiveAsync(product.Id, BinAreas.IncomingCode, 3, condition: world.Open);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
        [
            new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id),
                To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: new DocumentRef(DocumentKind.Reservation, Guid.NewGuid()))),
        ]));
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));

        var levels = await AsAsync(world.AdminId, product.Id);

        var branch = Assert.Single(levels[product.Id].Branches);
        Assert.Equal(
            (world.Branch.Id, 8m, 3m, 2m, 0m, 0m, 1m),
            (branch.BranchId, branch.Available, branch.Incoming, branch.Reserved, branch.Outgoing, branch.InTransit, branch.Damaged));
        Assert.Equal([("Açık", 3m), ("Kutulu", 5m)], branch.AvailableByCondition.Select(c => (c.Name, c.Quantity)));
    }

    [Fact]
    public async Task What_orders_allocate_is_taken_off_and_a_fully_allocated_product_is_not_in_stock()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var part = await world.BearingAsync();
        var full = await world.BearingAsync();
        await world.ReceiveAsync(part.Id, "A-01", 5);
        await world.ReceiveAsync(part.Id, BinAreas.IncomingCode, 3, condition: world.Open);
        await world.ReceiveAsync(full.Id, "A-01", 2);
        await world.WriteOrderAsync(OrderPriority.Normal, null, (part.Id, 9, 6), (full.Id, 2, 2));

        var levels = await AsAsync(world.AdminId, part.Id, full.Id);
        var stocked = await AsUser.RunAsync(factory, world.AdminId, services =>
            services.GetRequiredService<IStockAvailability>().GetStockedAsync(world.Branch.Id, TestContext.Current.CancellationToken));

        var branch = Assert.Single(levels[part.Id].Branches);
        Assert.Equal((2m, 6m, 3m), (branch.Available, branch.Allocated, branch.Incoming));
        Assert.Equal([("Açık", 3m), ("Kutulu", 5m)], branch.AvailableByCondition.Select(c => (c.Name, c.Quantity)));
        Assert.Equal(branch.Available + branch.Allocated, branch.AvailableByCondition.Sum(c => c.Quantity));
        var held = Assert.Single(levels[full.Id].Branches);
        Assert.Equal((0m, 2m), (held.Available, held.Allocated));
        Assert.Contains(part.Id, stocked.Here);
        Assert.DoesNotContain(full.Id, stocked.Here);
        Assert.DoesNotContain(full.Id, stocked.Anywhere);
    }

    [Fact]
    public async Task Only_the_locations_the_caller_may_see_and_nothing_without_the_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        await other.ReceiveAsync(product.Id, "B-01", 4);
        var (viewer, viewerClient) = await InventoryTestData.UserAsync(factory, world.Admin, "durum.goren", [InventoryPermissions.StockView],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        var (blind, blindClient) = await InventoryTestData.UserAsync(factory, world.Admin, "durum.izinsiz", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.Operate));
        viewerClient.Dispose();
        blindClient.Dispose();

        var seen = await AsAsync(viewer.Id, product.Id);
        var all = await AsAsync(world.AdminId, product.Id);
        var none = await AsAsync(blind.Id, product.Id);

        Assert.Equal([world.Branch.Id], seen[product.Id].Branches.Select(b => b.BranchId));
        Assert.Equal(2, all[product.Id].Branches.Count);
        Assert.Empty(none);
    }

    [Fact]
    public async Task Without_a_caller_or_without_stock_the_answer_is_empty()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var sold = await world.BearingAsync();
        var untouched = await world.BearingAsync();
        await world.ReceiveAsync(sold.Id, "A-01", 2);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(sold.Id, 2, world.Bin("A-01").Id)]));

        IReadOnlyDictionary<Guid, ProductStockLevels> background;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            background = await scope.ServiceProvider.GetRequiredService<IStockAvailability>().GetAsync([sold.Id], TestContext.Current.CancellationToken);
        }

        Assert.Empty(background);
        Assert.Empty(await AsAsync(world.AdminId, sold.Id, untouched.Id));
    }

    [Fact]
    public async Task The_products_in_stock_are_named_per_location_the_caller_may_see_without_asking_for_them()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var here = await world.BearingAsync();
        var incoming = await world.BearingAsync();
        var elsewhere = await world.BearingAsync();
        var damaged = await world.BearingAsync();
        await world.ReceiveAsync(here.Id, "A-01", 2);
        await world.ReceiveAsync(incoming.Id, BinAreas.IncomingCode, 1);
        await other.ReceiveAsync(elsewhere.Id, "B-01", 4);
        await world.ReceiveAsync(damaged.Id, "A-01", 1);
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(damaged.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var (viewer, viewerClient) = await InventoryTestData.UserAsync(factory, world.Admin, "durum.stoklu", [InventoryPermissions.StockView],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        viewerClient.Dispose();

        Task<StockedProducts> StockedAsync(Guid userId, Guid? branchId) =>
            AsUser.RunAsync(factory, userId, services => services.GetRequiredService<IStockAvailability>().GetStockedAsync(branchId, TestContext.Current.CancellationToken));

        var admin = await StockedAsync(world.AdminId, world.Branch.Id);
        var seen = await StockedAsync(viewer.Id, null);

        Assert.Superset(new HashSet<Guid> { here.Id, incoming.Id }, admin.Here.ToHashSet());
        Assert.DoesNotContain(elsewhere.Id, admin.Here);
        Assert.Contains(elsewhere.Id, admin.Anywhere);
        Assert.DoesNotContain(damaged.Id, admin.Anywhere);
        Assert.Empty(seen.Here);
        Assert.DoesNotContain(elsewhere.Id, seen.Anywhere);
        Assert.Contains(here.Id, seen.Anywhere);
    }
}
