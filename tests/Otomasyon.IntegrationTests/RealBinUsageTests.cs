using System.Net;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>The bin rules of issue 09 against real stock (issue 10): a stocked shelf stays active, a shelf with history stays.</summary>
public sealed class RealBinUsageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_stocked_shelf_cannot_be_made_inactive_until_it_is_empty()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);

        var stocked = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("A-01").Id, "A-01", null, isActive: false);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, world.Bin("A-01").Id)]));
        var emptied = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("A-01").Id, "A-01", null, isActive: false);

        Assert.Equal(HttpStatusCode.BadRequest, stocked.StatusCode);
        Assert.Contains(BinWriter.StockedMessage, await stocked.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.OK, emptied.StatusCode);
        stocked.Dispose();
        emptied.Dispose();
    }

    [Fact]
    public async Task A_shelf_with_history_cannot_be_deleted_and_an_unused_one_can()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, world.Bin("A-01").Id)]));

        using var used = await world.Admin.DeleteAsync($"/api/bins/{world.Bin("A-01").Id}", Ct);
        using var unused = await world.Admin.DeleteAsync($"/api/bins/{world.Bin("A-02").Id}", Ct);

        Assert.Equal(HttpStatusCode.BadRequest, used.StatusCode);
        Assert.Contains(BinWriter.HistoryMessage, await used.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NoContent, unused.StatusCode);
    }

    [Fact]
    public async Task An_inactive_shelf_still_lets_its_leftover_out_but_takes_nothing_in()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        await world.SetInactiveByHandAsync("A-01");

        var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        var entry = await world.PostAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]));

        Assert.True(sale.Succeeded, sale.Failure?.Message);
        Assert.Equal(StockPosting.InactiveTargetMessage, entry.Failure!.Message);
    }
}
