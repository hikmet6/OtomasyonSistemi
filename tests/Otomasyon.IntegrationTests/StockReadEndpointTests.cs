using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>The stock read endpoints (issue 10): a bin's contents page by page, and a product's stock at the locations the caller sees.</summary>
public sealed class StockReadEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_bin_lists_its_balances_by_code_and_date_page_by_page()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var first = await world.BearingAsync();
        var second = await world.BearingAsync();
        await world.ReceiveAsync(first.Id, "A-01", 2, new DateOnly(2026, 3, 1));
        await world.ReceiveAsync(first.Id, "A-01", 1, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(second.Id, "A-01", 4, new DateOnly(2026, 2, 1));
        var expected = new[] { (first, new DateOnly(2026, 1, 1)), (first, new DateOnly(2026, 3, 1)), (second, new DateOnly(2026, 2, 1)) }
            .OrderBy(x => x.Item1.InternalCode, StringComparer.Ordinal).ThenBy(x => x.Item2)
            .Select(x => (x.Item1.Id, x.Item2)).ToList();

        var whole = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Bin("A-01").Id}/contents", Ct);
        var page = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Bin("A-01").Id}/contents?skip=1&take=1", Ct);

        Assert.Equal((world.Bin("A-01").Id, 3), (whole!.Bin.Id, whole.Total));
        Assert.Equal(expected, whole.Rows.Select(r => (r.ProductId, r.ReceiptDate)));
        Assert.Equal(first.InternalCode, whole.Rows.First(r => r.ProductId == first.Id).InternalCode);
        Assert.Equal(3, page!.Total);
        Assert.Equal([expected[1]], page.Rows.Select(r => (r.ProductId, r.ReceiptDate)));
    }

    /// <summary>A lot number is a batch the picker has to name; goods without one say so with nothing (T2-04, P-4).</summary>
    [Fact]
    public async Task A_bin_names_the_lot_of_goods_that_have_one()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2, new DateOnly(2026, 1, 1), lot: "L-42");
        await world.ReceiveAsync(product.Id, "A-01", 1, new DateOnly(2026, 3, 1));

        var bin = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Bin("A-01").Id}/contents", Ct);

        Assert.Equal(["L-42", null], bin!.Rows.Select(r => r.LotNo));
    }

    [Fact]
    public async Task An_area_opens_like_a_bin_with_its_documents()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var reservation = new DocumentRef(DocumentKind.Reservation, Guid.NewGuid());
        await world.ReceiveAsync(product.Id, "A-01", 3);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: reservation))]));

        var contents = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Area(BinKind.Reserved).Id}/contents", Ct);

        var row = Assert.Single(contents!.Rows);
        Assert.Equal((2m, reservation), (row.Quantity, row.Document));
    }

    [Fact]
    public async Task A_shelf_tells_what_the_location_has_allocated_and_Ayrilanlar_the_code_of_the_order()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "A-01", 9);
        var orderId = await world.WriteOrderAsync(product.Id, 5, 3);
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
        [
            new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id),
                To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: new DocumentRef(DocumentKind.CustomerOrder, orderId))),
        ]));
        var code = (await world.OrderRowAsync(orderId)).Code;
        var allocated = (await world.AllocatedAsync(orderId, product.Id));

        var shelf = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Bin("A-01").Id}/contents", Ct);
        var area = await world.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{world.Area(BinKind.Reserved).Id}/contents", Ct);

        Assert.True(allocated > 0);
        Assert.Equal((7m, allocated, (string?)null), Assert.Single(shelf!.Rows.Select(r => (r.Quantity, r.AllocatedAtBranch, r.DocumentCode))));
        Assert.Equal((2m, 0m, (string?)code), Assert.Single(area!.Rows.Select(r => (r.Quantity, r.AllocatedAtBranch, r.DocumentCode))));
    }

    [Fact]
    public async Task The_reads_refuse_unknown_records_closed_locations_and_callers_without_the_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await InventoryTestData.CreateBranchAsync(world.Admin, "R" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var product = await world.BearingAsync();
        var (_, elsewhere) = await InventoryTestData.UserAsync(factory, world.Admin, "okur.baskayerde", [InventoryPermissions.StockView],
            new UserBranchAccessEntry(other.Id, BranchAccessLevel.View));
        var (_, blind) = await InventoryTestData.UserAsync(factory, world.Admin, "okur.izinsiz", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using var _1 = elsewhere;
        using var _2 = blind;
        var contents = $"/api/stock/bins/{world.Bin("A-01").Id}/contents";

        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(world.Admin, $"/api/stock/bins/{Guid.NewGuid()}/contents"));
        Assert.Equal(HttpStatusCode.NotFound, await StatusAsync(world.Admin, $"/api/stock/products/{Guid.NewGuid()}"));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(world.Admin, $"{contents}?take={StockReadEndpoints.MaxTake + 1}"));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(elsewhere, contents));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(blind, contents));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(blind, $"/api/stock/products/{product.Id}"));
    }

    [Fact]
    public async Task A_product_shows_its_balances_at_the_visible_locations_without_cost_or_price()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought(), Price: new LinePrice(99m))]));
        await other.ReceiveAsync(product.Id, "B-01", 4);
        var (_, viewer) = await InventoryTestData.UserAsync(factory, world.Admin, "urun.goren", [InventoryPermissions.StockView],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using var _ = viewer;

        var all = await world.Admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{product.Id}", Ct);
        var seen = await viewer.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{product.Id}", Ct);
        var json = await world.Admin.GetStringAsync($"/api/stock/products/{product.Id}", Ct);

        Assert.Equal(2, all!.Rows.Count);
        Assert.Equal(2, all.Levels.Branches.Count);
        var row = Assert.Single(seen!.Rows);
        Assert.Equal(("A-01", BinKind.Shelf, 2m), (row.BinCode, row.BinKind, row.Quantity));
        Assert.Equal(2m, Assert.Single(seen.Levels.Branches).Available);
        Assert.DoesNotContain("cost", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("price", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task The_locations_of_the_stock_are_listed_with_the_stock_permission_alone()
    {
        // Ürün Ara names the locations from here, not from the bins list (review 08 platform M1).
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await InventoryTestData.CreateBranchAsync(world.Admin, "R" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var (_, stockOnly) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.lokasyon", [InventoryPermissions.StockView],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        var (_, blind) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.lokasyon.yok", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using var _1 = stockOnly;
        using var _2 = blind;

        var seen = await stockOnly.GetFromJsonAsync<List<StockBranchSummary>>("/api/stock/branches", Ct);
        var all = await world.Admin.GetFromJsonAsync<List<StockBranchSummary>>("/api/stock/branches", Ct);

        var only = Assert.Single(seen!);
        Assert.Equal((world.Branch.Id, world.Branch.Code, world.Branch.Name), (only.BranchId, only.Code, only.Name));
        Assert.Contains(all!, b => b.BranchId == other.Id);
        Assert.False(only.CanOperate); // Görüntüle; the administrator works everywhere (T2-07, K7)
        Assert.All(all!, b => Assert.True(b.CanOperate));
        using var made = await world.Admin.PostAsJsonAsync("/api/branches", new CreateBranchRequest("M" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant(), "Mağaza", BranchType.Store), Ct);
        Assert.Equal(HttpStatusCode.Created, made.StatusCode);
        all = await world.Admin.GetFromJsonAsync<List<StockBranchSummary>>("/api/stock/branches", Ct);
        var types = (await world.Admin.GetFromJsonAsync<List<BranchInfo>>("/api/branches", Ct))!.ToDictionary(b => b.Id, b => b.Type == BranchType.Warehouse);
        Assert.All(all!, b => Assert.Equal(types[b.BranchId], b.IsWarehouse));
        Assert.Equal(2, all!.Select(b => b.IsWarehouse).Distinct().Count());
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(blind, "/api/stock/branches"));
    }

    private static async Task<HttpStatusCode> StatusAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        return response.StatusCode;
    }
}
