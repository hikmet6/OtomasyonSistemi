using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Issue 13's measurements (step 12, extended in the fix round): a 50,000-card file with two barcodes and a supplier per
/// card and one card in ten of a new brand, through the HTTP import (a mixed file with 2% invalid rows and
/// 2% repeated keys, then a clean file: dry run and write; then an update-mode run changing one card in ten), the
/// background recompute after the first write, the search index drift
/// check over those cards (08 R3), and issue 12's three unmeasured limits (uncounted bins at 1000 bins, the review of a
/// 500-line count, its approval as one movement). Writes the numbers to <c>otomasyon-excel.txt</c> in the temp folder.
/// Explicit (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*ExcelImportBenchmark" --explicit only</c>);
/// it runs on the test's own LocalDB database, never the development one.
/// </summary>
public sealed class ExcelImportBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    public const int Cards = 50_000;

    private static readonly string[] Brands = ["SKF", "FAG", "NSK", "NTN", "Koyo", "Nachi", "ORS"];

    private static readonly string[] Suffixes =
        ["", "2RS", "ZZ", "C3", "2RS C3", "ZZ C3", "2RSH", "2Z", "RS", "Z", "N", "NR", "2RS1", "2RSR", "ZZ C4", "C4", "2RS1 C3", "ZNR"];

    private static readonly string[] Headers = ["Marka", "Kategori", "Tam kod", "Ad", "Birim", "Barkodlar", "Tercih edilen tedarikçi"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task Fifty_thousand_cards_are_imported_within_the_budget()
    {
        var world = await StockWorld.CreateAsync(factory, true, "X-01", "X-02", "X-03");
        using var admin = factory.CreateClient();
        admin.Timeout = TimeSpan.FromMinutes(15);
        (await admin.PostAsJsonAsync("/api/auth/login", new LoginRequest(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct))
            .EnsureSuccessStatusCode();
        foreach (var brand in Brands)
        {
            await admin.CreateBrandAsync(brand);
        }

        var category = await admin.CreateCategoryAsync();
        var suppliers = new List<string>();
        for (var i = 1; i <= 3; i++)
        {
            using var created = await admin.PostAsJsonAsync(
                "/api/parties", new Otomasyon.Modules.Parties.Contracts.SavePartyRequest($"Kıyas Tedarikçi {i}", Otomasyon.Modules.Parties.Contracts.PartyKind.Company, IsSupplier: true), Ct);
            suppliers.Add((await created.Content.ReadFromJsonAsync<Otomasyon.Modules.Parties.Contracts.PartySummary>(Ct))!.Code);
        }

        // A realistic file (fix round, engine I-4): two barcodes and a supplier on every card, one card in ten of a brand
        // that does not exist yet (opened by the write, S2).
        var rows = new List<string[]>(Cards);
        for (var number = 0; rows.Count < Cards; number++)
        {
            foreach (var suffix in Suffixes)
            {
                foreach (var brand in Brands)
                {
                    var i = rows.Count;
                    var designation = $"6{number:000}" + (suffix.Length > 0 ? " " + suffix : string.Empty);
                    rows.Add([i % 10 == 3 ? $"Kıyas Yeni Marka {i / 10 % 5}" : brand, category.Name, designation, "Sabit bilyalı rulman " + designation,
                        world.Piece.Name, $"869{i:0000000000};870{i:0000000000}", suppliers[i % suppliers.Count]]);
                }
            }
        }

        rows.RemoveRange(Cards, rows.Count - Cards);
        var clean = ExcelTestData.Xlsx(Headers, [.. rows]);
        var mixedRows = rows.Select((row, i) => i % 50 == 7 ? [.. row[..4], "Yok Böyle Birim", .. row[5..]] : i % 50 == 31 ? rows[i - 1] : row).ToArray();
        var mixed = ExcelTestData.Xlsx(Headers, mixedRows);

        // Update mode over the written cards: every tenth card gets a new name and a third barcode, the rest stay the same.
        var updateRows = rows.Select((row, i) => i % 10 == 0
            ? [row[0], row[1], row[2], row[3] + " (güncel)", row[4], row[5] + $";871{i:0000000000}", row[6]]
            : row).ToArray();
        var update = ExcelTestData.Xlsx(Headers, updateRows);

        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"EXCEL benchmark: {Cards} cards with 2 barcodes and a supplier each, 10% of an unknown brand; clean file {clean.Length / 1024} KB, mixed file {mixed.Length / 1024} KB, update file {update.Length / 1024} KB");

        var clock = Stopwatch.StartNew();
        var mixedRun = await admin.TryAsync("urun-kartlari", mixed);
        var mixedSeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Mixed dry run: {mixedSeconds:0.0} s; new {mixedRun.Created}, invalid {mixedRun.Invalid} (issues {mixedRun.TotalIssues}), notes: {string.Join(" | ", mixedRun.Notes)}");

        clock.Restart();
        var dryRun = await admin.TryAsync("urun-kartlari", clean);
        var drySeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture, $"Clean dry run: {drySeconds:0.0} s (target <= 60 s); new {dryRun.Created}, invalid {dryRun.Invalid}");

        clock.Restart();
        using var upload = ExcelTestData.Upload(clean);
        using var response = await admin.PostAsync($"/api/excel/imports/urun-kartlari?commit=true&expectedHash={dryRun.FileHash}", upload, Ct);
        var written = (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        var writeSeconds = clock.Elapsed.TotalSeconds;
        var peak = Process.GetCurrentProcess().PeakWorkingSet64 / 1024.0 / 1024.0;
        var parts = (Cards + 499) / 500;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Write: {writeSeconds:0.0} s (target <= 180 s); committed {written.Committed}, created {written.Created}, {parts} parts, {writeSeconds * 1000 / parts:0} ms per part; peak working set {peak:0} MB (test process, server in-process)");

        clock.Restart();
        var recomputed = await factory.RecomputeAsync();
        var status = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Background recompute after the write: {clock.Elapsed.TotalSeconds:0.0} s ({recomputed} cards), then pending {status.PendingCards}");

        // "Var olanı da güncelle" over the 50,000 written cards: 5,000 changed, 45,000 the same.
        clock.Restart();
        var updateDry = await admin.TryAsync("urun-kartlari", update, "&mode=update");
        var updateDrySeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        using var updateUpload = ExcelTestData.Upload(update);
        using var updateResponse = await admin.PostAsync(
            $"/api/excel/imports/urun-kartlari?commit=true&mode=update&expectedHash={updateDry.FileHash}", updateUpload, Ct);
        var updated = (await updateResponse.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        var updateWriteSeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Update mode: dry run {updateDrySeconds:0.0} s (update {updateDry.Updated}, same {updateDry.Unchanged}, invalid {updateDry.Invalid}); write {updateWriteSeconds:0.0} s (updated {updated.Updated}, committed {updated.Committed})");

        // The export of the 50,000 cards (target <= 30 s, <= 500 MB).
        GC.Collect();
        var baseline = GC.GetTotalMemory(forceFullCollection: true);
        var highest = baseline;
        using var sampling = new CancellationTokenSource();
        var sampler = Task.Run(async () =>
        {
            while (!sampling.IsCancellationRequested)
            {
                highest = Math.Max(highest, GC.GetTotalMemory(forceFullCollection: false));
                await Task.Delay(20, CancellationToken.None);
            }
        }, CancellationToken.None);
        clock.Restart();
        var exported = await admin.GetByteArrayAsync($"/api/excel/exports/urun-kartlari?categoryId={category.Id}", Ct);
        var exportSeconds = clock.Elapsed.TotalSeconds;
        await sampling.CancelAsync();
        await sampler;
        var exportAllocated = (highest - baseline) / 1024.0 / 1024.0;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"Export of {Cards} cards: {exportSeconds:0.0} s (target <= 30 s), file {exported.Length / 1024} KB, {exportAllocated:0} MB managed heap growth at the highest sample (target <= 500 MB peak)");

        // 08 R3: the drift check over the imported cards: the whole check and the part under the index's read lock.
        // Tens of thousands of base codes for the drift check: 25,000 more written straight to the table.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var companyId = await db.Categories.Where(c => c.Id == category.Id).Select(c => c.CompanyId).SingleAsync(Ct);
            db.BaseCodes.AddRange(Enumerable.Range(0, 25_000).Select(i => new BaseCode
            {
                Id = Guid.CreateVersion7(), CompanyId = companyId, CategoryId = category.Id, Code = $"BK{i:00000}", CanonicalCode = $"BK{i:00000}",
            }));
            await db.SaveChangesAsync(Ct);
        }

        var index = factory.Services.GetRequiredService<ICatalogSearchIndex>();
        await index.WaitIdleAsync();
        await index.RebuildAsync(Ct);
        clock.Restart();
        var drifted = await index.CheckDriftAsync(Ct);
        var driftMs = clock.Elapsed.TotalMilliseconds;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            var definitions = await SearchIndexLoader.AllDefinitionsAsync(db, index.Read(d => d.Dictionary), Ct);
            var bases = await SearchIndexLoader.BasesAsync(db, null, Ct);
            var locked = new List<double>();
            for (var i = 0; i < 5; i++)
            {
                clock.Restart();
                index.Read(d => d.SameDefinitions(definitions, bases));
                locked.Add(clock.Elapsed.TotalMilliseconds);
            }

            report.AppendLine(CultureInfo.InvariantCulture,
                $"08 R3 drift check: whole {driftMs:0} ms (drifted {drifted}); under the read lock median {locked.Order().ElementAt(2):0.0} ms, max {locked.Max():0.0} ms (target <= 500 ms); {index.Read(d => d.CardCount)} cards, {bases.Count} base codes");
        }

        // Issue 12's limits: 1000 shelves through the bin template, then the uncounted list, a 500-line review and its approval.
        var shelves = Enumerable.Range(1, 1000).Select(i => (string[])[world.Branch.Code, $"B{i:0000}", ""]).ToArray();
        var bins = await admin.ImportAsync("raflar", ExcelTestData.Xlsx(["Lokasyon kodu", "Raf kodu", "Not"], shelves));
        var uncounted = await MedianAsync(10, () => admin.UncountedAsync(world.Branch.Id));
        report.AppendLine(CultureInfo.InvariantCulture, $"12 uncounted shelves at {bins.Created + 3} shelves: median {uncounted:0.0} ms (target <= 100 ms)");

        List<Guid> ids;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
            ids = await db.Products.AsNoTracking().Where(p => p.CategoryId == category.Id).OrderBy(p => p.InternalCode).Select(p => p.Id)
                .Take(CountLimits.MaxLines).ToListAsync(Ct);
        }

        var count = await admin.StartedAsync(world.Bin("X-01").Id);
        await admin.CountedAsync(count.Header.Id, [.. ids.Select(id => CountTestData.Pile(id, 2))]);
        await admin.SubmittedAsync(count.Header.Id);
        var review = await MedianAsync(10, () => admin.ReviewAsync(count.Header.Id));
        var stamp = (await admin.ReviewAsync(count.Header.Id)).Stamp;
        var reason = await admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        clock.Restart();
        var approved = await admin.ApprovedAsync(count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), stamp, reason.Id));
        var approveMs = clock.Elapsed.TotalMilliseconds;
        report.AppendLine(CultureInfo.InvariantCulture, $"12 review of a {ids.Count}-line count: median {review:0.0} ms (target <= 100 ms)");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"12 approval of {approved.ShortageCount + approved.SurplusCount} differences: {approveMs:0} ms, one movement {approved.MovementId is not null}");

        // 08 R1: GetStockedAsync over 60,000 stock rows (every imported card on X-02, every fifth also on X-03).
        await SeedStockAsync(world, category.Id);
        // GetStockedAsync needs the request's user, so its query is timed as it is written there, and a search whose
        // text layer holds all 50,000 cards (more than 2000 candidates: the GetStockedAsync path) is timed over HTTP.
        var branches = new List<Guid> { world.Branch.Id };
        var stocked = await MedianAsync(10, async () =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            var rows = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants.AsNoTracking()
                .Where(q => branches.Contains(q.BranchId) && q.Quantity > 0 && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
                .Select(q => new { q.ProductId, q.BranchId }).Distinct().ToListAsync(Ct);
            return rows.Select(r => r.ProductId).ToHashSet();
        });
        var search = await MedianAsync(10, () => admin.GetStringAsync($"/api/search?q=sabit%20bilyal%C4%B1&branchId={world.Branch.Id}", Ct));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var quants = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants.CountAsync(Ct);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"08 R1 GetStockedAsync query at {quants} stock rows: median {stocked:0.0} ms (target <= 150 ms); search 'sabit bilyalı' (50,000-card text layer) over HTTP: median {search:0.0} ms");
        }

        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-excel.txt"), report.ToString(), Ct);

        Assert.Equal(Cards * 2 / 50, mixedRun.Invalid);
        Assert.Equal(0, dryRun.Invalid);
        Assert.True(written.Committed && written.Created == Cards, report.ToString());
        Assert.True(drySeconds <= 60, report.ToString());
        Assert.True(writeSeconds <= 180, report.ToString());
        Assert.True(updated.Committed && updated.Updated == Cards / 10, report.ToString());
        Assert.True(updateDrySeconds <= 60 && updateWriteSeconds <= 180, report.ToString());
    }

    private async Task SeedStockAsync(StockWorld world, Guid categoryId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(5));
        var companyId = await db.Bins.Where(b => b.BranchId == world.Branch.Id).Select(b => b.CompanyId).FirstAsync(Ct);
        var none = Guid.Empty;
        var sql = $"""
            SET NOCOUNT ON;
            SELECT p.Id, ROW_NUMBER() OVER (ORDER BY p.Id) - 1 AS n INTO #p FROM catalog.Products p WHERE p.CategoryId = '{categoryId}';
            INSERT INTO inventory.Batches (Id, CompanyId, ProductId, ReceiptDate, SourceDocumentKind, SourceDocumentId, Fingerprint, CreatedAt)
                SELECT NEWID(), '{companyId}', p.Id, '2026-11-01', 0, '{none}', CAST(CRYPT_GEN_RANDOM(32) AS binary(32)), SYSDATETIMEOFFSET() FROM #p p;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), bt.ProductId, '{world.Bin("X-02").Id}', '{world.Branch.Id}', 1, bt.Id, '{world.Boxed}', 0, '{none}', 4
                FROM inventory.Batches bt JOIN #p p ON p.Id = bt.ProductId;
            INSERT INTO inventory.StockQuants (Id, ProductId, BinId, BranchId, BinKind, BatchId, ConditionId, DocumentKind, DocumentId, Quantity)
                SELECT NEWID(), bt.ProductId, '{world.Bin("X-03").Id}', '{world.Branch.Id}', 1, bt.Id, '{world.Boxed}', 0, '{none}', 2
                FROM inventory.Batches bt JOIN #p p ON p.Id = bt.ProductId WHERE p.n % 5 = 0;
            """;
        await db.Database.ExecuteSqlRawAsync(sql, Ct);
    }

    private static async Task<double> MedianAsync<T>(int runs, Func<Task<T>> call)
    {
        await call();
        var times = new List<double>();
        for (var i = 0; i < runs; i++)
        {
            var clock = Stopwatch.StartNew();
            await call();
            times.Add(clock.Elapsed.TotalMilliseconds);
        }

        return times.Order().ElementAt(runs / 2);
    }
}
