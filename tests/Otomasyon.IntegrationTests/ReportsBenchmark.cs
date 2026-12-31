using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The reports at the size of the business (issue 15, step 10): 50,001 cards, 150,000 positive and 60,000 zero balances,
/// two locations with 1,000 shelves each (and a small one with 3,000 movements, one that has nothing but 3,000 transfers taken
/// over, and an empty one), about 280,000 movements (1–3 lines; entries, sales, moves, reservations, count
/// differences; 6 users; 12 months; a party and a document on part of them), 200 opening movements of 500 lines and 2,000
/// reversals: over 600,000 ledger lines. Every read is over HTTP, the median of 10 after a warm-up. Writes the numbers to
/// <c>otomasyon-reports.txt</c> in the temp folder. Explicit: it runs only when asked
/// (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*ReportsBenchmark" --explicit only</c>).
/// </summary>
public sealed class ReportsBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int ShelvesPerLocation = 1_000;
    private const int Movements = 280_000;
    private const int Openings = 200;
    private const int OpeningLines = 500;
    private const int Reservations = 2_000;
    private const int Runs = 10;

    /// <summary>The small location's movements: about 1 % of the ledger (review 15, I-2).</summary>
    private const int SmallMovements = 3_000;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task The_reports_stay_within_their_budgets()
    {
        var first = await StockWorld.CreateAsync(factory, true, "BIG");
        var second = await StockWorld.CreateAsync(factory, true);
        var small = await StockWorld.CreateAsync(factory, true, [.. Enumerable.Range(1, 20).Select(i => $"C{i:00}")]);
        var empty = await StockWorld.CreateAsync(factory, true, "E01");
        var receiving = await StockWorld.CreateAsync(factory, true, "T01");
        var template = await first.BearingAsync("6204 2RS C3");
        await EquivalenceRecomputeBenchmark.CloneAsync(factory, template.Id, await factory.VersionAsync());
        var otherBrand = await first.Admin.CreateBrandAsync();
        var child = await first.Admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), template.CategoryId, TracksStorageCondition: true));
        var setup = Stopwatch.StartNew();
        await AddShelvesAsync(first.Branch.Id, "K-A");
        await AddShelvesAsync(second.Branch.Id, "K-B");
        await AddReservationsAsync(first, second);
        await FillAsync(first, second, template.CategoryId, otherBrand.Id, child.Id);
        await RenameShelvesAsync(first.Branch.Id, "K-A00", "Z", 50);
        await FillSmallAsync(first, small, SmallMovements);
        await FillArrivalsAsync(first, receiving, SmallMovements);
        setup.Stop();

        var size = await SizeAsync();
        var admin = first.Admin;
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"REPORTS benchmark: {size}; setup {setup.Elapsed.TotalSeconds:0.0} s");
        report.AppendLine(CultureInfo.InvariantCulture, $"Read committed snapshot: {(await SnapshotOnAsync() ? "on" : "OFF")}");
        var failures = new List<string>();

        async Task<TimeSpan> Measure(string name, string url, double targetMs, HttpClient? client = null)
        {
            var time = await MedianAsync(() => OkAsync(client ?? admin, url));
            var line = $"{name}: {Ms(time)} (target <= {targetMs.ToString(CultureInfo.InvariantCulture)} ms)";
            report.AppendLine(line);
            if (time.TotalMilliseconds > targetMs)
            {
                failures.Add(line);
            }

            return time;
        }

        // The ids the filters use.
        var product = await BusyProductAsync();
        var shelf = await ShelfIdsAsync(first.Branch.Id, "K-A");
        var reservation = await ReservationAsync();
        var party = await BusyPartyAsync();
        var user = await BusyUserAsync();
        var opening = await OpeningMovementAsync();

        var list = await Measure("Hareket Geçmişi Liste, first page", "/api/reports/movements?take=50", 300);
        await Measure("Ayrıntılı Liste, first page", "/api/reports/movement-lines?take=50", 300);
        await Measure($"Filter product ({product.Lines} lines)", $"/api/reports/movements?productId={product.Id}", 150);
        await Measure("Filter bin (source or target)", $"/api/reports/movements?binId={shelf[123]}", 200);
        await Measure($"Filter document by code {reservation.Code}", $"/api/reports/movements?document={reservation.Code}", 100);
        await Measure("Filter document by kind and id", $"/api/reports/movements?documentKind=Reservation&documentId={reservation.Id}", 100);
        await Measure("Filter party", $"/api/reports/movements?partyId={party}", 200);
        await Measure("Filter location + one day", $"/api/reports/movements?branchId={first.Branch.Id}&from=2026-06-15&to=2026-06-15", 300);
        await Measure("Filter location + one month", $"/api/reports/movements?branchId={first.Branch.Id}&from=2026-06-01&to=2026-06-30", 500);
        await Measure("Filter one month (every location)", "/api/reports/movements?from=2026-06-01&to=2026-06-30", 500);
        await Measure("Filter user (no dates)", $"/api/reports/movements?userId={user}", 300);
        await Measure("Filter product + dates", $"/api/reports/movements?productId={product.Id}&from=2026-01-01&to=2026-12-31", 150);
        await Measure("Filter matching nothing (a location with no movements, no date)", $"/api/reports/movements?branchId={empty.Branch.Id}", 1000);
        await Measure("Filter matching nothing (location + a kind never written)", $"/api/reports/movements?branchId={first.Branch.Id}&kind=InternalUse", 1000);
        await Measure("Deep page (skip 100,000)", "/api/reports/movements?skip=100000&take=50", 1000);
        await Measure("Movement detail (500-line opening, take 200)", $"/api/reports/movements/{opening}?take=200", 150);

        // Restricted readers (review 15, I-2 and M7): the location comes from the view's computed BranchId on every row.
        var halfReader = await second.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        var smallReader = await small.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        await Measure("Restricted to the second location (half the ledger): Liste first page, no filter", "/api/reports/movements?take=50", 300, halfReader);
        await Measure("Restricted to the second location: Liste first page, its location (the page's default)", $"/api/reports/movements?branchId={second.Branch.Id}&take=50", 300, halfReader);
        await Measure("Restricted to the second location: Ayrıntılı first page", $"/api/reports/movement-lines?branchId={second.Branch.Id}&take=50", 300, halfReader);
        await Measure("Restricted to the second location: the user list", "/api/reports/movements/users", 300, halfReader);
        await Measure($"Restricted to a small location ({SmallMovements.ToString("N0", CultureInfo.InvariantCulture)} movements): Liste first page", $"/api/reports/movements?branchId={small.Branch.Id}&take=50", 300, smallReader);
        await Measure("Restricted to a small location: Ayrıntılı first page", $"/api/reports/movement-lines?branchId={small.Branch.Id}&take=50", 300, smallReader);
        await Measure("Restricted to a small location: the user list", "/api/reports/movements/users", 300, smallReader);
        // At two locations (T2-06, K15): a location whose only movements are the goods it took over is found by ToBranchId.
        var receivingReader = await receiving.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        await Measure("Restricted to a location of arrivals only: Liste first page, no filter", "/api/reports/movements?take=50", 300, receivingReader);
        await Measure("Restricted to a location of arrivals only: Liste first page, its location", $"/api/reports/movements?branchId={receiving.Branch.Id}&take=50", 300, receivingReader);
        await Measure("Restricted to a location of arrivals only: Ayrıntılı first page", $"/api/reports/movement-lines?branchId={receiving.Branch.Id}&take=50", 300, receivingReader);
        await Measure("Restricted to a location of arrivals only: the user list", "/api/reports/movements/users", 300, receivingReader);
        await Measure("Administrator: the user list", "/api/reports/movements/users", 300);
        // The year may take longer than a screen should: the seed makes nearly every sale line a pair of its own, and all pairs are read and sorted.
        await Measure("Müşteri × Ürün, 90 days (the screen's default), first page (all locations)", "/api/reports/sales/by-customer?from=2026-09-01&to=2026-11-29&take=50", 500);
        await Measure("Müşteri × Ürün, one year, first page (all locations)", "/api/reports/sales/by-customer?from=2026-01-01&to=2026-12-31&take=50", 1500);
        var idleDefault = (await admin.ReportAsync<IdleStockList>("/reports/idle-stock?take=1")).Total;
        await Measure($"Hareketsiz Stok, 180 days, first page (all locations, {idleDefault} cards)", "/api/reports/idle-stock?take=50", 500);
        var idleRows = (await admin.ReportAsync<IdleStockList>("/reports/idle-stock?days=90&take=1")).Total;
        await Measure($"Hareketsiz Stok, 90 days, first page (all locations, {idleRows} cards)", "/api/reports/idle-stock?days=90&take=50", 500);
        await Measure("Hareketsiz Stok, 90 days: location", $"/api/reports/idle-stock?days=90&branchId={second.Branch.Id}&take=50", 500);
        var stockReader = await second.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);
        await Measure("Hareketsiz Stok, 90 days, restricted to the second location", "/api/reports/idle-stock?days=90&take=50", 500, stockReader);
        var openRows = (await admin.ReportAsync<OpenPackagingList>("/reports/open-packaging?take=1")).Total;
        await Measure($"Açık / Eski Muhafazalı, first page (all locations, {openRows} balances)", "/api/reports/open-packaging?take=50", 500);
        await Measure("Süresi Dolan Ayırmalar, first page (all locations)", "/api/reports/expired-reservations?take=50", 500);
        await Measure("Stok Durumu Liste, first page (all locations)", "/api/reports/stock-status?take=50", 500);
        await Measure("Stok Durumu Liste: brand (2,000 cards)", $"/api/reports/stock-status?brandId={otherBrand.Id}", 500);
        await Measure("Stok Durumu Liste: category (2,000 cards)", $"/api/reports/stock-status?categoryId={child.Id}", 500);
        await Measure("Stok Durumu Liste: product", $"/api/reports/stock-status?productId={product.Id}", 100);
        await Measure("Stok Durumu Liste: location", $"/api/reports/stock-status?branchId={second.Branch.Id}", 500);
        await Measure("Stok Durumu Ayrıntılı, first page", "/api/reports/stock-balances?take=50", 300);
        var bigRows = (await admin.BinContentsReportAsync($"?branchId={first.Branch.Id}&binId={first.Bin("BIG").Id}")).Total;
        await Measure($"Raf İçeriği: one shelf ({bigRows} rows, take 200)", $"/api/reports/bin-contents?branchId={first.Branch.Id}&binId={first.Bin("BIG").Id}&take=200", 100);
        var letterRows = (await admin.BinContentsReportAsync($"?branchId={first.Branch.Id}&prefix=Z")).Total;
        await Measure($"Raf İçeriği: shelf letter Z (50 shelves, {letterRows} rows, take 200)", $"/api/reports/bin-contents?branchId={first.Branch.Id}&prefix=Z&take=200", 300);

        // Alım Önerisi (T2-12): all sales of a year, all stock and all cards for one page. The seed has no orders and no transfers,
        // so the reads that tell their goods apart find nothing to do.
        await MakeBucketsAsync(template.CategoryId, child.Id);
        var suggested = await admin.ReportAsync<PurchaseSuggestionList>("/reports/purchase-suggestion?take=1");
        var everyRow = (await admin.ReportAsync<PurchaseSuggestionList>("/reports/purchase-suggestion?all=true&take=1")).Total;
        report.AppendLine(CultureInfo.InvariantCulture, $"Alım Önerisi: {suggested.Total} of {everyRow} rows suggested, {suggested.DataDays}");
        await Measure($"Alım Önerisi, first page ({suggested.Total} rows)", "/api/reports/purchase-suggestion?take=50", 2000);
        await Measure($"Alım Önerisi, all rows, first page ({everyRow} rows)", "/api/reports/purchase-suggestion?all=true&take=50", 2000);
        await Measure("Alım Önerisi, all rows: category and text", $"/api/reports/purchase-suggestion?all=true&categoryId={child.Id}&text=62&take=50", 2000);

        // The slips and the rates written after the delivery (CRM-09): a quarter of the sales is in a foreign currency.
        var slips = await SellAbroadAsync();
        report.AppendLine(CultureInfo.InvariantCulture, $"Slips: {slips}");
        var open = (await admin.GetFromJsonAsync<DeliveryNoteList>("/api/delivery-notes?missingRate=true&take=1", Ct))!.Total;
        await Measure("Teslim Fişleri, first page (all locations, no date)", "/api/delivery-notes?take=50", 500);
        await Measure($"Teslim Fişleri, Kuru girilmemiş, first page (all locations, no date, {open} slips)", "/api/delivery-notes?missingRate=true&take=50", 500);
        await Measure("Teslim Fişleri, Kuru girilmemiş: location", $"/api/delivery-notes?missingRate=true&branchId={second.Branch.Id}&take=50", 500);
        await Measure("With corrections: Müşteri × Ürün, 90 days", "/api/reports/sales/by-customer?from=2026-09-01&to=2026-11-29&take=50", 500);
        await Measure("With corrections: Müşteri × Ürün, one year", "/api/reports/sales/by-customer?from=2026-01-01&to=2026-12-31&take=50", 1500);
        await Measure("With corrections: Ayrıntılı Liste, first page", "/api/reports/movement-lines?take=50", 300);

        // Reads while 16 writes run.
        var spread = await first.BearingAsync();
        var shelves = await ShelfIdsAsync(first.Branch.Id, "K-A");
        for (var i = 0; i < 20; i++)
        {
            await first.PostedAsync(new PostingRequest(MovementKind.Receipt,
                [new PostingLine(spread.Id, 100, To: new StockTarget(shelves[200 + (i * 37)]), Batch: first.Bought(new DateOnly(2026, 1, 1).AddDays(i)))]));
        }

        var exit = new PostingRequest(MovementKind.Sale, [StockWorld.Out(spread.Id, 1, branchId: first.Branch.Id)]);
        var busyReads = new List<TimeSpan>();
        for (var round = 0; round < Runs; round++)
        {
            var writes = StartLine.RunAsync(16, _ => first.PostAsync(exit));
            var clock = Stopwatch.StartNew();
            await OkAsync(admin, "/api/reports/movements?take=50");
            busyReads.Add(clock.Elapsed);
            Assert.All(await writes, o => Assert.True(o.Succeeded, o.Failure?.Message));
        }

        var busy = busyReads.Order().ElementAt(Runs / 2);
        var busyLine = $"Liste first page during 16 writes: {Ms(busy)} (target <= 2 x {Ms(list)})";
        report.AppendLine(busyLine);
        // The brief's target as written: no floor under it (review 15, N-1).
        if (busy > list * 2)
        {
            failures.Add(busyLine);
        }

        // Geri al: one movement, then a 500-line opening part (both posted through the engine, so the goods are there).
        var reason = (await admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);
        var single = await first.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(spread.Id, 3, To: new StockTarget(shelves[500]), Batch: first.Bought())]));
        var reverseOne = await TimeAsync(() => ReverseAsync(admin, single.MovementId, reason.Id));
        var partShelves = await ShelfIdsAsync(second.Branch.Id, "K-B");
        var productIds = await ProductIdsAsync(template.CategoryId);
        var part = await second.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [.. Enumerable.Range(0, OpeningLines).Select(i => new PostingLine(
                productIds[(i * 97) % productIds.Count], 1, To: new StockTarget(partShelves[i % partShelves.Count]), Batch: new NewBatch(new DateOnly(2026, 1, 2))))],
            Document: new DocumentRef(DocumentKind.OpeningImport, Guid.NewGuid())));
        var reversePart = await TimeAsync(() => ReverseAsync(admin, part.MovementId, reason.Id));
        Line(report, failures, $"Geri al, one movement: {Ms(reverseOne)} (target <= 300 ms)", reverseOne, 300);
        Line(report, failures, $"Geri al, a {OpeningLines}-line opening part: {Ms(reversePart)} (target <= 2 s)", reversePart, 2000);

        // Excel.
        var (from, to, lineCount) = await WindowAsync(new DateOnly(2026, 3, 1), 97_000);
        var (movementFile, movementTime, movementMemory) = await ExportAsync(admin, "hareket-satirlari", $"from={from:yyyy-MM-dd}&to={to:yyyy-MM-dd}");
        Line(report, failures, $"Excel Hareket Ayrıntılı ({lineCount} lines, {from:yyyy-MM-dd}..{to:yyyy-MM-dd}): {S(movementTime)}, working set +{movementMemory} MB (target <= 60 s, <= 500 MB)",
            movementTime, 60_000);
        if (movementMemory > 500)
        {
            failures.Add($"Excel Hareket Ayrıntılı memory {movementMemory} MB");
        }

        var (statusFile, statusTime, _) = await ExportAsync(admin, "stok-durumu", $"branchId={first.Branch.Id}");
        Line(report, failures, $"Excel Stok Durumu Liste ({statusFile} rows, one location): {S(statusTime)} (target <= 30 s)", statusTime, 30_000);
        var (idleFile, idleTime, _) = await ExportAsync(admin, "hareketsiz-stok", "days=90");
        Line(report, failures, $"Excel Hareketsiz Stok ({idleFile} rows, all locations): {S(idleTime)} (target <= 30 s)", idleTime, 30_000);
        var (balanceFile, balanceTime, _) = await ExportAsync(admin, "stok-bakiyeleri", $"branchId={first.Branch.Id}");
        Line(report, failures, $"Excel Stok Ayrıntılı ({balanceFile} rows, one location): {S(balanceTime)} (target <= 60 s)", balanceTime, 60_000);
        var (purchaseFile, purchaseTime, purchaseMemory) = await ExportAsync(admin, "alim-onerisi", "all=true");
        Line(report, failures, $"Excel Alım Önerisi, all rows ({purchaseFile} rows): {S(purchaseTime)}, working set +{purchaseMemory} MB (target <= 10 s)", purchaseTime, 10_000);
        var (suggestedFile, suggestedTime, _) = await ExportAsync(admin, "alim-onerisi", string.Empty);
        Line(report, failures, $"Excel Alım Önerisi, only suggested ({suggestedFile} rows): {S(suggestedTime)} (target <= 10 s)", suggestedTime, 10_000);
        var tooMany = Stopwatch.StartNew();
        using (var refused = await admin.GetAsync("/api/excel/exports/stok-bakiyeleri", Ct))
        {
            tooMany.Stop();
            var body = await refused.Content.ReadAsStringAsync(Ct);
            report.AppendLine(CultureInfo.InvariantCulture, $"Excel Stok Ayrıntılı, both locations: {(int)refused.StatusCode} in {tooMany.Elapsed.TotalSeconds:0.0} s (target 400 'Çok fazla satır', <= 5 s)");
            if (refused.StatusCode != HttpStatusCode.BadRequest || !body.Contains("Çok fazla satır", StringComparison.Ordinal) || tooMany.Elapsed > TimeSpan.FromSeconds(5))
            {
                failures.Add($"Excel both locations: {(int)refused.StatusCode} {body}");
            }
        }

        // The cross-check: the view's total is the balances' total.
        var (viewTotal, quantTotal) = await TotalsAsync();
        report.AppendLine(CultureInfo.InvariantCulture, $"reporting.StockBalances total {viewTotal} = StockQuants positive total {quantTotal}: {(viewTotal == quantTotal ? "equal" : "DIFFERENT")}");
        if (viewTotal != quantTotal)
        {
            failures.Add("StockBalances total differs");
        }

        report.AppendLine(failures.Count == 0 ? "All within target." : $"Over target: {failures.Count}");
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-reports.txt"), report.ToString(), Ct);

        Assert.True(movementFile > 90_000, report.ToString());
        Assert.Empty(failures);
    }

    private static string Ms(TimeSpan time) => time.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms";

    private static string S(TimeSpan time) => time.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + " s";

    private static void Line(StringBuilder report, List<string> failures, string line, TimeSpan time, double targetMs)
    {
        report.AppendLine(line);
        if (time.TotalMilliseconds > targetMs)
        {
            failures.Add(line);
        }
    }

    private static async Task<TimeSpan> MedianAsync(Func<Task> work)
    {
        await work();
        var times = new List<TimeSpan>(Runs);
        for (var i = 0; i < Runs; i++)
        {
            var clock = Stopwatch.StartNew();
            await work();
            times.Add(clock.Elapsed);
        }

        return times.Order().ElementAt(Runs / 2);
    }

    private static async Task<TimeSpan> TimeAsync(Func<Task> work)
    {
        var clock = Stopwatch.StartNew();
        await work();
        return clock.Elapsed;
    }

    private static async Task OkAsync(HttpClient client, string url)
    {
        using var response = await client.GetAsync(url, Ct);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{url}: {(int)response.StatusCode} {body}");
    }

    private static async Task ReverseAsync(HttpClient client, Guid movementId, Guid reasonId)
    {
        using var response = await client.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", new ReverseMovementRequest(reasonId, null), Ct);
        Assert.True(response.IsSuccessStatusCode, $"reverse: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
    }

    /// <summary>The file's data rows, the time and the largest rise of the process's working set while it was made (MB).</summary>
    private static async Task<(int Rows, TimeSpan Time, long MemoryMb)> ExportAsync(HttpClient client, string key, string query)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var baseline = process.WorkingSet64;
        var peak = baseline;
        using var stop = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                process.Refresh();
                peak = Math.Max(peak, process.WorkingSet64);
                try
                {
                    await Task.Delay(25, stop.Token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }, Ct);

        var clock = Stopwatch.StartNew();
        using var response = await client.GetAsync($"/api/excel/exports/{key}?{query}", Ct);
        var bytes = await response.Content.ReadAsByteArrayAsync(Ct);
        clock.Stop();
        await stop.CancelAsync();
        await sampler;
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {(int)response.StatusCode} {Encoding.UTF8.GetString(bytes)}");
        var rows = ExcelTestData.ReadSheet(bytes).Count - 1;
        return (rows, clock.Elapsed, (peak - baseline) / (1024 * 1024));
    }

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
    }

    private Task<T> SqlAsync<T>(string sql) =>
        InScopeAsync(s => s.GetRequiredService<InventoryDbContext>().Database.SqlQueryRaw<T>(sql).SingleAsync(Ct));

    private Task<bool> SnapshotOnAsync() =>
        SqlAsync<bool>("SELECT is_read_committed_snapshot_on AS [Value] FROM sys.databases WHERE name = DB_NAME()");

    private async Task<string> SizeAsync()
    {
        var cards = await SqlAsync<int>("SELECT COUNT(*) AS [Value] FROM catalog.Products");
        var positive = await SqlAsync<int>("SELECT COUNT(*) AS [Value] FROM inventory.StockQuants WHERE Quantity > 0");
        var zero = await SqlAsync<int>("SELECT COUNT(*) AS [Value] FROM inventory.StockQuants WHERE Quantity = 0");
        var movements = await SqlAsync<int>("SELECT COUNT(*) AS [Value] FROM inventory.StockMovements");
        var lines = await SqlAsync<int>("SELECT COUNT(*) AS [Value] FROM inventory.StockMovementLines");
        return $"{cards} cards, {positive} positive + {zero} zero balances, {movements} movements, {lines} ledger lines";
    }

    private async Task<(Guid Id, int Lines)> BusyProductAsync()
    {
        var row = await InScopeAsync(s => s.GetRequiredService<InventoryDbContext>().Database
            .SqlQueryRaw<ProductLines>("SELECT TOP 1 ProductId, COUNT(*) AS Lines FROM inventory.StockMovementLines GROUP BY ProductId HAVING COUNT(*) BETWEEN 10 AND 14 ORDER BY ProductId")
            .SingleAsync(Ct));
        return (row.ProductId, row.Lines);
    }

    private Task<Guid> BusyPartyAsync() =>
        SqlAsync<Guid>("SELECT TOP 1 PartyId AS [Value] FROM inventory.StockMovements WHERE PartyId IS NOT NULL GROUP BY PartyId ORDER BY COUNT(*) DESC");

    private Task<Guid> BusyUserAsync() =>
        SqlAsync<Guid>("SELECT TOP 1 CreatedBy AS [Value] FROM inventory.StockMovements WHERE CreatedBy IS NOT NULL GROUP BY CreatedBy ORDER BY COUNT(*) DESC");

    private Task<Guid> OpeningMovementAsync() =>
        SqlAsync<Guid>($"SELECT TOP 1 m.Id AS [Value] FROM inventory.StockMovements m WHERE m.Kind = {(int)MovementKind.OpeningBalance} AND (SELECT COUNT(*) FROM inventory.StockMovementLines l WHERE l.MovementId = m.Id) = {OpeningLines} ORDER BY m.CreatedAt");

    private async Task<(Guid Id, string Code)> ReservationAsync()
    {
        var row = await InScopeAsync(s => s.GetRequiredService<InventoryDbContext>().CustomerOrders.AsNoTracking()
            .Where(r => r.Code.StartsWith("AYR-9")).OrderBy(r => r.Code).Select(r => new { r.Id, r.Code }).FirstAsync(Ct));
        return (row.Id, row.Code);
    }

    private async Task<(decimal View, decimal Quants)> TotalsAsync() =>
        (await SqlAsync<decimal>("SELECT SUM(Quantity) AS [Value] FROM reporting.StockBalances"),
         await SqlAsync<decimal>("SELECT SUM(Quantity) AS [Value] FROM inventory.StockQuants WHERE Quantity > 0"));

    /// <summary>The Istanbul days from <paramref name="start"/> whose movement lines stay under <paramref name="limit"/>.</summary>
    private async Task<(DateOnly From, DateOnly To, int Lines)> WindowAsync(DateOnly start, int limit)
    {
        var days = await InScopeAsync(s => s.GetRequiredService<InventoryDbContext>().Database.SqlQueryRaw<DayLines>(
            "SELECT CAST(SWITCHOFFSET(m.CreatedAt, '+03:00') AS date) AS Day, COUNT(*) AS Lines " +
            "FROM inventory.StockMovements m JOIN inventory.StockMovementLines l ON l.MovementId = m.Id " +
            "GROUP BY CAST(SWITCHOFFSET(m.CreatedAt, '+03:00') AS date)").ToListAsync(Ct));
        var total = 0;
        var end = start;
        foreach (var day in days.Where(d => DateOnly.FromDateTime(d.Day) >= start).OrderBy(d => d.Day))
        {
            if (total + day.Lines > limit)
            {
                break;
            }

            total += day.Lines;
            end = DateOnly.FromDateTime(day.Day);
        }

        return (start, end, total);
    }

    private async Task AddShelvesAsync(Guid branchId, string prefix)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var companyId = await db.Bins.Where(b => b.BranchId == branchId).Select(b => b.CompanyId).FirstAsync(Ct);
        db.Bins.AddRange(Enumerable.Range(0, ShelvesPerLocation).Select(i =>
        {
            var code = $"{prefix}{i:0000}";
            return new Bin
            {
                Id = Guid.CreateVersion7(), CompanyId = companyId, BranchId = branchId, Code = code, SortKey = NaturalCode.SortKey(code),
                Kind = BinKind.Shelf, IsActive = true,
            };
        }));
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>Gives the first <paramref name="count"/> shelves starting with <paramref name="from"/> the codes Z01, Z02, … (the shelf letter filter).</summary>
    private async Task RenameShelvesAsync(Guid branchId, string from, string letter, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var bins = await db.Bins.Where(b => b.BranchId == branchId && b.Code.StartsWith(from)).OrderBy(b => b.Code).Take(count).ToListAsync(Ct);
        for (var i = 0; i < bins.Count; i++)
        {
            bins[i].Code = $"{letter}{i + 1:00}";
            bins[i].SortKey = NaturalCode.SortKey(bins[i].Code);
        }

        await db.SaveChangesAsync(Ct);
    }

    /// <summary>2,000 reservation headers (codes AYR-900001…) for the documents of the seeded reservation movements; half of them past their last day.</summary>
    private async Task AddReservationsAsync(StockWorld first, StockWorld second)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var companyId = await db.Bins.Where(b => b.BranchId == first.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        db.CustomerOrders.AddRange(Enumerable.Range(0, Reservations).Select(i => new CustomerOrder
        {
            Id = Guid.NewGuid(), Type = CustomerOrderType.Reservation, DocumentKind = DocumentKind.Reservation, CompanyId = companyId, Code = $"AYR-{900_001 + i}", BranchId = i % 2 == 0 ? first.Branch.Id : second.Branch.Id,
            PartyId = Guid.NewGuid(), ExpiresAt = i % 4 < 2 ? new DateOnly(2027, 1, 1) : new DateOnly(2026, 6, 1), CreatedAt = DateTimeOffset.UtcNow,
        }));
        await db.SaveChangesAsync(Ct);
    }

    /// <summary>
    /// The clones are copies of one card: gives every five of them an equivalence key of their own, and the category as many target
    /// months as leave part of the rows with something to buy.
    /// </summary>
    private async Task MakeBucketsAsync(Guid categoryId, Guid childId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await db.Database.ExecuteSqlAsync(
            $"""
            WITH cards AS (SELECT *, ROW_NUMBER() OVER (ORDER BY Id) / 5 AS bucket FROM catalog.Products WHERE CategoryId IN ({categoryId}, {childId}))
            UPDATE cards SET ParseStatus = {(int)ParseStatus.Parsed}, EquivalenceKey = CONCAT(bucket, '|MUHUR-2'), EquivalenceRootCategoryId = {categoryId};
            UPDATE catalog.Categories SET TargetMonths = 36 WHERE Id = {categoryId};
            """, Ct);
    }

    /// <summary>
    /// The balances and the ledger in raw SQL (StockBenchmark's way). Branch 0 is the first location (shelves K-A…),
    /// branch 1 the second (K-B…). A movement's lines all lie in its branch.
    /// </summary>
    private async Task FillAsync(StockWorld first, StockWorld second, Guid categoryId, Guid brandId, Guid childId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(20));
        var companyId = await db.Bins.Where(b => b.BranchId == first.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var none = Guid.Empty;
        var reservedA = first.Area(BinKind.Reserved).Id;
        var reservedB = second.Area(BinKind.Reserved).Id;
        var sql = $"""
            SET NOCOUNT ON;
            SELECT p.Id, ROW_NUMBER() OVER (ORDER BY p.Id) - 1 AS n INTO #p FROM catalog.Products p WHERE p.CategoryId = '{categoryId}';
            CREATE UNIQUE CLUSTERED INDEX IX_p ON #p (n);
            DECLARE @pc int = (SELECT COUNT(*) FROM #p);
            UPDATE catalog.Products SET BrandId = '{brandId}' WHERE Id IN (SELECT Id FROM #p WHERE n < 2000);
            UPDATE catalog.Products SET CategoryId = '{childId}' WHERE Id IN (SELECT Id FROM #p WHERE n >= 2000 AND n < 4000);
            SELECT b.Id, b.BranchId, ROW_NUMBER() OVER (ORDER BY b.Code) - 1 AS m INTO #b
                FROM inventory.Bins b WHERE b.Code LIKE 'K-%' AND b.BranchId IN ('{first.Branch.Id}', '{second.Branch.Id}');
            CREATE UNIQUE CLUSTERED INDEX IX_b ON #b (m);
            INSERT INTO inventory.Batches (Id, CompanyId, ProductId, ReceiptDate, SourceDocumentKind, SourceDocumentId, Fingerprint, CreatedAt)
                SELECT NEWID(), '{companyId}', p.Id, DATEADD(day, -(p.n % 300), '2026-11-01'), 0, '{none}', CAST(CRYPT_GEN_RANDOM(32) AS binary(32)), SYSDATETIMEOFFSET()
                FROM #p p;
            SELECT bt.Id, p.n INTO #bt FROM inventory.Batches bt JOIN #p p ON p.Id = bt.ProductId;
            CREATE UNIQUE CLUSTERED INDEX IX_bt ON #bt (n);

            -- 150,000 positive balances (three a card), 300 in BIG, 2,000 in Ayrılanlar under a reservation; 60,000 zero rows.
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), p.Id, b.Id, b.BranchId, 1, bt.Id, CASE k.k WHEN 1 THEN '{first.Open}' ELSE '{first.Boxed}' END, 0, '{none}',
                       CASE WHEN k.k >= 3 THEN 0 ELSE 5 END
                FROM #p p JOIN #bt bt ON bt.n = p.n CROSS JOIN (VALUES (0), (1), (2), (3), (4)) k(k) JOIN #b b ON b.m = (p.n * 7 + k.k * 677) % 2000
                WHERE k.k < 4 OR p.n < 9999;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), p.Id, '{first.Bin("BIG").Id}', '{first.Branch.Id}', 1, bt.Id, '{first.Boxed}', 0, '{none}', 2
                FROM #p p JOIN #bt bt ON bt.n = p.n WHERE p.n < 300;
            SELECT r.Id, r.BranchId, ROW_NUMBER() OVER (ORDER BY r.Code) - 1 AS i INTO #r FROM inventory.Reservations r WHERE r.Code LIKE 'AYR-9%';
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), p.Id, CASE WHEN r.BranchId = '{first.Branch.Id}' THEN '{reservedA}' ELSE '{reservedB}' END, r.BranchId, 4, bt.Id, '{first.Boxed}', 1, r.Id, 1
                FROM #p p JOIN #bt bt ON bt.n = p.n JOIN #r r ON r.i = p.n WHERE p.n < {Reservations};

            -- Six users, 500 parties, 1,000 counts.
            SELECT TOP (6) NEWID() AS Id, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i INTO #u FROM sys.all_objects;
            SELECT TOP (500) NEWID() AS Id, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i INTO #pt FROM sys.all_objects;
            SELECT TOP (1000) NEWID() AS Id, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i INTO #c FROM sys.all_objects a CROSS JOIN sys.all_objects b;

            -- 280,000 movements over 12 months: 40 % entries, 20 % sales, 20 % moves, 10 % reservations, 10 % count differences.
            SELECT NEWID() AS Id, x.n, CASE x.n % 10 WHEN 0 THEN 1 WHEN 1 THEN 1 WHEN 2 THEN 1 WHEN 3 THEN 1 WHEN 4 THEN 3 WHEN 5 THEN 3
                       WHEN 6 THEN 6 WHEN 7 THEN 6 WHEN 8 THEN 11 ELSE 14 END AS Kind, x.n % 2 AS br, 1 + x.n % 3 AS lc
                INTO #m
                FROM (SELECT TOP ({Movements}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b CROSS JOIN sys.all_objects c) x;
            CREATE UNIQUE CLUSTERED INDEX IX_m ON #m (n);
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, Reason, PartyId, DocumentKind, DocumentId, CreatedAt, CreatedBy, BranchId)
                SELECT m.Id, '{companyId}', m.Kind, CASE m.Kind WHEN 14 THEN 'Sayım farkı' ELSE NULL END,
                       CASE WHEN m.Kind = 11 OR (m.Kind = 3 AND m.n % 4 = 0) THEN pt.Id ELSE NULL END,
                       CASE m.Kind WHEN 11 THEN 1 WHEN 14 THEN 5 ELSE 0 END,
                       CASE m.Kind WHEN 11 THEN r.Id WHEN 14 THEN c.Id ELSE '{none}' END,
                       DATEADD(second, m.n * 112, CAST('2026-01-01T00:00:00+00:00' AS datetimeoffset)), u.Id,
                       CASE m.br WHEN 0 THEN '{first.Branch.Id}' ELSE '{second.Branch.Id}' END
                FROM #m m JOIN #u u ON u.i = m.n % 6 JOIN #pt pt ON pt.i = m.n % 500 JOIN #c c ON c.i = m.n % 1000
                JOIN #r r ON r.i = (m.n / 10 * 2 + m.br) % {Reservations};
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromBinId, FromConditionId, FromDocumentKind, FromDocumentId,
                 ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId, UnitPrice, PriceCurrency)
                SELECT NEWID(), m.Id, j.j + 1, p.Id, 1 + (m.n + j.j) % 4,
                       CASE WHEN m.Kind IN (3, 6, 11) OR (m.Kind = 14 AND j.j % 2 = 1) THEN b.Id END,
                       CASE WHEN m.Kind IN (3, 6, 11) OR (m.Kind = 14 AND j.j % 2 = 1) THEN '{first.Boxed}' END, 0, '{none}',
                       CASE WHEN m.Kind = 1 OR (m.Kind = 14 AND j.j % 2 = 0) THEN b.Id WHEN m.Kind = 6 THEN b2.Id
                            WHEN m.Kind = 11 THEN CASE m.br WHEN 0 THEN '{reservedA}' ELSE '{reservedB}' END END,
                       CASE WHEN m.Kind IN (1, 6, 11) OR (m.Kind = 14 AND j.j % 2 = 0) THEN '{first.Boxed}' END,
                       CASE m.Kind WHEN 11 THEN 1 ELSE 0 END, CASE m.Kind WHEN 11 THEN r.Id ELSE '{none}' END,
                       bt.Id, CASE m.Kind WHEN 1 THEN 10 + m.n % 50 WHEN 3 THEN 20 + m.n % 50 END, CASE WHEN m.Kind IN (1, 3) THEN 'TRY' END
                FROM #m m CROSS JOIN (VALUES (0), (1), (2)) j(j)
                JOIN #p p ON p.n = (m.n * 3 + j.j) % @pc JOIN #bt bt ON bt.n = p.n
                JOIN #b b ON b.m = m.br * 1000 + (p.n * 7 + j.j * 13) % 1000
                JOIN #b b2 ON b2.m = m.br * 1000 + (p.n * 7 + j.j * 13 + 500) % 1000
                JOIN #r r ON r.i = (m.n / 10 * 2 + m.br) % {Reservations}
                WHERE j.j < m.lc;

            -- 200 opening movements of 500 lines in the second location (20 imports of 10 parts), in January.
            SELECT NEWID() AS Id, x.n, x.n / 10 AS imp INTO #o
                FROM (SELECT TOP ({Openings}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS n FROM sys.all_objects) x;
            SELECT DISTINCT imp, NEWID() AS DocumentId INTO #oi FROM (SELECT DISTINCT imp FROM #o) i;
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, CreatedAt, CreatedBy, BranchId)
                SELECT o.Id, '{companyId}', 2, 6, oi.DocumentId, DATEADD(minute, o.n, CAST('2026-01-02T06:00:00+00:00' AS datetimeoffset)), u.Id, '{second.Branch.Id}'
                FROM #o o JOIN #oi oi ON oi.imp = o.imp JOIN #u u ON u.i = 0;
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromDocumentKind, FromDocumentId, ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId)
                SELECT NEWID(), o.Id, k.k + 1, p.Id, 1 + k.k % 9, 0, '{none}', b.Id, '{first.Boxed}', 0, '{none}', bt.Id
                FROM #o o CROSS JOIN (SELECT TOP ({OpeningLines}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS k FROM sys.all_objects) k
                JOIN #p p ON p.n = (o.n * {OpeningLines} + k.k) % @pc JOIN #bt bt ON bt.n = p.n JOIN #b b ON b.m = 1000 + (o.n * 7 + k.k) % 1000;

            -- 2,000 reversals of entries, an hour after each.
            SELECT NEWID() AS Id, m.Id AS Original, m.n, m.br INTO #rv FROM #m m WHERE m.n % 140 = 0;
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, Reason, DocumentKind, DocumentId, ReversesMovementId, CreatedAt, CreatedBy, BranchId)
                SELECT rv.Id, '{companyId}', 15, 'Yanlış girildi', 0, '{none}', rv.Original,
                       DATEADD(second, rv.n * 112 + 3600, CAST('2026-01-01T00:00:00+00:00' AS datetimeoffset)), u.Id,
                       CASE rv.br WHEN 0 THEN '{first.Branch.Id}' ELSE '{second.Branch.Id}' END
                FROM #rv rv JOIN #u u ON u.i = (rv.n + 1) % 6;
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromBinId, FromConditionId, FromDocumentKind, FromDocumentId, ToDocumentKind, ToDocumentId, BatchId)
                SELECT NEWID(), rv.Id, l.[LineNo], l.ProductId, l.Quantity, l.ToBinId, l.ToConditionId, 0, '{none}', 0, '{none}', l.BatchId
                FROM #rv rv JOIN inventory.StockMovementLines l ON l.MovementId = rv.Original;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    /// <summary>
    /// A slip for every sale, a quarter of them in USD: nine in ten of those got their rate alone afterwards, one in ten of these had
    /// its price corrected before. The lines are rewritten with their trigger off, which only a test may.
    /// </summary>
    private Task<string> SellAbroadAsync() => InScopeAsync(async services =>
    {
        var db = services.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        return await db.Database.SqlQueryRaw<string>("""
            SET NOCOUNT ON;
            SELECT m.Id, m.CompanyId, m.BranchId, COALESCE(m.PartyId, NEWID()) AS PartyId, m.CreatedAt, ROW_NUMBER() OVER (ORDER BY m.CreatedAt, m.Id) AS n
                INTO #s FROM inventory.StockMovements m WHERE m.Kind = 3;
            CREATE UNIQUE CLUSTERED INDEX IX_s ON #s (Id);
            DISABLE TRIGGER ALL ON inventory.StockMovementLines;
            UPDATE l SET PriceCurrency = 'USD' FROM inventory.StockMovementLines l JOIN #s s ON s.Id = l.MovementId WHERE s.n % 4 = 0;
            ENABLE TRIGGER ALL ON inventory.StockMovementLines;
            INSERT INTO inventory.DeliveryNotes (Id, CompanyId, Code, BranchId, PartyId, MovementId, CreatedAt)
                SELECT NEWID(), CompanyId, CONCAT('TF-', 900000 + n), BranchId, PartyId, Id, CreatedAt FROM #s;
            SELECT DISTINCT s.*, l.ProductId INTO #f FROM #s s JOIN inventory.StockMovementLines l ON l.MovementId = s.Id WHERE s.n % 4 = 0;
            INSERT INTO inventory.SalePriceCorrections (Id, CompanyId, MovementId, ProductId, Sequence, UnitPrice, Currency, CreatedAt)
                SELECT NEWID(), CompanyId, Id, ProductId, 1, 25, 'USD', CreatedAt FROM #f WHERE n / 4 % 10 = 1;
            INSERT INTO inventory.SalePriceCorrections (Id, CompanyId, MovementId, ProductId, Sequence, RateOnly, Currency, Rate, PreviousCurrency, CreatedAt)
                SELECT NEWID(), CompanyId, Id, ProductId, CASE WHEN n / 4 % 10 = 1 THEN 2 ELSE 1 END, 1, 'USD', 41.5, 'USD', CreatedAt FROM #f WHERE n / 4 % 10 <> 0;
            UPDATE STATISTICS inventory.SalePriceCorrections;
            SELECT CONCAT((SELECT COUNT(*) FROM inventory.DeliveryNotes), ' slips, ', (SELECT COUNT(*) FROM #f), ' foreign lines, ',
                (SELECT COUNT(*) FROM inventory.SalePriceCorrections WHERE RateOnly = 1), ' rates alone, ',
                (SELECT COUNT(*) FROM inventory.SalePriceCorrections WHERE RateOnly = 0), ' prices') AS [Value];
            """).AsAsyncEnumerable().SingleAsync(Ct);
    });

    /// <summary>The arrivals of a location (T2-06): <paramref name="count"/> transfers of one line taken over from the first location over the year.</summary>
    private async Task FillArrivalsAsync(StockWorld first, StockWorld receiving, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var companyId = await db.Bins.Where(b => b.BranchId == first.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var sql = $"""
            SET NOCOUNT ON;
            SELECT TOP ({count}) NEWID() AS Id, NEWID() AS TransferId, ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS n INTO #m
                FROM sys.all_objects a CROSS JOIN sys.all_objects b;
            SELECT TOP (1000) b.Id, b.ProductId, ROW_NUMBER() OVER (ORDER BY b.Id) - 1 AS n INTO #bt FROM inventory.Batches b;
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, CreatedAt, CreatedBy, BranchId, ToBranchId)
                SELECT m.Id, '{companyId}', 21, 3, m.TransferId, DATEADD(second, m.n * 10400, CAST('2026-01-01T00:00:30+00:00' AS datetimeoffset)),
                       '{first.AdminId}', '{first.Branch.Id}', '{receiving.Branch.Id}'
                FROM #m m;
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromBinId, FromConditionId, FromDocumentKind, FromDocumentId, ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId)
                SELECT NEWID(), m.Id, 1, bt.ProductId, 1, '{first.Area(BinKind.InTransit).Id}', '{first.Boxed}', 3, m.TransferId,
                       '{receiving.Area(BinKind.Incoming).Id}', '{first.Boxed}', 0, '{Guid.Empty}', bt.Id
                FROM #m m JOIN #bt bt ON bt.n = m.n % 1000;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    /// <summary>
    /// The small location's ledger: <paramref name="count"/> one-line receipts into its shelves over the year, so a reader
    /// of that location alone finds a page only after skipping most of the ledger (review 15, I-2).
    /// </summary>
    private async Task FillSmallAsync(StockWorld first, StockWorld small, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var companyId = await db.Bins.Where(b => b.BranchId == small.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var none = Guid.Empty;
        var sql = $"""
            SET NOCOUNT ON;
            SELECT b.Id, ROW_NUMBER() OVER (ORDER BY b.Code) - 1 AS m INTO #sb FROM inventory.Bins b WHERE b.BranchId = '{small.Branch.Id}' AND b.Kind = {(int)BinKind.Shelf};
            DECLARE @bc int = (SELECT COUNT(*) FROM #sb);
            SELECT TOP ({count}) NEWID() AS Id, bt.Id AS BatchId, bt.ProductId, ROW_NUMBER() OVER (ORDER BY bt.Id) - 1 AS n INTO #sm FROM inventory.Batches bt;
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, CreatedAt, CreatedBy, BranchId)
                SELECT m.Id, '{companyId}', 1, 0, '{none}', DATEADD(second, m.n * (31536000 / {count}), CAST('2026-01-01T00:00:00+00:00' AS datetimeoffset)), '{first.AdminId}', '{small.Branch.Id}'
                FROM #sm m;
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromDocumentKind, FromDocumentId, ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId)
                SELECT NEWID(), m.Id, 1, m.ProductId, 1, 0, '{none}', b.Id, '{first.Boxed}', 0, '{none}', m.BatchId
                FROM #sm m JOIN #sb b ON b.m = m.n % @bc;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private async Task<List<Guid>> ProductIdsAsync(Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products
            .Where(p => p.CategoryId == categoryId).OrderBy(p => p.InternalCode).Select(p => p.Id).ToListAsync(Ct);
    }

    private async Task<List<Guid>> ShelfIdsAsync(Guid branchId, string prefix)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins
            .Where(b => b.BranchId == branchId && b.Code.StartsWith(prefix)).OrderBy(b => b.Code).Select(b => b.Id).ToListAsync(Ct);
    }

    private sealed record ProductLines(Guid ProductId, int Lines);

    private sealed record DayLines(DateTime Day, int Lines);
}
