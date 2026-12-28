using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.ReportExportTests;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods that move while the stock and the open transfers are being read (review of T2-07, E-1): they are in one place or the
/// other, never in both and never in neither.
/// </summary>
public sealed class ReplenishmentSnapshotTests(InventorySqlApiFactory factory) : IClassFixture<InventorySqlApiFactory>
{
    /// <summary>4 on the store's shelf and 20 on the way, against a min of 20.</summary>
    private async Task<(TransferRoute Route, Guid Product)> OnTheWayAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 20, 30)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 100);
        await route.Target.ReceiveAsync(product, "B-01", 4);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 20)));
        await route.PickedAsync(product, 20);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        return (route, product);
    }

    [Fact]
    public async Task Goods_taken_over_between_the_reads_are_still_coming()
    {
        var (route, product) = await OnTheWayAsync();
        Assert.Null(await route.SuggestionAsync(product));

        factory.Sql.BeforeSecond(() => route.Source.Admin.TakenOverAsync(route.Document.Id), "[StockQuants]");
        Assert.Null(await route.SuggestionAsync(product));
        Assert.True(factory.Sql.Ran);
        Assert.Null(await route.SuggestionAsync(product)); // 24 on the store's own floor now
    }

    [Fact]
    public async Task Goods_picked_between_the_reads_are_not_free()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 40, 60)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 30);
        var other = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01");
        var elsewhere = route with { Target = other };
        elsewhere = elsewhere.For(await elsewhere.OpenedAsync(new TransferProduct(product, 20)));
        Assert.Equal((10m, 10m), Numbers(await route.SuggestionAsync(product)));

        factory.Sql.BeforeSecond(() => elsewhere.PickedAsync(product, 20), "[Transfers]");
        Assert.Equal((10m, 10m), Numbers(await route.SuggestionAsync(product)));
        Assert.True(factory.Sql.Ran);
        Assert.Equal((10m, 10m), Numbers(await route.SuggestionAsync(product)));

        static (decimal Free, decimal Suggested) Numbers(ReplenishmentItem? row) => (row!.Free, row.Suggested);
    }

    /// <summary>The report and its file read what the suggestion reads.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_report_and_its_file_do_not_miss_them_either(bool file)
    {
        var (route, product) = await OnTheWayAsync();
        await route.Source.SavedAgainAsync(product, true, new LocationLevel(route.Target.Branch.Id, 30, null));
        var filter = $"branchId={route.Target.Branch.Id}";

        factory.Sql.BeforeSecond(() => route.Source.Admin.TakenOverAsync(route.Document.Id), "[StockQuants]");
        if (file)
        {
            var (rows, _) = await FileAsync(route.Source.Admin, "min-alti-maks-ustu", filter);
            Assert.Equal(("4", "20", "24"), (Column(rows, "Satılabilir").Single(), Column(rows, "Yolda").Single(), Column(rows, "Eldeki").Single()));
        }
        else
        {
            var row = Assert.Single((await route.Source.Admin.MinMaxAsync(filter)).Items);
            Assert.Equal((4m, 20m, 24m), (row.Available, row.OnTheWay, row.OnHand));
        }

        Assert.True(factory.Sql.Ran);
    }
}
