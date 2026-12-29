using System.Net.Http.Json;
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

    [Fact]
    public async Task With_the_entry_lock_off_goods_come_into_Gelenler_while_it_is_counted_and_none_go_out()
    {
        // T2-10, K3: the setting is one for every place that is counted.
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveIntoIncomingAsync(product.Id, 5);
        await world.Admin.StartedAsync(world.Incoming());

        await world.ReceiveIntoIncomingAsync(product.Id, 1);
        var exit = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Incoming())]));

        Assert.Equal("Gelenler sayımda; sayım bitene kadar Gelenler'den mal çıkamaz.", exit.Failure!.Message);
        Assert.Equal(6m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task With_the_entry_lock_off_a_counted_shelf_says_only_its_exits_are_locked()
    {
        // Re-review 12, m-1: the hints read the setting from the bin itself, so a role without Counts.View sees it right.
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var list = await InventoryTestData.ListAsync(world.Admin, world.Branch.Id);
        var resolved = await world.Admin.GetFromJsonAsync<BinInfo>(
            $"/api/bins/resolve?label={Uri.EscapeDataString($"B:{world.Branch.Code}:A-01")}", TestContext.Current.CancellationToken);

        Assert.Equal((true, false), (list.Single(b => b.Code == "A-01").CountLocked, list.Single(b => b.Code == "A-01").EntryLocked));
        Assert.Equal((true, false), (resolved!.CountLocked, resolved.EntryLocked));
    }
}
