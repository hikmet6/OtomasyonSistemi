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
}
