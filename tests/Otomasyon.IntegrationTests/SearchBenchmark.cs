using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The search at the size of the business (issue 08): 50,001 cards keyed by the default dictionary, a third of them with
/// stock, the index rebuilt from scratch, then each query of the mixed set 20 times over HTTP. Writes the timings to
/// <c>otomasyon-search.txt</c> in the temp folder. Explicit: it runs only when asked
/// (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*SearchBenchmark" --explicit only</c>).
/// </summary>
public sealed class SearchBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Runs = 20;

    private static readonly string[] Queries =
    [
        "6204 2RS", "6204 2R", "6204 ZZ C3", "6806", "7206BW", "22210 E", "ET-30206", "UCP 205", "6082RS", "17x1350", "B 1350 Li",
        "20x42x12", "6", "204", "rulman skf", "6206 2RS1", "6206", "61804 ZZ",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Fifty_thousand_cards_are_searched_within_the_budget()
    {
        var world = await StockWorld.CreateAsync(factory, true, "S-01");
        var admin = world.Admin;
        foreach (var brand in new[] { "SKF", "FAG", "NSK", "NTN", "Koyo", "Nachi", "ORS" })
        {
            await admin.BrandAsync(brand);
        }

        await admin.LoadDefaultsAsync(new(null, CreateMissingRoots: true));
        var categories = (await admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!;
        var setup = await admin.CreateSetupAsync();
        async Task CardAsync(string category, string designation, string? name = null) =>
            await admin.CreateProductAsync(new SaveProductRequest(
                categories.First(c => c.Name == category).Id, null, setup.Brand.Id, designation, name, setup.Unit.Id));
        foreach (var code in new[] { "6204-2RSH", "6204 ZZ C3", "6806", "61806", "6082RS", "6204-2RSL" })
        {
            await CardAsync("Sabit Bilyalı", code);
        }

        await CardAsync("Eğik Bilyalı", "7206BW");
        await CardAsync("Oynak Makaralı", "22210 E");
        await CardAsync("Konik Makaralı", "ET-30206");
        await CardAsync("Yataklı Rulman", "UCP 205", "Rulman SKF yataklı");
        var template = await admin.CreateProductAsync(new SaveProductRequest(
            categories.First(c => c.Name == "Sabit Bilyalı").Id, null, setup.Brand.Id, "6204 2RS C3", "Rulman SKF sabit", setup.Unit.Id));
        await EquivalenceRecomputeBenchmark.CloneAsync(factory, template.Id, await factory.VersionAsync());

        var setupClock = Stopwatch.StartNew();
        await NormalizeAndStockAsync(world, template.CategoryId);
        using (var recompute = await admin.PostAsync("/api/equivalence/recompute", null, Ct))
        {
            recompute.EnsureSuccessStatusCode();
        }

        await factory.RecomputeAsync();
        setupClock.Stop();

        var index = factory.Services.GetRequiredService<ICatalogSearchIndex>();
        await index.WaitIdleAsync();
        var memoryBefore = GC.GetTotalMemory(forceFullCollection: true);
        var build = Stopwatch.StartNew();
        await index.RebuildAsync(Ct);
        build.Stop();
        var memoryAfter = GC.GetTotalMemory(forceFullCollection: true);
        var cards = index.Read(d => d.CardCount);

        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"SEARCH benchmark: {cards} cards in the index, setup (stock + recompute) {setupClock.Elapsed.TotalSeconds:0.0} s");
        report.AppendLine(CultureInfo.InvariantCulture, $"Full index build: {build.Elapsed.TotalSeconds:0.00} s (target <= 10 s)");
        report.AppendLine(CultureInfo.InvariantCulture, $"Index memory (managed heap after the build minus before, approximate): {(memoryAfter - memoryBefore) / 1024.0 / 1024.0:0.0} MB (target <= 150 MB)");

        var allHttp = new List<double>();
        var allServer = new List<double>();
        foreach (var query in Queries)
        {
            var url = $"/api/search?q={Uri.EscapeDataString(query)}&branchId={world.Branch.Id}";
            await admin.GetFromJsonAsync<SearchResponse>(url, Ct);
            var http = new List<double>();
            var server = new List<double>();
            SearchResponse? last = null;
            for (var i = 0; i < Runs; i++)
            {
                var clock = Stopwatch.StartNew();
                last = (await admin.GetFromJsonAsync<SearchResponse>(url, Ct))!;
                http.Add(clock.Elapsed.TotalMilliseconds);
                server.Add(last.ElapsedMs);
            }

            allHttp.AddRange(http);
            allServer.AddRange(server);
            var largest = last!.Groups.SelectMany(g => g.Layers).Select(l => l.Total).DefaultIfEmpty(0).Max();
            report.AppendLine(CultureInfo.InvariantCulture,
                $"'{query}': {last.Kind}, {last.Groups.Count} groups, largest layer {largest}; HTTP p95 {P95(http):0.0} ms max {http.Max():0.0} ms; server p95 {P95(server):0} ms");
        }

        report.AppendLine(CultureInfo.InvariantCulture, $"ALL: HTTP p95 {P95(allHttp):0.0} ms, max {allHttp.Max():0.0} ms (target < 300 ms); server p95 {P95(allServer):0} ms (target <= 150 ms)");

        var big = (await admin.GetFromJsonAsync<SearchResponse>("/api/search?q=6206", Ct))!.Groups.SelectMany(g => g.Layers).MaxBy(l => l.Total)!;
        report.AppendLine(CultureInfo.InvariantCulture, $"Largest layer of '6206': {big.Layer} total {big.Total}, page {big.Cards.Count}, truncated {big.Truncated}");

        var ids = await IdsAsync(template.CategoryId, 500);
        var subscriber = (ICatalogChangeSubscriber)index;
        var one = await MedianAsync(20, () => subscriber.ProductsChangedAsync([ids[7]]));
        var batch = await MedianAsync(5, () => subscriber.ProductsChangedAsync(ids));
        report.AppendLine(CultureInfo.InvariantCulture, $"One card refreshed in the index: {one:0.0} ms (target <= 50 ms); 500 cards: {batch:0.0} ms (target <= 500 ms)");
        var list = await MedianAsync(10, () => admin.GetFromJsonAsync<List<ProductSummary>>("/api/products?q=6204", Ct));
        report.AppendLine(CultureInfo.InvariantCulture, $"Management list /api/products?q=6204 (SQL): {list:0.0} ms (300 ms would move it onto the index)");

        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-search.txt"), report.ToString(), Ct);

        Assert.True(cards > EquivalenceRecomputeBenchmark.CardCount, report.ToString());
        Assert.True(big.Total > SearchEngine.DefaultTake && big.Cards.Count == SearchEngine.DefaultTake, report.ToString());
        Assert.True(build.Elapsed <= TimeSpan.FromSeconds(10), report.ToString());
        Assert.True(P95(allHttp) < 300, report.ToString());
        Assert.True(P95(allServer) <= 150, report.ToString());
        Assert.True(one <= 50 && batch <= 500, report.ToString());
    }

    private static double P95(List<double> values) => values.Order().ElementAt((int)Math.Ceiling(values.Count * 0.95) - 1);

    private static async Task<double> MedianAsync(int runs, Func<Task> work)
    {
        await work();
        var times = new List<double>(runs);
        for (var i = 0; i < runs; i++)
        {
            var clock = Stopwatch.StartNew();
            await work();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        return times.Order().ElementAt(runs / 2);
    }

    /// <summary>Gives the clones a normalized full code and puts a batch and one balance on every third of them.</summary>
    private async Task NormalizeAndStockAsync(StockWorld world, Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var catalog = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        catalog.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        await catalog.Database.ExecuteSqlRawAsync(
            "UPDATE catalog.Products SET NormalizedDesignation = REPLACE(REPLACE(Designation, ' ', ''), '-', '') WHERE InternalCode LIKE 'BENCH-%'", Ct);

        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var companyId = await db.Bins.Where(b => b.BranchId == world.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var none = Guid.Empty;
        var sql = $"""
            SET NOCOUNT ON;
            SELECT p.Id, ROW_NUMBER() OVER (ORDER BY p.Id) - 1 AS n INTO #p FROM catalog.Products p WHERE p.CategoryId = '{categoryId}';
            DELETE FROM #p WHERE n % 3 <> 0;
            INSERT INTO inventory.Batches (Id, CompanyId, ProductId, ReceiptDate, SourceDocumentKind, SourceDocumentId, Fingerprint, CreatedAt)
                SELECT NEWID(), '{companyId}', p.Id, '2026-11-01', 0, '{none}', CAST(CRYPT_GEN_RANDOM(32) AS binary(32)), SYSDATETIMEOFFSET() FROM #p p;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), bt.ProductId, '{world.Bin("S-01").Id}', '{world.Branch.Id}', 1, bt.Id, '{world.Boxed}', 0, '{none}', 4
                FROM inventory.Batches bt JOIN #p p ON p.Id = bt.ProductId;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private async Task<List<Guid>> IdsAsync(Guid categoryId, int count)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<CatalogDbContext>().Products
            .Where(p => p.CategoryId == categoryId).OrderBy(p => p.InternalCode).Take(count).Select(p => p.Id).ToListAsync(Ct);
    }
}
