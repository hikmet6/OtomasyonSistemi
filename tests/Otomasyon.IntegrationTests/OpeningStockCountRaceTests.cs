using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The opening stock import against a count started between the dry run and the posting (review 14, M-8), with the
/// count lock as it ships (entries locked): the posting's re-check refuses the part and the report names the row's shelf.
/// </summary>
public sealed class OpeningStockCountRaceTests(LockedPostingProbeApiFactory factory) : IClassFixture<LockedPostingProbeApiFactory>
{
    private static readonly string[] Headers = ["Marka", "Kategori", "Tam kod", "Miktar", "Birim", "Raf kodu", "Lokasyon kodu"];

    [Fact]
    public async Task A_count_started_before_the_posting_refuses_the_part_on_its_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var file = ExcelTestData.Xlsx(
            Headers,
            [world.Brand.Name, world.Bearings.CodePrefix, "8811", "3", world.Piece.Name, "AA01", world.Branch.Code],
            [world.Brand.Name, world.Bearings.CodePrefix, "8812", "1", world.Piece.Name, "AA01", world.Branch.Code]);

        factory.Probe.Next(_ => world.SetCountLockAsync("AA01", Guid.NewGuid()));
        var report = await world.Admin.ImportAsync("acilis-stogu", file);

        Assert.Equal(0, report.Written);
        Assert.StartsWith("Hiçbir satır yazılmadı", report.Stopped, StringComparison.Ordinal);
        Assert.Contains(report.Issues, i => (i.Row, i.Column, i.Message) == (2, "Raf kodu", CountLockPolicy.EntryMessage));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Assert.False(await db.StockQuants.AnyAsync(q => q.BranchId == world.Branch.Id, TestContext.Current.CancellationToken));
    }
}
