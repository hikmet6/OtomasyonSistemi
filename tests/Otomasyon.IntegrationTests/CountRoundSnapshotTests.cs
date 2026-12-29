using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A full count that goes on while its Excel file is read (T2-10): the file shows it as it stood at the first query, as the other
/// lists of <see cref="InventoryExportSnapshotTests"/>.
/// </summary>
public sealed class CountRoundSnapshotTests(InventorySqlApiFactory factory) : IClassFixture<InventorySqlApiFactory>
{
    [Fact]
    public async Task Its_Excel_file_is_read_in_one_snapshot()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var round = (await world.RoundStartedAsync()).Header.Id;
        async Task<IEnumerable<object?>> StatesAsync() => await AsUser.RunAsync(factory, world.AdminId, async services =>
        {
            var source = services.GetServices<IExportSource>().Single(x => x.Key == "tam-sayim");
            var context = new ExportContext(services.GetRequiredService<IImportPermissions>(), new Dictionary<string, string> { ["roundId"] = round.ToString() });
            return (await source.ReadPageAsync(context, 0, 200, TestContext.Current.CancellationToken)).Select(r => r[4]);
        });
        string[] before = ["Sayılmadı", "Sayılmadı", "Sayılmadı"];
        Assert.Equal(before, await StatesAsync());

        // Counted between the query that finds the full count and the one that reads its places.
        factory.Sql.BeforeSecond(() => world.Admin.FinishedAsync(world.Bin("A-01").Id), "[CountRounds]");
        Assert.Equal(before, await StatesAsync());

        Assert.True(factory.Sql.Ran);
        Assert.Equal(["Sayıldı", "Sayılmadı", "Sayılmadı"], await StatesAsync());
    }
}
