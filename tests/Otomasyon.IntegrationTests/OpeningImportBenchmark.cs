using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Json;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Issue 14's measurements (step 10): a 60,000-row opening file over two locations, (A) with 50,000 new cards and about
/// 2,000 new shelves opened by the file itself, (B) over 50,000 cards written first with the card template. Each: a dry
/// run of a mixed file (2% invalid rows) and of the clean one, the write (time per 500-row part, peak memory, ledger
/// lines = file rows), the background equivalence recompute, and the same file uploaded again (all "Aynı"). Writes the
/// numbers to <c>otomasyon-opening-A.txt</c> / <c>-B.txt</c> in the temp folder. Explicit; run each scenario in its own process (filter by method) so the peak working set is its own
/// (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*OpeningImportBenchmark" --explicit only</c>);
/// it runs on the test's own LocalDB database, never the development one. <see cref="WriteBrowserSampleFiles"/> writes
/// the small files of the browser acceptance (task 14, D-2 to D-8).
/// </summary>
public sealed class OpeningImportBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    public const int Rows = 60_000;
    public const int Cards = 50_000;

    private const string Key = "acilis-stogu";

    private static readonly string[] Brands = ["SKF", "FAG", "NSK", "NTN", "Koyo", "Nachi", "ORS"];

    private static readonly string[] Conditions = ["Kutulu", "Açık", "Poşetli", ""];

    private static readonly string[] Headers =
        ["Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    private static string Day(DateOnly date) => date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);

    /// <summary>Scenario A: the file opens its 50,000 cards and 2,000 shelves. Run alone: the peak working set is the process's.</summary>
    [Fact(Explicit = true)]
    public Task Sixty_thousand_opening_rows_with_new_cards_are_imported_within_the_budget() =>
        RunAsync("A", cardsExist: false, dryTarget: 60, writeTarget: 180);

    /// <summary>Scenario B: 50,000 cards exist (written by the card template first); the file opens only shelves and stock.</summary>
    [Fact(Explicit = true)]
    public Task Sixty_thousand_opening_rows_over_existing_cards_are_imported_within_the_budget() =>
        RunAsync("B", cardsExist: true, dryTarget: 40, writeTarget: 90);

    private async Task RunAsync(string name, bool cardsExist, int dryTarget, int writeTarget)
    {
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture, $"OPENING benchmark {name}: {Rows} rows, {Cards} cards, 2 locations, ~2,000 shelves, 3% merged rows");
        await ScenarioAsync(report, name, cardsExist, dryTarget, writeTarget);
        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), $"otomasyon-opening-{name}.txt"), report.ToString(), Ct);
    }

    private async Task ScenarioAsync(StringBuilder report, string name, bool cardsExist, int dryTarget, int writeTarget)
    {
        var world = await StockWorld.CreateAsync(factory, true);
        var second = await InventoryTestData.CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        using var admin = factory.CreateClient();
        admin.Timeout = TimeSpan.FromMinutes(20);
        (await admin.PostAsJsonAsync("/api/auth/login", new LoginRequest(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct))
            .EnsureSuccessStatusCode();
        var brands = Brands.Select(b => $"{b}-{name}").ToArray();
        var rows = OpeningRows(brands, world.Bearings.Name, world.Piece.Name, [world.Branch.Code, second.Code]);
        var clock = Stopwatch.StartNew();

        if (cardsExist)
        {
            var cards = rows.Take(Cards).Select(r => (string[])[r[0], r[1], r[3], r[3], r[5]]).ToArray();
            clock.Restart();
            var written = await admin.ImportAsync("urun-kartlari", ExcelTestData.Xlsx(["Marka", "Kategori", "Tam kod", "Ad", "Birim"], cards));
            report.AppendLine(CultureInfo.InvariantCulture,
                $"[{name}] {written.Written} cards written first with the card template in {clock.Elapsed.TotalSeconds:0.0} s (not part of the target)");
        }

        var clean = ExcelTestData.Xlsx(Headers, rows);
        var mixed = ExcelTestData.Xlsx(Headers, [.. rows.Select((row, i) => i % 50 == 7 ? [.. row[..5], "Kova", .. row[6..]] : row)]);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] {(cardsExist ? "existing" : "new")} cards; clean file {clean.Length / 1024} KB, mixed file {mixed.Length / 1024} KB");

        clock.Restart();
        var mixedRun = await admin.TryAsync(Key, mixed);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Mixed dry run: {clock.Elapsed.TotalSeconds:0.0} s; new {mixedRun.Created}, invalid {mixedRun.Invalid}");

        clock.Restart();
        var dry = await admin.TryAsync(Key, clean);
        var drySeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Clean dry run: {drySeconds:0.0} s (target <= {dryTarget} s); new {dry.Created}, invalid {dry.Invalid}; notes: {string.Join(" | ", dry.Notes.Select(Short))}");

        clock.Restart();
        using var upload = ExcelTestData.Upload(clean);
        using var response = await admin.PostAsync($"/api/excel/imports/{Key}?commit=true&expectedHash={dry.FileHash}", upload, Ct);
        var write = (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        var writeSeconds = clock.Elapsed.TotalSeconds;
        var parts = (Rows / 2 + 499) / 500 * 2;
        var peak = Process.GetCurrentProcess().PeakWorkingSet64 / 1024.0 / 1024.0;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Write: {writeSeconds:0.0} s (target <= {writeTarget} s); written {write.Written}, stopped {write.Stopped ?? "-"}; {parts} parts, "
            + $"{writeSeconds / parts:0.00} s per part (target <= 1.5 s); peak working set {peak:0} MB (target <= 700 MB; test process, server in-process)");
        report.AppendLine(CultureInfo.InvariantCulture, $"[{name}] Write notes: {string.Join(" | ", write.Notes)}");

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var lines = await db.StockMovements.Where(m => m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == write.ImportId)
                .SelectMany(m => m.Lines).CountAsync(Ct);
            var movements = await db.StockMovements.CountAsync(m => m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == write.ImportId, Ct);
            var balances = await db.StockQuants.CountAsync(q => q.BranchId == world.Branch.Id || q.BranchId == second.Id, Ct);
            report.AppendLine(CultureInfo.InvariantCulture,
                $"[{name}] Ledger: {movements} movements, {lines} lines (= {Rows} rows: {lines == Rows}), {balances} balances");
        }

        clock.Restart();
        var recomputed = await factory.RecomputeAsync();
        var status = (await admin.GetFromJsonAsync<EquivalenceStatus>("/api/equivalence/status", Ct))!;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Background recompute: {clock.Elapsed.TotalSeconds:0.0} s ({recomputed} cards), then pending {status.PendingCards}");

        clock.Restart();
        var againDry = await admin.TryAsync(Key, clean);
        var againDrySeconds = clock.Elapsed.TotalSeconds;
        clock.Restart();
        using var againUpload = ExcelTestData.Upload(clean);
        using var againResponse = await admin.PostAsync($"/api/excel/imports/{Key}?commit=true&expectedHash={againDry.FileHash}", againUpload, Ct);
        var again = (await againResponse.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Second upload: dry run {againDrySeconds:0.0} s (new {againDry.Created}, same {againDry.Unchanged}), write {clock.Elapsed.TotalSeconds:0.0} s "
            + $"(written {again.Written}); target <= 30 s");
    }

    /// <summary>
    /// The 60,000 rows: 50,000 cards (seven brands × 7,143 codes) once each over two locations and 1,000 shelves at each,
    /// then 10,000 more rows: 1,800 repeat a row (they merge into its balance, 3%), 8,200 put a card on another shelf.
    /// Every row names brand, category, unit and condition; one in five a receipt date.
    /// </summary>
    private static string[][] OpeningRows(string[] brands, string category, string unit, string[] locations)
    {
        var rows = new List<string[]>(Rows);
        for (var i = 0; i < Cards; i++)
        {
            var designation = string.Create(CultureInfo.InvariantCulture, $"6{i / brands.Length:0000} ZZ");
            rows.Add(
            [
                brands[i % brands.Length], category, string.Empty, designation, (1 + (i % 20)).ToString(CultureInfo.InvariantCulture), unit,
                Conditions[i % Conditions.Length], string.Create(CultureInfo.InvariantCulture, $"A{i / 2 % 1000:000}"), locations[i % 2],
                i % 5 == 0 ? Day(Today.AddDays(-(30 + (i % 300)))) : string.Empty,
            ]);
        }

        for (var k = 0; rows.Count < Rows; k++)
        {
            var j = k * 5;
            var copy = (string[])rows[j].Clone();
            copy[4] = "3";
            if (k >= 1_800)
            {
                copy[7] = string.Create(CultureInfo.InvariantCulture, $"A{(j / 2 + 500) % 1000:000}");
            }

            rows.Add(copy);
        }

        return [.. rows];
    }

    private static string Short(string note) => note.Length > 160 ? note[..160] + "…" : note;

    /// <summary>
    /// The browser acceptance files of task 14 (D-2 to D-8), for the development database after the dev stock seed (DEPO1,
    /// AA01-AA05) and the standard affix dictionary ("Sabit Bilyalı", brands ORS, SKF, NSK, unit Adet).
    /// </summary>
    [Fact(Explicit = true)]
    public async Task WriteBrowserSampleFiles()
    {
        var folder = Path.Combine(RepositoryRoot(), ".superpowers", "sdd", "execution-plan", "test-data", "task-14");
        Directory.CreateDirectory(folder);
        const string Category = "Sabit Bilyalı";
        string[] owner = ["Marka", "Tür", "Ürün Kodu", "Ürün Adı", "Stok", "Birim", "Muhafaza_Durumu", "Raf kodu", "Lokasyon", "Üretim Tarihi"];
        string[] Row(string brand, string designation, string quantity, string shelf, string condition = "", string produced = "", string location = "DEPO1", string unit = "Adet") =>
            [brand, Category, string.Empty, designation, quantity, unit, condition, shelf, location, produced];

        string[][] sample =
        [
            Row("ORS", "6004 ZZ C3", "2", "ZZ07", "Kutulu", "01.03.2024"),
            Row("ORS", "6004 ZZ C3", "16", "ZZ07", "Kutulu", "01.03.2024"),
            Row("ORS", "6004 ZZ G100 C3", "5", "ZZ07"),
            Row("SKF", "6205 2RS HV7", "4", "ZZ07", "Poşetli"),
            Row("NSK", "6306", "12", "ZZ08", "", "15.04.2024"),
            Row("NSK", "6306", "8", "ZZ08", "", "20.11.2025"),
        ];
        await File.WriteAllBytesAsync(Path.Combine(folder, "D-02 acilis-ornek.xlsx"), ExcelTestData.Xlsx(owner, sample), Ct);

        string[][] changed = [.. sample.Select((r, i) => i == 1 ? [.. r[..4], "17", .. r[5..]] : r), Row("NSK", "6307 DDU", "3", "ZZ07")];
        await File.WriteAllBytesAsync(Path.Combine(folder, "D-05 acilis-degismis.xlsx"), ExcelTestData.Xlsx(owner, changed), Ct);

        string[] dated = ["Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi"];
        string[] Dated(string designation, string quantity, string shelf, string date, string condition = "", string location = "DEPO1", string unit = "Adet") =>
            ["ORS", Category, string.Empty, designation, quantity, unit, condition, shelf, location, date];
        await File.WriteAllBytesAsync(Path.Combine(folder, "D-06 acilis-tarihli.xlsx"), ExcelTestData.Xlsx(
            dated,
            Dated("6201 ZZ", "3", "ZZ09", "01.09.2026"),
            Dated("6202 ZZ", "4", "ZZ09", string.Empty),
            Dated("6203 ZZ", "1", "ZZ09", "31.12.2099"),
            Dated("6204 ZZ", "1", "zz 10", string.Empty),
            Dated("6205 ZZ", "1", "ZZ09", string.Empty, unit: "Kova"),
            Dated("6206 ZZ", "0", "ZZ09", string.Empty),
            Dated("6207 ZZ", "1", "ZZ09", string.Empty, "Çuvallı"),
            Dated("6208 ZZ", "1", "ZZ09", string.Empty, location: "YOKBOYLE")), Ct);

        await File.WriteAllBytesAsync(Path.Combine(folder, "D-07 acilis-sayimda.xlsx"), ExcelTestData.Xlsx(dated, Dated("6010 ZZ", "2", "AA04", string.Empty)), Ct);

        string[] owners = ["Ürün Kodu", "Ürün Adı", "Tür", "Marka", "Stok", "Birim", "Muhafaza_Durumu", "Raf Kodu", "Lokasyon", "Üretim Tarihi"];
        await File.WriteAllBytesAsync(Path.Combine(folder, "D-08 sahibin-basliklari.xlsx"), ExcelTestData.Xlsx(
            owners,
            ["6008", "6008 ZZ", Category, "ORS", "6", "Adet", "Kutulu", "ZZ11", "DEPO1", "01.02.2024"],
            ["6209", "6009 2RS", Category, "SKF", "2", "Adet", "", "ZZ11", "DEPO1", "05.05.2025"],
            ["6310", "6310", Category, "NSK", "1", "Adet", "Açık", "ZZ12", "DEPO1", ""]), Ct);
    }

    private static string RepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "global.json")))
        {
            directory = directory.Parent;
        }

        return directory?.FullName ?? throw new InvalidOperationException("The repository root (global.json) was not found.");
    }
}
