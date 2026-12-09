using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The other value of the S1 setting (issue 12): with <c>Inventory:CountLock:BlocksEntry = false</c> goods may come into a
/// counted shelf; they still may not go out of it.
/// </summary>
public sealed class CountLockSettingTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    [Fact]
    public async Task With_the_entry_lock_off_goods_come_into_a_counted_shelf_and_none_go_out()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var entry = await world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));
        var exit = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));

        Assert.True(entry.Succeeded, entry.Failure?.Message);
        Assert.Equal(CountLockPolicy.ExitMessage, exit.Failure!.Message);
        Assert.Equal(6m, await world.QuantityAsync(product.Id, "A-01"));
    }
}
