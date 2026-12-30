using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>"Excel'e aktar" of the sales reports (T2-11, K11): each file is its screen's whole list, with its filters, its locations and its price rule.</summary>
public sealed class SalesReportExportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Keys = ["musteri-urun-satislari", "urun-musteri-satislari", "esdeger-satislari"];

    private static readonly string[] MoneyColumns = ["Tutar (TRY)", "Tutar (USD)", "Tutar (EUR)", "Fiyatsız satır"];

    private static readonly string[] PairColumns = ["Cari kodu", "Cari", "İç kod", "Tam kod", "Marka", "Miktar", "Birim", "Satış sayısı", "Son satış"];

    private static readonly string[] GroupColumns = ["Eşdeğer grup", "Ana kategori", "Grup miktarı", "Birim", "İç kod", "Tam kod", "Marka", "Miktar"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<(List<string[]> Rows, string? Name)> FileAsync(HttpClient client, string key, string query) => ReportExportTests.FileAsync(client, key, query);

    private static IEnumerable<string> Column(List<string[]> rows, string header) => ReportExportTests.Column(rows, header);

    private static Task SellAsync(StockWorld world, Guid productId, decimal quantity, Guid? customerId, LinePrice? price = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Sale, [new PostingLine(productId, quantity, From: new StockSource(world.Branch.Id), Price: price)], PartyId: customerId));

    [Fact]
    public async Task The_sales_files_are_the_screens_lists()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearings = await world.Admin.BearingsAsync();
        var (skf, fag) = (await bearings.CardAsync("SKF", "6004 2RS"), await bearings.CardAsync("FAG", "6004-2RSR"));
        var grease = await world.GreaseAsync();
        var customers = new[] { await world.Admin.CreatePartyAsync(isSupplier: false), await world.Admin.CreatePartyAsync(isSupplier: false) };
        foreach (var product in new[] { skf.Id, fag.Id, grease.Id })
        {
            await world.ReceiveAsync(product, "AA01", 50);
        }

        await SellAsync(world, skf.Id, 5, customers[0].Id, new LinePrice(100));
        await SellAsync(world, skf.Id, 2, customers[0].Id, new LinePrice(3, "USD", 41));
        await SellAsync(world, skf.Id, 1, customers[1].Id, new LinePrice(2, "EUR", 48));
        await SellAsync(world, fag.Id, 3, customers[1].Id);
        await SellAsync(world, grease.Id, 20, null, new LinePrice(1.5m));
        var (query, unit) = ($"branchId={world.Branch.Id}", bearings.Setup.Unit.Name);
        var root = (await world.Admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == bearings.Setup.Category.ParentId).Name;

        foreach (var (key, endpoint, title) in new[]
        {
            ("musteri-urun-satislari", "by-customer", "Müşteri × Ürün Satışı"), ("urun-musteri-satislari", "by-product", "Ürün × Müşteri Satışı"),
        })
        {
            var (rows, name) = await FileAsync(world.Admin, key, query);
            var screen = (await world.Admin.ReportAsync<SaleList>($"/reports/sales/{endpoint}?{query}")).Items;

            Assert.Matches($@"^{title} \d{{4}}-\d{{2}}-\d{{2}}\.xlsx$", name);
            Assert.Equal([.. PairColumns, .. MoneyColumns], rows[0]);
            Assert.Equal(4, screen.Count);
            Assert.Equal(screen.Select(r => r.PartyName), Column(rows, "Cari"));
            Assert.Equal(screen.Select(r => r.PartyCode ?? string.Empty), Column(rows, "Cari kodu"));
            Assert.Equal(screen.Select(r => r.InternalCode), Column(rows, "İç kod"));
            Assert.Equal(screen.Select(r => r.Designation), Column(rows, "Tam kod"));
            Assert.Equal(screen.Select(r => r.BrandName), Column(rows, "Marka"));
            Assert.Equal(screen.Select(r => Text(r.Quantity)), Column(rows, "Miktar"));
            Assert.Equal(screen.Select(r => r.BaseUnit), Column(rows, "Birim"));
            Assert.Equal(screen.Select(r => Text(r.SaleCount)), Column(rows, "Satış sayısı"));
            Assert.All(Column(rows, "Son satış"), day => Assert.Matches(@"^\d{2}\.\d{2}\.\d{4}$", day));
            foreach (var currency in Currencies.All)
            {
                Assert.Equal(
                    screen.Select(r => r.Amounts!.Where(a => a.Currency == currency).Select(a => Text(a.Amount)).SingleOrDefault(string.Empty)),
                    Column(rows, $"Tutar ({currency})").Select(Point));
            }

            Assert.Equal(screen.Select(r => Text(r.UnpricedLines!.Value)), Column(rows, "Fiyatsız satır"));
        }

        var (groups, groupsName) = await FileAsync(world.Admin, "esdeger-satislari", query);
        Assert.Matches(@"^Eşdeğer Grup Satışı \d{4}-\d{2}-\d{2}\.xlsx$", groupsName);
        Assert.Equal([.. GroupColumns, .. MoneyColumns], groups[0]);
        Assert.Equal(
            [
                [grease.Designation, "", "20", world.Piece.Name, grease.InternalCode, grease.Designation, world.Brand.Name, "20", "30", "", "", "0"],
                ["6004 · MUHUR-2", root, "11", unit, skf.InternalCode, "6004 2RS", "SKF", "8", "500", "6", "2", "0"],
                ["6004 · MUHUR-2", root, "11", unit, fag.InternalCode, "6004-2RSR", "FAG", "3", "", "", "", "1"],
            ],
            groups.Skip(1).Select(r => r.Select((cell, i) => i is 2 or >= 7 ? Point(cell) : cell).ToArray()));

        // The screen's filters are the file's.
        Assert.Equal([skf.InternalCode], Column((await FileAsync(world.Admin, Keys[0], $"{query}&productId={skf.Id}&partyId={customers[0].Id}")).Rows, "İç kod"));
        Assert.Equal(2, (await FileAsync(world.Admin, Keys[2], $"{query}&q={fag.InternalCode}")).Rows.Count - 1);
    }

    [Fact]
    public async Task Amount_columns_are_in_the_files_only_with_price_view()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await SellAsync(world, product.Id, 2, null, new LinePrice(137.25m));
        using var plain = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport], BranchAccessLevel.View);
        using var priced = await world.OperatorAsync(
            [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.PriceView], BranchAccessLevel.View);

        foreach (var key in Keys)
        {
            var columns = key == Keys[2] ? GroupColumns : PairColumns;
            var (hidden, _) = await FileAsync(plain, key, "");
            var (shown, _) = await FileAsync(priced, key, "");
            Assert.Equal(columns, hidden[0]);
            Assert.Equal(["2"], Column(hidden, "Miktar"));
            Assert.DoesNotContain(hidden.SelectMany(r => r), cell => Point(cell) is "274.5" or "137.25");
            Assert.Equal([.. columns, .. MoneyColumns], shown[0]);
            Assert.Equal(["274.5"], Column(shown, "Tutar (TRY)").Select(Point));
        }
    }

    [Fact]
    public async Task The_files_keep_to_the_users_locations_and_refuse_a_bad_filter()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await other.ReceiveAsync(product.Id, "AA01", 5);
        await SellAsync(world, product.Id, 2, null);
        await SellAsync(other, product.Id, 3, null);
        using var reader = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport], BranchAccessLevel.View);

        foreach (var key in Keys)
        {
            Assert.Equal(["2"], Column((await FileAsync(reader, key, "")).Rows, "Miktar"));
            await RefusedAsync(HttpStatusCode.Forbidden, $"{key}?branchId={other.Branch.Id}");
            await RefusedAsync(HttpStatusCode.BadRequest, $"{key}?branchId=abc");
            await RefusedAsync(HttpStatusCode.BadRequest, $"{key}?from=2026-06-02&to=2026-06-01");
        }

        await RefusedAsync(HttpStatusCode.BadRequest, "esdeger-satislari?q=A");

        async Task RefusedAsync(HttpStatusCode expected, string export)
        {
            using var response = await reader.GetAsync($"/api/excel/exports/{export}", Ct);
            Assert.True(response.StatusCode == expected, $"{export}: {response.StatusCode}");
        }
    }

    [Fact]
    public async Task Export_needs_view_and_export_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var viewer = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.PriceView], BranchAccessLevel.View);
        using var exporter = await world.OperatorAsync([InventoryPermissions.MovementsExport, InventoryPermissions.PriceView], BranchAccessLevel.View);
        using var both = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport], BranchAccessLevel.View);

        foreach (var key in Keys)
        {
            foreach (var (client, expected) in new[] { (viewer, HttpStatusCode.Forbidden), (exporter, HttpStatusCode.Forbidden), (both, HttpStatusCode.OK) })
            {
                using var response = await client.GetAsync($"/api/excel/exports/{key}", Ct);
                Assert.Equal(expected, response.StatusCode);
            }
        }
    }

    private static string Text(decimal number) => number.ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);

    private static string Point(string cell) => cell.Replace(',', '.');
}
