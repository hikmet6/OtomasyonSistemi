using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A shelf under count (issue 12): it cannot be made passive or deleted until the count ends; its code and note may
/// change. The bin reads say it is counted, so Raf Sorgula and the pickers can mark it.
/// </summary>
public sealed class BinCountLockTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_counted_shelf_is_not_made_passive_nor_deleted_but_its_code_and_note_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var bin = world.Bin("A-01");
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        using var passive = await InventoryTestData.PutBinAsync(world.Admin, bin.Id, "A-01", null, isActive: false);
        using var deleted = await world.Admin.DeleteAsync($"/api/bins/{bin.Id}", Ct);
        using var renamed = await InventoryTestData.PutBinAsync(world.Admin, bin.Id, "A-09", "not", isActive: true);

        Assert.Equal(("isActive", CountLockPolicy.DeactivateMessage), await StockOperationTestData.FieldErrorAsync(passive));
        Assert.Equal(("bin", CountLockPolicy.DeleteMessage), await StockOperationTestData.FieldErrorAsync(deleted));
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var info = (await renamed.Content.ReadFromJsonAsync<BinInfo>(Ct))!;
        Assert.Equal(("A-09", "not", true, true), (info.Code, info.Note, info.IsActive, info.CountLocked));
    }

    [Fact]
    public async Task The_bin_reads_say_whether_a_shelf_is_counted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var list = await InventoryTestData.ListAsync(world.Admin, world.Branch.Id);
        var resolved = await world.Admin.GetFromJsonAsync<BinInfo>($"/api/bins/resolve?label={Uri.EscapeDataString($"B:{world.Branch.Code}:A-01")}", Ct);

        // The bin also says that, as the setting ships, entries are locked too, so the hints need no count summary (m-1).
        Assert.Equal((true, true), (list.Single(b => b.Code == "A-01").CountLocked, list.Single(b => b.Code == "A-01").EntryLocked));
        Assert.Equal((false, false), (list.Single(b => b.Code == "A-02").CountLocked, list.Single(b => b.Code == "A-02").EntryLocked));
        Assert.Equal((true, true), (resolved!.CountLocked, resolved.EntryLocked));
    }
}
