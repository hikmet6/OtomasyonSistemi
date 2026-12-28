using System.Globalization;
using System.Net;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.ReportExportTests;

namespace Otomasyon.IntegrationTests;

/// <summary>Min Altı / Maks Üstü (T2-07, K9, K10): the same Eldeki as the suggestion, held against both levels.</summary>
public sealed class MinMaxReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    /// <summary>A card with a min of 10 and a max of 20 at the location, and this much of it there.</summary>
    private static async Task<Guid> HeldAsync(StockWorld world, string shelf, decimal quantity, decimal? min = 10, decimal? max = 20)
    {
        var product = (await world.LeveledAsync(world.Branch.Id, min, max)).Id;
        if (quantity > 0)
        {
            await world.ReceiveAsync(product, shelf, quantity);
        }

        return product;
    }

    /// <summary>Example D.</summary>
    [Fact]
    public async Task Below_min_and_above_max_by_what_the_location_has()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, store) = (route.Source, route.Target);
        var few = await HeldAsync(store, "B-01", 8);
        var many = await HeldAsync(store, "B-01", 26);
        await HeldAsync(store, "B-01", 10);
        await HeldAsync(store, "B-01", 20);
        await HeldAsync(store, "B-01", 0, min: null);

        // 2 on the shelf, 5 asked for and 1 on the way: short by 2, and what is on the way is not at the sender.
        var coming = await HeldAsync(store, "B-01", 2);
        await depot.ReceiveAsync(coming, "A-01", 9);
        var sent = route.For(await route.OpenedAsync(new TransferProduct(coming, 1)));
        await sent.PickedAsync(coming, 1);
        await depot.Admin.DispatchedAsync(sent.Document.Id);
        await route.OpenedAsync(new TransferProduct(coming, 5));

        var below = await depot.Admin.MinMaxAsync($"branchId={store.Branch.Id}&kind=below");
        Assert.Equal((2, 2, 1), (below.Total, below.Below, below.Above));
        Assert.Equal(new[] { few, coming }, below.Items.Select(r => r.ProductId)); // by internal code: in the order they were opened
        Assert.Equal((8m, 0m, 0m, 8m, 10m, 20m, 2m), Numbers(below.Items[0]));
        Assert.Equal((2m, 1m, 5m, 8m, 10m, 20m, 2m), Numbers(below.Items[1]));
        Assert.Equal((store.Branch.Code, store.Brand.Name, store.Piece.Name, true),
            (below.Items[0].BranchCode, below.Items[0].BrandName, below.Items[0].BaseUnitName, below.Items[0].IsActive));

        var above = await depot.Admin.MinMaxAsync($"branchId={store.Branch.Id}&kind=above");
        Assert.Equal((1, 2, 1), (above.Total, above.Below, above.Above));
        Assert.Equal((many, (26m, 0m, 0m, 26m, 10m, 20m, 6m)), (Assert.Single(above.Items).ProductId, Numbers(above.Items[0])));

        static (decimal, decimal, decimal, decimal, decimal?, decimal?, decimal) Numbers(MinMaxRow row) =>
            (row.Available, row.OnTheWay, row.Requested, row.OnHand, row.Min, row.Max, row.Difference);
    }

    [Fact]
    public async Task Passive_cards_only_show_above_max()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var level = new LocationLevel(world.Branch.Id, 10, 20);
        var few = await HeldAsync(world, "A-01", 3);
        var many = await HeldAsync(world, "A-01", 33);
        await world.SavedAgainAsync(few, false, level);
        await world.SavedAgainAsync(many, false, level);

        var below = await world.Admin.MinMaxAsync($"branchId={world.Branch.Id}");
        Assert.Equal((0, 0, 1), (below.Total, below.Below, below.Above));
        Assert.Equal((many, false, 13m), Assert.Single((await world.Admin.MinMaxAsync($"branchId={world.Branch.Id}&kind=above")).Items) is { } row
            ? (row.ProductId, row.IsActive, row.Difference) : default);
    }

    [Fact]
    public async Task The_report_is_read_by_location_code_and_page()
    {
        var first = await StockWorld.CreateAsync(factory, true, "A-01");
        var second = await StockWorld.CreateAsync(factory, first.Admin, true, "B-01");
        var designation = "UCP " + Guid.NewGuid().ToString("N")[..6];
        var card = await first.LeveledAsync(first.Branch.Id, 5, null, designation: designation);
        await first.SavedAgainAsync(card.Id, true, new(first.Branch.Id, 5, null), new(second.Branch.Id, 7, null));
        for (var i = 0; i < 3; i++)
        {
            await HeldAsync(first, "A-01", i);
        }

        // Every location the caller sees, by its code; the counts are those of the search.
        var found = await first.Admin.MinMaxAsync("q=" + Uri.EscapeDataString(designation.ToLowerInvariant()));
        Assert.Equal(new[] { first.Branch.Code, second.Branch.Code }.Order(StringComparer.Ordinal), found.Items.Select(r => r.BranchCode));
        Assert.Equal((2, 2, 0), (found.Total, found.Below, found.Above));

        var all = await first.Admin.MinMaxAsync($"branchId={first.Branch.Id}");
        var page = await first.Admin.MinMaxAsync($"branchId={first.Branch.Id}&skip=1&take=2");
        Assert.Equal((4, 4), (all.Items.Count, page.Total));
        Assert.Equal(all.Items.Skip(1).Take(2), page.Items);
        Assert.Equal(all.Items.Select(r => r.InternalCode).Order(StringComparer.Ordinal), all.Items.Select(r => r.InternalCode));
    }

    /// <summary>One card at two locations: each row has the stock, the coming goods and the levels of its own location.</summary>
    [Fact]
    public async Task Every_row_is_of_its_own_location()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, store) = (route.Source, route.Target);
        var card = await depot.LeveledAsync(depot.Branch.Id, 50, null);
        await depot.SavedAgainAsync(card.Id, true, new(depot.Branch.Id, 50, null), new(store.Branch.Id, 9, null));
        await depot.ReceiveAsync(card.Id, "A-01", 40);
        await store.ReceiveAsync(card.Id, "B-01", 3);
        await route.OpenedAsync(new TransferProduct(card.Id, 2));

        var rows = (await depot.Admin.MinMaxAsync("q=" + card.InternalCode)).Items;
        Assert.Equal(2, rows.Count);
        Assert.Equal((40m, 0m, 40m, 50m, 10m), Of(depot));
        Assert.Equal((3m, 2m, 5m, 9m, 4m), Of(store));

        (decimal, decimal, decimal, decimal?, decimal) Of(StockWorld world)
        {
            var row = rows.Single(r => r.BranchId == world.Branch.Id);
            return (row.Available, row.Requested, row.OnHand, row.Min, row.Difference);
        }
    }

    /// <summary>K10: the file holds every row of the chosen kind under the screen's filters, for the holder of the stock files' permission.</summary>
    [Fact]
    public async Task The_file_has_the_screens_rows()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        foreach (var quantity in new[] { 3, 8, 26 })
        {
            await HeldAsync(world, "A-01", quantity);
        }

        var passive = await HeldAsync(world, "A-01", 40);
        await world.SavedAgainAsync(passive, false, new LocationLevel(world.Branch.Id, 10, 20));
        foreach (var kind in new[] { "below", "above" })
        {
            var filter = $"branchId={world.Branch.Id}&kind={kind}";
            var shown = await world.Admin.MinMaxAsync(filter);
            var (file, name) = await FileAsync(world.Admin, "min-alti-maks-ustu", filter);

            Assert.StartsWith("Min Altı - Maks Üstü ", name, StringComparison.Ordinal);
            Assert.Equal(
                ["Lokasyon", "İç kod", "Marka", "Tam kod", "Satılabilir", "Yolda", "İstenen", "Eldeki", "Min", "Maks", "Fark", "Birim", "Aktif"], file[0]);
            Assert.Equal(2, shown.Items.Count);
            Assert.Equal(shown.Items.Select(r => r.InternalCode), Column(file, "İç kod"));
            Assert.Equal(shown.Items.Select(r => r.Designation), Column(file, "Tam kod"));
            Assert.Equal(shown.Items.Select(r => Text(r.OnHand)), Column(file, "Eldeki"));
            Assert.Equal(shown.Items.Select(r => Text(r.Difference)), Column(file, "Fark"));
            Assert.Equal(shown.Items.Select(r => r.IsActive ? "Evet" : "Hayır"), Column(file, "Aktif"));
        }

        var narrow = (await world.Admin.MinMaxAsync($"branchId={world.Branch.Id}")).Items[1];
        Assert.Equal([narrow.InternalCode], Column((await FileAsync(world.Admin, "min-alti-maks-ustu", $"branchId={world.Branch.Id}&q={narrow.InternalCode}")).Rows, "İç kod"));

        using var viewer = await world.OperatorAsync([InventoryPermissions.StockView]);
        using var elsewhere = await world.OperatorAsync([InventoryPermissions.StockView, InventoryPermissions.StockExport]);
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "B-01");
        Assert.Equal(HttpStatusCode.Forbidden, (await viewer.RefusedAsync("/excel/exports/min-alti-maks-ustu")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await elsewhere.RefusedAsync($"/excel/exports/min-alti-maks-ustu?branchId={other.Branch.Id}")).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await elsewhere.RefusedAsync("/excel/exports/min-alti-maks-ustu?kind=yarim")).Status);

        static string Text(decimal value) => value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    [Theory]
    [InlineData("kind=yarim", "kind")]
    [InlineData("q=a", "q")]
    [InlineData("skip=-1", "skip")]
    [InlineData("take=0", "take")]
    [InlineData("take=201", "take")]
    public async Task A_wrong_filter_is_refused_at_its_field(string query, string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var refused = await admin.RefusedAsync("/replenishment/levels?" + query);
        Assert.Equal((HttpStatusCode.BadRequest, field), (refused.Status, refused.Field));
    }
}
