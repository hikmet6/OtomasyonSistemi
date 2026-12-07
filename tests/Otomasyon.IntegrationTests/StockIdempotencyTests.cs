using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>The form's one-time key (issue 10): a repeated submit gets the first result, never a second movement.</summary>
public sealed class StockIdempotencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static PostingRequest Entry(StockWorld world, Guid productId, decimal quantity, string key) =>
        new(MovementKind.Receipt, [new PostingLine(productId, quantity, To: new StockTarget(world.Bin("A-01").Id), Batch: new NewBatch(new DateOnly(2026, 6, 1)))], key);

    [Fact]
    public async Task The_same_key_and_body_returns_the_first_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var key = Guid.NewGuid().ToString("N");

        var first = await world.PostedAsync(Entry(world, product.Id, 3, key));
        var again = await world.PostedAsync(Entry(world, product.Id, 3, key));

        Assert.False(first.AlreadyPosted);
        Assert.True(again.AlreadyPosted);
        Assert.Equal(first.MovementId, again.MovementId);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task The_same_key_with_another_body_is_a_conflict()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var key = Guid.NewGuid().ToString("N");

        await world.PostedAsync(Entry(world, product.Id, 3, key));
        var other = await world.PostAsync(Entry(world, product.Id, 4, key));

        Assert.Equal((PostingFailureCode.Conflict, "idempotencyKey"), (other.Failure!.Code, other.Failure.Field));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task Sixteen_submits_of_one_key_at_once_write_one_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var key = Guid.NewGuid().ToString("N");
        var movements = await world.MovementCountAsync();

        var outcomes = await StartLine.RunAsync(16, _ => world.PostAsync(Entry(world, product.Id, 2, key)));

        Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
        Assert.Single(outcomes.Select(o => o.Posted!.MovementId).Distinct());
        Assert.Single(outcomes, o => !o.Posted!.AlreadyPosted);
        Assert.Equal(movements + 1, await world.MovementCountAsync());
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task Concurrent_submits_of_one_key_that_drain_the_shelf_all_get_the_first_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < 10; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);
            var request = new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 5, world.Bin("A-01").Id)], Guid.NewGuid().ToString("N"));

            var outcomes = await StartLine.RunAsync(round % 2 == 0 ? 2 : 8, _ => world.PostAsync(request));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, $"round {round}: {o.Failure}"));
            Assert.Single(outcomes.Select(o => o.Posted!.MovementId).Distinct());
            Assert.Single(outcomes, o => !o.Posted!.AlreadyPosted);
            Assert.Equal(0m, await world.QuantityAsync(product.Id, "A-01"));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task A_replay_answers_only_those_who_may_post_at_that_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var key = Guid.NewGuid().ToString("N");
        var (viewer, viewerClient) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.tekrar.goren", [],
            new Otomasyon.Modules.Identity.Contracts.UserBranchAccessEntry(world.Branch.Id, Otomasyon.Modules.Identity.Contracts.BranchAccessLevel.View));
        viewerClient.Dispose();

        await world.PostedAsync(Entry(world, product.Id, 3, key));
        var replay = await world.PostAsync(Entry(world, product.Id, 3, key), new PostingActor(viewer.Id));

        Assert.Equal((PostingFailureCode.Forbidden, StockPosting.NoAccessMessage), (replay.Failure!.Code, replay.Failure.Message));
        Assert.Null(replay.Posted);
    }

    [Fact]
    public async Task A_replay_maps_every_line_to_its_request_line_as_the_first_answer_did()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new Otomasyon.Modules.Catalog.Contracts.ProductUnit(box.Id, 12)]);
        await world.ReceiveAsync(product.Id, "A-01", 1, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(product.Id, "A-02", 2, new DateOnly(2026, 2, 1));
        await world.ReceiveAsync(product.Id, "A-03", 14, new DateOnly(2026, 3, 1));
        var request = new PostingRequest(
            MovementKind.Sale,
            [
                StockWorld.Out(product.Id, 1, world.Bin("A-01").Id),
                StockWorld.Out(product.Id, 3, branchId: world.Branch.Id),
                new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-03").Id), UnitId: box.Id),
            ],
            Guid.NewGuid().ToString("N"));

        var first = await world.PostedAsync(request);
        var again = await world.PostedAsync(request);

        Assert.Equal([0, 1, 1, 2], first.Lines.Select(l => l.RequestLineIndex));
        Assert.True(again.AlreadyPosted);
        Assert.Equal(first.Lines, again.Lines);
    }
}
