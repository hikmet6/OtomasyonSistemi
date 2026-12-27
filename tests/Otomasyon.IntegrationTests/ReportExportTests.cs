using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Reporting.Excel;
using Otomasyon.Modules.Reporting.Movements;
using Otomasyon.Modules.Reporting.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The report exports (issue 15, step 7, K11): each file is its screen (the same filters, rows and order), prices and
/// costs only with their permission (K2), the user's locations only (K1), a bad filter refused, the file named after
/// the report and the day.
/// </summary>
public sealed class ReportExportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_movement_files_are_the_screens_lists()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var grease = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        await world.MoveAsync(grease.Id, "AA01", "AA02", 2);
        await world.SellAsync(grease.Id, "AA02", 1, customer.Id);
        var query = $"productId={grease.Id}&branchId={world.Branch.Id}";

        var (movements, name) = await FileAsync(world.Admin, "hareketler", query);
        var (lines, _) = await FileAsync(world.Admin, "hareket-satirlari", query);
        var screen = await world.Admin.MovementsAsync("?" + query);
        var screenLines = await world.Admin.MovementLinesAsync("?" + query);

        Assert.Matches(@"^Hareket geçmişi \d{4}-\d{2}-\d{2}\.xlsx$", name);
        Assert.Equal(screen.Items.Select(r => r.KindName), Column(movements, "Tür"));
        Assert.Equal(screen.Items.Select(r => r.Products), Column(movements, "Ürünler"));
        Assert.Equal([customer.Code, "", ""], Column(movements, "Cari kodu"));
        Assert.Equal(screenLines.Items.Select(l => l.Source), Column(lines, "Kaynak"));
        Assert.Equal(screenLines.Items.Select(l => l.Target), Column(lines, "Hedef"));
        Assert.Equal(["1", "2", "5"], Column(lines, "Miktar"));
        Assert.All(Column(movements, "Tarih"), d => Assert.Matches(@"^\d{2}\.\d{2}\.\d{4}$", d));
    }

    [Fact]
    public async Task Price_and_cost_columns_are_in_the_files_only_with_their_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 10, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(12.5m))]));
        await world.SellAsync(grease.Id, "AA01", 2, price: 20m);
        var plain = await world.OperatorAsync(
            [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.StockView, InventoryPermissions.StockExport],
            BranchAccessLevel.View);
        var query = $"productId={grease.Id}";

        var (plainLines, _) = await FileAsync(plain, "hareket-satirlari", query);
        var (plainBalances, _) = await FileAsync(plain, "stok-bakiyeleri", query);
        var (lines, _) = await FileAsync(world.Admin, "hareket-satirlari", query);
        var (balances, _) = await FileAsync(world.Admin, "stok-bakiyeleri", query);

        string[] priced = ["Alış fiyatı", "Alış para birimi", "Alış kuru", "Parti maliyeti", "Satış fiyatı", "Satış para birimi", "Satış kuru"];
        Assert.All(priced, header => Assert.DoesNotContain(header, plainLines[0]));
        Assert.All(priced, header => Assert.Contains(header, lines[0]));
        Assert.DoesNotContain("Alış maliyeti", plainBalances[0]);
        Assert.Contains("Alış maliyeti", balances[0]);
        Assert.Equal([string.Empty, "12.5"], Column(lines, "Alış fiyatı").Select(Normalized));
        Assert.Equal(["20", string.Empty], Column(lines, "Satış fiyatı").Select(Normalized));
        Assert.Equal(["12.5"], Column(balances, "Alış maliyeti").Select(Normalized));
        Assert.Equal(["8"], Column(plainBalances, "Miktar"));
    }

    [Fact]
    public async Task A_corrected_batch_price_reaches_the_files()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 10, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(12.5m))]));
        using (var corrected = await world.Admin.PostAsJsonAsync(
            $"/api/stock/batches/{receipt.Lines[0].BatchId}/cost", new SetBatchCostRequest(11m, Sequence: 0), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, corrected.StatusCode);
        }

        var query = $"productId={grease.Id}";
        var (lines, _) = await FileAsync(world.Admin, "hareket-satirlari", query);
        var (balances, _) = await FileAsync(world.Admin, "stok-bakiyeleri", query);

        Assert.Equal(["11"], Column(lines, "Alış fiyatı").Select(Normalized));
        Assert.Equal(["11"], Column(lines, "Parti maliyeti").Select(Normalized));
        Assert.Equal(["11"], Column(balances, "Alış maliyeti").Select(Normalized));
    }

    [Fact]
    public async Task The_orders_file_has_both_types_with_priority_delivery_date_and_what_waits()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 3);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)))).Order.Header;
        var day = OrderTestData.Today.AddDays(40);
        var order = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 5)) with
        {
            Priority = OrderPriority.Urgent, DeliveryDate = day,
        })).Order.Header;

        var (all, _) = await FileAsync(world.Admin, "siparisler", $"branchId={world.Branch.Id}");
        var (orders, _) = await FileAsync(world.Admin, "siparisler", $"branchId={world.Branch.Id}&type=Order");

        Assert.Equal([order.Code, reservation.Code], Column(all, "Belge no"));
        Assert.Equal(["Sipariş", "Ayırma"], Column(all, "Tür"));
        Assert.Equal(["Acil", "Normal"], Column(all, "Öncelik"));
        Assert.Equal([day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture), string.Empty], Column(all, "Teslim tarihi"));
        Assert.Equal(["Açık", "Açık"], Column(all, "Durum"));
        Assert.Equal(["1", "0"], Column(all, "Bekleyen ürün"));
        Assert.Equal([order.Code], Column(orders, "Belge no"));
    }

    [Fact]
    public async Task The_orders_file_leaves_out_the_orders_of_a_location_the_user_may_not_see()
    {
        var here = await StockWorld.CreateAsync(factory, true, "AA01");
        var there = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await here.BearingAsync();
        var (mine, theirs) = (await here.OrderedAsync((product.Id, 1)), await there.OrderedAsync((product.Id, 1)));
        using var user = await here.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.BinsExport], BranchAccessLevel.View);

        var (all, _) = await FileAsync(user, "siparisler", "state=all");
        using var asked = await user.GetAsync($"/api/excel/exports/siparisler?branchId={there.Branch.Id}", Ct);

        Assert.Equal([mine.Header.Code], Column(all, "Belge no"));
        Assert.Equal(HttpStatusCode.Forbidden, asked.StatusCode);

        Assert.Contains(theirs.Header.Code, Column((await FileAsync(here.Admin, "siparisler", "state=all")).Rows, "Belge no"));
    }

    [Fact]
    public async Task The_stock_files_are_the_screens_lists()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A01", "A-01", "AB01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "A01", 3);
        await world.ReceiveAsync(grease.Id, "A-01", 2);
        await world.ReceiveAsync(grease.Id, "AB01", 1);
        await world.ReceiveIncomingAsync(grease.Id, 4);
        await world.DamageAsync(grease.Id, "A01", 1);
        await world.WriteOrderAsync(grease.Id, 3, 2);

        var (status, name) = await FileAsync(world.Admin, "stok-durumu", $"productId={grease.Id}");
        var (contents, contentsName) = await FileAsync(world.Admin, "raf-icerigi", $"branchId={world.Branch.Id}&prefix=A");

        Assert.Matches(@"^Stok durumu \d{4}-\d{2}-\d{2}\.xlsx$", name);
        Assert.Matches(@"^Raf içeriği \d{4}-\d{2}-\d{2}\.xlsx$", contentsName);
        Assert.Equal(
            [("5", "4", "7", "2", "1")],
            status.Skip(1).Select(r => (r[Index(status, "Raflar")], r[Index(status, "Gelenler")], r[Index(status, "Satılabilir")], r[Index(status, "Tahsisli")], r[Index(status, "Hasarlı")])));
        Assert.Equal(["A-01", "A01"], Column(contents, "Raf").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task The_detailed_files_and_screens_name_the_card_by_brand_and_full_code()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 3);
        var query = $"productId={grease.Id}&branchId={world.Branch.Id}";

        foreach (var key in new[] { "hareket-satirlari", "stok-durumu", "stok-bakiyeleri", "raf-icerigi" })
        {
            var (rows, _) = await FileAsync(world.Admin, key, query);
            Assert.DoesNotContain("Tanım", rows[0]);
            Assert.Equal([grease.Designation], Column(rows, "Tam kod"));
            Assert.Equal([world.Brand.Name], Column(rows, "Marka"));
        }

        Assert.Equal(world.Brand.Name, (await world.Admin.MovementLinesAsync("?" + query)).Items.Single().BrandName);
        Assert.Equal(world.Brand.Name, (await world.Admin.StockBalancesAsync("?" + query)).Items.Single().BrandName);
        Assert.Equal(world.Brand.Name, (await world.Admin.BinContentsReportAsync("?" + query)).Items.Single().BrandName);
    }

    [Fact]
    public async Task A_text_that_looks_like_a_formula_stays_text_in_the_file()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(grease.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought())], Note: "=1+1"));

        var (rows, _) = await FileAsync(world.Admin, "hareketler", $"productId={grease.Id}");

        Assert.Equal(["=1+1"], Column(rows, "Açıklama"));
    }

    [Fact]
    public async Task The_files_keep_to_the_users_locations_and_refuse_a_bad_filter()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 2);
        await other.ReceiveAsync(grease.Id, "BB01", 3);
        var reader = await world.OperatorAsync(
            [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.StockView, InventoryPermissions.StockExport],
            BranchAccessLevel.View);

        var (movements, _) = await FileAsync(reader, "hareketler", $"productId={grease.Id}");
        var (status, _) = await FileAsync(reader, "stok-durumu", $"productId={grease.Id}");

        Assert.Equal([world.Branch.Code], Column(movements, "Lokasyon"));
        Assert.Equal([world.Branch.Code], Column(status, "Lokasyon"));
        foreach (var key in new[] { "hareketler", "hareket-satirlari", "stok-durumu", "stok-bakiyeleri", "raf-icerigi" })
        {
            using var refused = await reader.GetAsync($"/api/excel/exports/{key}?branchId={other.Branch.Id}", Ct);
            Assert.True(refused.StatusCode == HttpStatusCode.Forbidden, $"{key}: {refused.StatusCode}");
            using var bad = await reader.GetAsync($"/api/excel/exports/{key}?productId=abc", Ct);
            Assert.True(bad.StatusCode == HttpStatusCode.BadRequest, $"{key}: {bad.StatusCode}");
        }

        using var backwards = await reader.GetAsync("/api/excel/exports/hareketler?from=2026-06-02&to=2026-06-01", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, backwards.StatusCode);
    }

    [Fact]
    public async Task A_list_over_the_cap_is_refused_before_its_rows_are_read()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        await world.MoveAsync(grease.Id, "AA01", "AA02", 2);
        await world.MoveAsync(grease.Id, "AA02", "AA01", 1);
        var filter = MovementFilter.Read(new ReportQuery(new Dictionary<string, string> { ["productId"] = grease.Id.ToString() }));

        var (overTwo, overThree, linesOverTwo) = await AsUser.RunAsync(factory, world.AdminId, async s =>
        {
            var queries = s.GetRequiredService<MovementQueries>();
            return (await queries.ExceedsAsync(filter, lines: false, 2, Ct), await queries.ExceedsAsync(filter, lines: false, 3, Ct),
                await queries.ExceedsAsync(filter, lines: true, 2, Ct));
        });
        var refused = await Assert.ThrowsAsync<ExportRefusedException>(() => ReportExport.RefuseWhenTooManyAsync(0, () => Task.FromResult(true)));
        await ReportExport.RefuseWhenTooManyAsync(500, () => throw new InvalidOperationException("not asked after the first page"));

        Assert.True(overTwo);
        Assert.False(overThree);
        Assert.True(linesOverTwo);
        Assert.Equal((400, ExportEngine.TooManyRows), (refused.Status, refused.Message));
    }

    [Fact]
    public async Task The_stock_cap_check_counts_card_groups_for_the_Liste_and_balances_for_the_others()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        await world.ReceiveAsync(grease.Id, "AA02", 2);
        var filter = StockFilter.Read(new ReportQuery(new Dictionary<string, string> { ["productId"] = grease.Id.ToString() }));

        var answers = await AsUser.RunAsync(factory, world.AdminId, async s =>
        {
            var queries = s.GetRequiredService<StockStatusQueries>();
            return (await queries.ExceedsAsync(filter, grouped: true, 0, Ct), await queries.ExceedsAsync(filter, grouped: true, 1, Ct),
                await queries.ExceedsAsync(filter, grouped: false, 1, Ct), await queries.ExceedsAsync(filter, grouped: false, 2, Ct));
        });

        Assert.Equal((true, false, true, false), answers);
    }

    [Fact]
    public async Task A_posting_between_pages_neither_repeats_nor_drops_a_row()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA03", "AA04", "AA05");
        var grease = await world.GreaseAsync();
        foreach (var bin in new[] { "AA01", "AA02", "AA03", "AA04", "AA05" })
        {
            await world.ReceiveAsync(grease.Id, bin, 2);
        }

        var query = $"productId={grease.Id}";
        var balances = (await world.Admin.StockBalancesAsync("?" + query)).Items.Select(b => b.Place).ToList();

        // A sale that empties the first balance (it leaves the list) and a new receipt (it tops the newest-first list).
        var balanceRows = await PagedAsync(world.AdminId, "stok-bakiyeleri", query, () => world.SellAsync(grease.Id, "AA01", 2));
        var movements = (await world.Admin.MovementsAsync("?" + query)).Items.Select(m => m.CreatedAt).ToList();
        var movementRows = await PagedAsync(world.AdminId, "hareketler", query, () => world.ReceiveAsync(grease.Id, "AA01", 1));

        Assert.Equal(5, balances.Count);
        Assert.Equal(balances, balanceRows.Values("Raf").Cast<string>());
        Assert.Equal(6, movements.Count);
        Assert.Equal(movements, movementRows.Values("Tarih").Cast<DateTimeOffset>());
    }

    /// <summary>
    /// Reads an export source two rows at a time as the engine does, running <paramref name="betweenPages"/> after the
    /// first page: the rows and the source's headers.
    /// </summary>
    private async Task<PagedRows> PagedAsync(Guid userId, string key, string query, Func<Task> betweenPages) =>
        await AsUser.RunAsync(factory, userId, async s =>
        {
            var source = s.GetServices<IExportSource>().Single(x => x.Key == key);
            var parameters = query.Split('&').Select(p => p.Split('=')).ToDictionary(p => p[0], p => Uri.UnescapeDataString(p[1]));
            var context = new ExportContext(s.GetRequiredService<IImportPermissions>(), parameters);
            var headers = (await source.ColumnsAsync(context, Ct)).Select(c => c.Column.Header).ToList();
            var rows = new List<IReadOnlyList<object?>>();
            var page = await source.ReadPageAsync(context, 0, 2, Ct);
            rows.AddRange(page);
            await betweenPages();
            while (page.Count == 2)
            {
                page = await source.ReadPageAsync(context, rows.Count, 2, Ct);
                rows.AddRange(page);
            }

            return new PagedRows(headers, rows);
        });

    private sealed record PagedRows(List<string> Headers, List<IReadOnlyList<object?>> Rows)
    {
        public IEnumerable<object?> Values(string header) => Rows.Select(r => r[Headers.IndexOf(header)]);
    }

    internal static async Task<(List<string[]> Rows, string? Name)> FileAsync(HttpClient client, string key, string query)
    {
        using var response = await client.GetAsync($"/api/excel/exports/{key}?{query}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return (ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct)), response.Content.Headers.ContentDisposition?.FileNameStar);
    }

    private static int Index(List<string[]> rows, string header)
    {
        var index = Array.IndexOf(rows[0], header);
        Assert.True(index >= 0, $"No column {header}: {string.Join(" | ", rows[0])}");
        return index;
    }

    internal static IEnumerable<string> Column(List<string[]> rows, string header)
    {
        var index = Index(rows, header);
        return [.. rows.Skip(1).Select(r => r[index])];
    }

    private static string Normalized(string number) =>
        number.Length == 0 ? number : decimal.Parse(number.Replace(',', '.'), CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
}
