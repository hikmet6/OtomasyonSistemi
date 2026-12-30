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

    private static async Task<Guid> FinishedAsync(StockWorld world, Guid bin, Guid product, Func<decimal, Task<PostedMovement>> receive)
    {
        await receive(10);
        var id = (await world.Admin.StartedAsync(bin)).Header.Id;
        await receive(1);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 4));
        await world.Admin.SubmittedAsync(id);
        return id;
    }

    private static async Task ReturnedAsync(StockWorld world, Guid id)
    {
        using var returned = await world.Admin.ReturnCountAsync(id, "tekrar say");
        Assert.True(returned.IsSuccessStatusCode, await returned.Content.ReadAsStringAsync(TestContext.Current.CancellationToken));
    }

    /// <summary>T2-10: an area sent back is counted from the start, so goods that came before that were there to be counted.</summary>
    [Fact]
    public async Task The_review_of_an_area_sent_back_names_only_what_came_during_its_last_counting()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.GreaseAsync()).Id;
        var id = await FinishedAsync(world, world.Incoming(), product, quantity => world.ReceiveIntoIncomingAsync(product, quantity));
        Assert.Equal([1m], await EntriesAsync(world, id));

        // While it waits it is open: one entry stands, one is undone.
        await world.ReceiveIntoIncomingAsync(product, 2);
        var wrong = await world.ReceiveIntoIncomingAsync(product, 3);
        Assert.True((await world.ReverseAsync(wrong.MovementId, "yanlış giriş")).Succeeded);
        await ReturnedAsync(world, id);
        Assert.Null((await world.Admin.CountAsync(id)).Header.ReviewedAt);

        // During the counting nothing leaves, so an entry cannot be undone before the finish.
        var during = await world.ReceiveIntoIncomingAsync(product, 5);
        Assert.False((await world.ReverseAsync(during.MovementId, "yanlış giriş")).Succeeded);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 4));
        await world.Admin.SubmittedAsync(id);
        await world.ReceiveIntoIncomingAsync(product, 6);

        Assert.Equal([5m], await EntriesAsync(world, id));
        Assert.Null((await world.Admin.CountAsync(id)).Header.ReviewedAt);

        // Sent back once more, the last time counts.
        await ReturnedAsync(world, id);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 4));
        await world.Admin.SubmittedAsync(id);
        Assert.Empty(await EntriesAsync(world, id));
    }

    /// <summary>A shelf keeps its lines when it is sent back, so what came since the start may not be among them.</summary>
    [Fact]
    public async Task The_review_of_a_shelf_sent_back_names_all_that_came_since_its_start()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.GreaseAsync()).Id;
        var id = await FinishedAsync(world, world.Bin("A-01").Id, product, quantity => world.ReceiveAsync(product, "A-01", quantity));
        await world.ReceiveAsync(product, "A-01", 2);
        await ReturnedAsync(world, id);
        await world.ReceiveAsync(product, "A-01", 5);
        await world.Admin.SubmittedAsync(id);

        Assert.Equal([1m, 2m, 5m], await EntriesAsync(world, id));
    }

    private static async Task<IEnumerable<decimal>> EntriesAsync(StockWorld world, Guid id) =>
        (await world.Admin.ReviewAsync(id)).EntriesSinceStart.Select(e => e.Quantity);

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
