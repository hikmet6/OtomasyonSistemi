using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Inventory;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock reads and writes at the size of the business (issue 10): 50,001 cards with three balances each, two
/// locations with 1,000 shelves each, 400,000 ledger lines. Writes the timings to <c>otomasyon-stock.txt</c> in the temp
/// folder. Explicit: it runs only when asked
/// (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*StockBenchmark" --explicit only</c>).
/// </summary>
public sealed class StockBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int ShelvesPerLocation = 1_000;
    private const int Movements = 100_000;
    private const int OpeningLines = 60_000;
    private const int OpeningChunk = 500;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task The_stock_reads_and_writes_stay_within_their_budgets()
    {
        var first = await StockWorld.CreateAsync(factory, true, "BIG");
        var second = await StockWorld.CreateAsync(factory, true);
        var template = await first.BearingAsync("6204 2RS C3");
        await EquivalenceRecomputeBenchmark.CloneAsync(factory, template.Id, await factory.VersionAsync());
        var setup = Stopwatch.StartNew();
        await AddShelvesAsync(first.Branch.Id, "K-A");
        await AddShelvesAsync(second.Branch.Id, "K-B");
        await FillAsync(first, second, template.CategoryId);
        setup.Stop();
        var productIds = await ProductIdsAsync(template.CategoryId);
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"STOCK benchmark: {productIds.Count} cards, setup {setup.Elapsed.TotalSeconds:0.0} s");

        // Reads.
        var hundred = productIds.Take(100).ToList();
        var thousand = productIds.Skip(1000).Take(1000).ToList();
        var availability100 = await MedianAsync(20, () => AsAdminAsync(first, s => s.GetRequiredService<IStockAvailability>().GetAsync(hundred, Ct)));
        var availability1000 = await MedianAsync(10, () => AsAdminAsync(first, s => s.GetRequiredService<IStockAvailability>().GetAsync(thousand, Ct)));
        var contents = await MedianAsync(20, () => first.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{first.Bin("BIG").Id}/contents?take=500", Ct));
        var bigRows = (await first.Admin.GetFromJsonAsync<BinContents>($"/api/stock/bins/{first.Bin("BIG").Id}/contents?take=500", Ct))!.Total;
        var detail = await MedianAsync(20, () => first.Admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{productIds[42]}", Ct));
        var shelf = (await ShelfIdsAsync(first.Branch.Id))[7];
        var hasStock = await MedianAsync(50, () => InScopeAsync(s => s.GetRequiredService<IBinUsage>().HasStockAsync(shelf, Ct)));
        var hasMovements = await MedianAsync(50, () => InScopeAsync(s => s.GetRequiredService<IBinUsage>().HasMovementsAsync(shelf, Ct)));
        var usage = await MedianAsync(50, () => InScopeAsync(s => s.GetRequiredService<IStockUsage>().HasStockOrMovementsAsync(productIds[4242], Ct)));
        Assert.Contains(productIds[42], (await AsAdminAsync(first, s => s.GetRequiredService<IStockAvailability>().GetAsync([productIds[42]], Ct))).Keys);

        // A card on twenty shelves: single picked exits, then sixteen at once.
        var spread = await first.BearingAsync();
        var shelves = await ShelfIdsAsync(first.Branch.Id);
        for (var i = 0; i < 20; i++)
        {
            await first.PostedAsync(new PostingRequest(MovementKind.Receipt,
                [new PostingLine(spread.Id, 100, To: new StockTarget(shelves[i * 37]), Batch: first.Bought(new DateOnly(2026, 1, 1).AddDays(i)))]));
        }

        var exit = new PostingRequest(MovementKind.Sale, [StockWorld.Out(spread.Id, 1, branchId: first.Branch.Id)]);
        await first.PostedAsync(exit);
        var exits = new List<TimeSpan>();
        for (var i = 0; i < 50; i++)
        {
            var clock = Stopwatch.StartNew();
            await first.PostedAsync(exit);
            exits.Add(clock.Elapsed);
        }

        var p95 = exits.Order().ElementAt((int)Math.Ceiling(exits.Count * 0.95) - 1);
        var together = Stopwatch.StartNew();
        var outcomes = await StartLine.RunAsync(16, _ => first.PostAsync(exit));
        together.Stop();
        Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));

        // The opening import: 60,000 lines in parts of 500.
        var openingShelves = await ShelfIdsAsync(second.Branch.Id);
        var import = Guid.NewGuid();
        var opening = Stopwatch.StartNew();
        for (var part = 0; part < OpeningLines / OpeningChunk; part++)
        {
            var lines = Enumerable.Range(part * OpeningChunk, OpeningChunk).Select(i => new PostingLine(
                productIds[i % productIds.Count], 1 + (i % 9), To: new StockTarget(openingShelves[i % openingShelves.Count]),
                Batch: new NewBatch(new DateOnly(2026, 10, 1)))).ToList();
            await second.PostedAsync(new PostingRequest(
                MovementKind.OpeningBalance, lines, $"bench-{import:N}-{part}", Document: new DocumentRef(DocumentKind.OpeningImport, import)));
        }

        opening.Stop();

        report.AppendLine(CultureInfo.InvariantCulture, $"IStockAvailability 100 cards: {Ms(availability100)} (target <= 30 ms)");
        report.AppendLine(CultureInfo.InvariantCulture, $"IStockAvailability 1000 cards: {Ms(availability1000)} (target <= 150 ms)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Bin contents ({bigRows} rows, HTTP): {Ms(contents)} (target <= 50 ms)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Product detail (HTTP): {Ms(detail)} (target <= 30 ms)");
        report.AppendLine(CultureInfo.InvariantCulture, $"HasStockAsync: {Ms(hasStock)}; HasMovementsAsync: {Ms(hasMovements)}; IStockUsage: {Ms(usage)} (target <= 5 ms each)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Picked exit over 20 balances, p95 of 50: {Ms(p95)} (target <= 50 ms)");
        report.AppendLine(CultureInfo.InvariantCulture, $"16 exits at once: {Ms(together.Elapsed)} (target <= 1 s)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Opening import {OpeningLines} lines in parts of {OpeningChunk}: {opening.Elapsed.TotalSeconds:0.0} s (target <= 120 s)");
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-stock.txt"), report.ToString(), Ct);

        Assert.Equal(300, bigRows);
        Assert.True(availability100 <= TimeSpan.FromMilliseconds(30), report.ToString());
        Assert.True(availability1000 <= TimeSpan.FromMilliseconds(150), report.ToString());
        Assert.True(contents <= TimeSpan.FromMilliseconds(50), report.ToString());
        Assert.True(detail <= TimeSpan.FromMilliseconds(30), report.ToString());
        Assert.True(new[] { hasStock, hasMovements, usage }.Max() <= TimeSpan.FromMilliseconds(5), report.ToString());
        Assert.True(p95 <= TimeSpan.FromMilliseconds(50), report.ToString());
        Assert.True(together.Elapsed <= TimeSpan.FromSeconds(1), report.ToString());
        Assert.True(opening.Elapsed <= TimeSpan.FromSeconds(120), report.ToString());
    }

    private static string Ms(TimeSpan time) => time.TotalMilliseconds.ToString("0.0", CultureInfo.InvariantCulture) + " ms";

    private static async Task<TimeSpan> MedianAsync<T>(int runs, Func<Task<T>> work)
    {
        await work();
        var times = new List<TimeSpan>(runs);
        for (var i = 0; i < runs; i++)
        {
            var clock = Stopwatch.StartNew();
            await work();
            times.Add(clock.Elapsed);
        }

        return times.Order().ElementAt(runs / 2);
    }

    private Task<T> AsAdminAsync<T>(StockWorld world, Func<IServiceProvider, Task<T>> work) => AsUser.RunAsync(factory, world.AdminId, work);

    private async Task<T> InScopeAsync<T>(Func<IServiceProvider, Task<T>> work)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider);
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

    /// <summary>A batch per card, three balances per card over the 2,000 shelves, 300 balances in BIG, and 100,000 movements of four lines.</summary>
    private async Task FillAsync(StockWorld first, StockWorld second, Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        var companyId = await db.Bins.Where(b => b.BranchId == first.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var none = Guid.Empty;
        var sql = $"""
            SET NOCOUNT ON;
            SELECT p.Id, ROW_NUMBER() OVER (ORDER BY p.Id) - 1 AS n INTO #p FROM catalog.Products p WHERE p.CategoryId = '{categoryId}';
            DECLARE @pc int = (SELECT COUNT(*) FROM #p);
            SELECT b.Id, b.BranchId, b.Kind, ROW_NUMBER() OVER (ORDER BY b.Code) - 1 AS m INTO #b
                FROM inventory.Bins b WHERE b.Code LIKE 'K-%' AND b.BranchId IN ('{first.Branch.Id}', '{second.Branch.Id}');
            INSERT INTO inventory.Batches (Id, CompanyId, ProductId, ReceiptDate, SourceDocumentKind, SourceDocumentId, Fingerprint, CreatedAt)
                SELECT NEWID(), '{companyId}', p.Id, DATEADD(day, -(p.n % 300), '2026-11-01'), 0, '{none}', CAST(CRYPT_GEN_RANDOM(32) AS binary(32)), SYSDATETIMEOFFSET()
                FROM #p p;
            SELECT bt.Id, bt.ProductId INTO #bt FROM inventory.Batches bt JOIN #p p ON p.Id = bt.ProductId;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), p.Id, b.Id, b.BranchId, b.Kind, bt.Id, CASE k.k WHEN 1 THEN '{first.Open}' ELSE '{first.Boxed}' END, 0, '{none}', 5
                FROM #p p JOIN #bt bt ON bt.ProductId = p.Id CROSS JOIN (VALUES (0), (1), (2)) k(k) JOIN #b b ON b.m = (p.n * 7 + k.k * 677) % 2000;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), p.Id, '{first.Bin("BIG").Id}', '{first.Branch.Id}', 1, bt.Id, '{first.Boxed}', 0, '{none}', 2
                FROM #p p JOIN #bt bt ON bt.ProductId = p.Id WHERE p.n < 300;
            SELECT NEWID() AS Id, x.n INTO #m
                FROM (SELECT TOP ({Movements}) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) x;
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, CreatedAt)
                SELECT Id, '{companyId}', 1, 0, '{none}', DATEADD(second, n, '2026-01-01') FROM #m;
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromDocumentKind, FromDocumentId, ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId)
                SELECT NEWID(), m.Id, j.j + 1, p.Id, 1, 0, '{none}', b.Id, '{first.Boxed}', 0, '{none}', bt.Id
                FROM #m m CROSS JOIN (VALUES (0), (1), (2), (3)) j(j)
                JOIN #p p ON p.n = (m.n * 4 + j.j) % @pc JOIN #bt bt ON bt.ProductId = p.Id JOIN #b b ON b.m = (p.n * 7) % 2000;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private async Task<List<Guid>> ProductIdsAsync(Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products
            .Where(p => p.CategoryId == categoryId).OrderBy(p => p.InternalCode).Select(p => p.Id).ToListAsync(Ct);
    }

    private async Task<List<Guid>> ShelfIdsAsync(Guid branchId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins
            .Where(b => b.BranchId == branchId && b.Code.StartsWith("K-")).OrderBy(b => b.Code).Select(b => b.Id).ToListAsync(Ct);
    }
}
