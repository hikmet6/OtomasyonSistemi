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
/// numbers to <c>otomasyon-opening-A.txt</c> / <c>-B.txt</c> / <c>-C.txt</c> in the temp folder and then asserts the targets (review 14, M-9).
/// (C) runs over existing shelves and a ledger populated by a first opening file and about 550,000 receipt lines over every
/// card (review 14, I-3, F-3). Explicit; run each scenario in its own process (filter by method) so the peak working set is its own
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
        RunAsync(new Scenario("A", CardsExist: false, OpenedFirst: 0, SeededLines: 0, DryTarget: 60, WriteTarget: 180));

    /// <summary>Scenario B: 50,000 cards exist (written by the card template first); the file opens only shelves and stock.</summary>
    [Fact(Explicit = true)]
    public Task Sixty_thousand_opening_rows_over_existing_cards_are_imported_within_the_budget() =>
        RunAsync(new Scenario("B", CardsExist: true, OpenedFirst: 0, SeededLines: 0, DryTarget: 40, WriteTarget: 90));

    /// <summary>
    /// Scenario C (review 14, I-3): the cards exist, a first opening file wrote the first 10,000 rows (so every shelf exists
    /// and those cards have openings), and the ledger holds about 550,000 receipt lines over every card (F-3). The measured file is
    /// the other 50,000 rows: its dry run runs K1 and the other-shelf query over a populated ledger; 1,800 rows repeat a
    /// card and shelf the first file opened (K1 refuses them), 200 put such a card on another shelf (a warning). The clean
    /// file leaves the 1,800 out.
    /// </summary>
    [Fact(Explicit = true)]
    public Task Fifty_thousand_opening_rows_over_existing_shelves_and_a_populated_ledger_are_imported_within_the_budget() =>
        RunAsync(new Scenario("C", CardsExist: true, OpenedFirst: 10_000, SeededLines: 550_000, DryTarget: 40, WriteTarget: 90));

    private sealed record Scenario(string Name, bool CardsExist, int OpenedFirst, int SeededLines, int DryTarget, int WriteTarget);

    private const double PartTarget = 1.5;
    private const double MemoryTarget = 700;
    private const double SecondUploadTarget = 30;

    private async Task RunAsync(Scenario scenario)
    {
        var report = new StringBuilder();
        report.AppendLine(CultureInfo.InvariantCulture,
            $"OPENING benchmark {scenario.Name}: {Rows} rows, {Cards} cards, 2 locations, ~2,000 shelves, 3% merged rows; "
            + $"opened first {scenario.OpenedFirst} rows, seeded ledger {scenario.SeededLines} lines");
        try
        {
            await ScenarioAsync(report, scenario);
        }
        finally
        {
            TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
            await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), $"otomasyon-opening-{scenario.Name}.txt"), report.ToString(), Ct);
        }
    }

    private async Task ScenarioAsync(StringBuilder report, Scenario scenario)
    {
        var name = scenario.Name;
        var world = await StockWorld.CreateAsync(factory, true);
        var second = await InventoryTestData.CreateBranchAsync(world.Admin, "S" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        using var admin = factory.CreateClient();
        admin.Timeout = TimeSpan.FromMinutes(20);
        (await admin.PostAsJsonAsync("/api/auth/login", new LoginRequest(OtomasyonApiFactory.AdminUserName, OtomasyonApiFactory.AdminPassword), Ct))
            .EnsureSuccessStatusCode();
        var brands = Brands.Select(b => $"{b}-{name}").ToArray();
        var rows = OpeningRows(brands, world.Bearings.Name, world.Piece.Name, [world.Branch.Code, second.Code]);
        var clock = Stopwatch.StartNew();

        if (scenario.CardsExist)
        {
            var cards = rows.Take(Cards).Select(r => (string[])[r[0], r[1], r[3], r[3], r[5]]).ToArray();
            clock.Restart();
            var written = await admin.ImportAsync("urun-kartlari", ExcelTestData.Xlsx(["Marka", "Kategori", "Tam kod", "Ad", "Birim"], cards));
            report.AppendLine(CultureInfo.InvariantCulture,
                $"[{name}] {written.Written} cards written first with the card template in {clock.Elapsed.TotalSeconds:0.0} s (not part of the target)");
            Assert.Equal(Cards, written.Written);
        }

        // The rows of the measured file, and (scenario C) the rows K1 refuses: the repeats of a row the first file wrote.
        string[][] measured = [.. rows.Skip(scenario.OpenedFirst)];
        string[][] mixedRows;
        int expectedInvalid;
        if (scenario.OpenedFirst > 0)
        {
            clock.Restart();
            var first = await admin.ImportAsync(Key, ExcelTestData.Xlsx(Headers, [.. rows.Take(scenario.OpenedFirst)]));
            Assert.True(first.Written == scenario.OpenedFirst && first.Stopped is null, first.Describe());
            report.AppendLine(CultureInfo.InvariantCulture,
                $"[{name}] First opening file: {first.Written} rows in {clock.Elapsed.TotalSeconds:0.0} s (not part of the target)");

            clock.Restart();
            var seeded = await SeedLedgerAsync(first.ImportId);
            await using (var scope = factory.Services.CreateAsyncScope())
            {
                var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
                var perCard = await db.StockMovements.Where(m => m.Kind == MovementKind.Receipt).SelectMany(m => m.Lines)
                    .GroupBy(l => l.ProductId).Select(g => g.Count()).ToListAsync(Ct);
                report.AppendLine(CultureInfo.InvariantCulture,
                    $"[{name}] Receipt lines on {perCard.Count} cards, {perCard.Min()}–{perCard.Max()} per card");
                Assert.True(perCard.Count >= Cards, $"Only {perCard.Count} cards got receipt lines.");
            }

            report.AppendLine(CultureInfo.InvariantCulture,
                $"[{name}] Ledger seeded with {seeded} receipt lines over every card ({SpreadLinesPerCard} each, {HeavyLinesPerCard} more on every tenth) in {clock.Elapsed.TotalSeconds:0.0} s (SQL, not part of the target)");

            var refused = RepeatsOfOpened(scenario.OpenedFirst);
            mixedRows = measured;
            measured = [.. measured.Where((_, i) => !refused.Contains(scenario.OpenedFirst + i))];
            expectedInvalid = refused.Count;
        }
        else
        {
            mixedRows = [.. measured.Select((row, i) => i % 50 == 7 ? [.. row[..5], "Kova", .. row[6..]] : row)];
            expectedInvalid = (measured.Length + 42) / 50;
        }

        var clean = ExcelTestData.Xlsx(Headers, measured);
        var mixed = ExcelTestData.Xlsx(Headers, mixedRows);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] {(scenario.CardsExist ? "existing" : "new")} cards; clean file {measured.Length} rows {clean.Length / 1024} KB, "
            + $"mixed file {mixedRows.Length} rows {mixed.Length / 1024} KB");

        // The memory target is the import's: the setup (card template, first file, xlsx building) is collected first and the
        // working set is sampled from the first dry run to the end of the write.
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var sampler = new WorkingSetSampler();
        clock.Restart();
        var mixedRun = await admin.TryAsync(Key, mixed);
        var mixedSeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Mixed dry run: {mixedSeconds:0.0} s (target <= {scenario.DryTarget} s); new {mixedRun.Created}, invalid {mixedRun.Invalid}; "
            + $"first issue: {Short(mixedRun.Issues.FirstOrDefault()?.Message ?? "-")}");

        clock.Restart();
        var dry = await admin.TryAsync(Key, clean);
        var drySeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Clean dry run: {drySeconds:0.0} s (target <= {scenario.DryTarget} s); new {dry.Created}, invalid {dry.Invalid}; "
            + $"notes: {string.Join(" | ", dry.Notes.Select(Short))}; warnings: {string.Join(" | ", dry.Warnings.Select(Short))}");

        clock.Restart();
        using var upload = ExcelTestData.Upload(clean);
        using var response = await admin.PostAsync($"/api/excel/imports/{Key}?commit=true&expectedHash={dry.FileHash}", upload, Ct);
        var write = (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        var writeSeconds = clock.Elapsed.TotalSeconds;
        var peak = sampler.Stop();
        var lifetimePeak = Process.GetCurrentProcess().PeakWorkingSet64 / 1024.0 / 1024.0;

        int movements, lines, balances;
        double slowestPart;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            var ofImport = db.StockMovements.Where(m => m.DocumentKind == DocumentKind.OpeningImport && m.DocumentId == write.ImportId);
            lines = await ofImport.SelectMany(m => m.Lines).CountAsync(Ct);
            var posted = await ofImport.Select(m => m.CreatedAt).OrderBy(at => at).ToListAsync(Ct);
            movements = posted.Count;

            // N-1: the slowest part, as the time between two postings (shelves, cards and the posting of one part).
            slowestPart = posted.Zip(posted.Skip(1), (a, b) => (b - a).TotalSeconds).DefaultIfEmpty(0).Max();
            balances = await db.StockQuants.CountAsync(q => q.BranchId == world.Branch.Id || q.BranchId == second.Id, Ct);
        }

        var perPart = writeSeconds / Math.Max(1, movements);
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Write: {writeSeconds:0.0} s (target <= {scenario.WriteTarget} s); written {write.Written}, stopped {write.Stopped ?? "-"}; {movements} parts, "
            + $"{perPart:0.00} s per part (target <= {PartTarget} s), slowest part {slowestPart:0.00} s; peak working set while measured {peak:0} MB, process lifetime {lifetimePeak:0} MB "
            + $"(target <= {MemoryTarget} MB; test process, server in-process)");
        report.AppendLine(CultureInfo.InvariantCulture, $"[{name}] Write notes: {string.Join(" | ", write.Notes)}");
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Ledger: {movements} movements, {lines} lines (= {measured.Length} rows: {lines == measured.Length}), {balances} balances");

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
        var againWriteSeconds = clock.Elapsed.TotalSeconds;
        report.AppendLine(CultureInfo.InvariantCulture,
            $"[{name}] Second upload: dry run {againDrySeconds:0.0} s (new {againDry.Created}, same {againDry.Unchanged}), write {againWriteSeconds:0.0} s "
            + $"(written {again.Written}); target <= {SecondUploadTarget} s each");

        // M-9: the targets and the outcome are asserted, after the report is complete.
        Assert.Equal(expectedInvalid, mixedRun.Invalid);
        Assert.True(dry.Invalid == 0, dry.Describe());
        Assert.True(write.Stopped is null && write.Invalid == 0 && write.Written == measured.Length, write.Describe());
        Assert.Equal(measured.Length, lines);
        Assert.True(againDry.Created == 0 && againDry.Invalid == 0 && againDry.Unchanged == measured.Length, againDry.Describe());
        Assert.True(again.Written == 0 && again.Stopped is null, again.Describe());
        Assert.True(mixedSeconds <= scenario.DryTarget, $"Mixed dry run {mixedSeconds:0.0} s > {scenario.DryTarget} s");
        Assert.True(drySeconds <= scenario.DryTarget, $"Clean dry run {drySeconds:0.0} s > {scenario.DryTarget} s");
        Assert.True(writeSeconds <= scenario.WriteTarget, $"Write {writeSeconds:0.0} s > {scenario.WriteTarget} s");
        Assert.True(perPart <= PartTarget, $"{perPart:0.00} s per part > {PartTarget} s");
        Assert.True(peak <= MemoryTarget, $"Peak working set while measured {peak:0} MB > {MemoryTarget} MB (run the scenario alone)");
        Assert.True(againDrySeconds <= SecondUploadTarget && againWriteSeconds <= SecondUploadTarget, "The second upload is over its target.");
        if (scenario.OpenedFirst > 0)
        {
            Assert.Contains(mixedRun.Issues, issue => issue.Message.StartsWith("Bu kart bu rafa daha önce", StringComparison.Ordinal));
            Assert.Contains(dry.Warnings, warning => warning.StartsWith("200 satırın kartı bu lokasyonda daha önce başka bir rafa", StringComparison.Ordinal));
        }
    }

    /// <summary>
    /// Scenario C: the row numbers (0-based in <see cref="OpeningRows"/>) that repeat a card and shelf of the first
    /// <paramref name="openedFirst"/> rows: the first 1,800 extra rows repeat row 5k on its own shelf.
    /// </summary>
    private static HashSet<int> RepeatsOfOpened(int openedFirst) =>
        [.. Enumerable.Range(0, 1_800).Where(k => k * 5 < openedFirst).Select(k => Cards + k)];

    /// <summary>
    /// Scenario C (review F-3): receipt lines over every card the file names, so K1 and the other-shelf query read a
    /// populated ledger in every part: <see cref="SpreadLinesPerCard"/> lines on each card, and
    /// <see cref="HeavyLinesPerCard"/> more on every tenth card (about 5,000 cards spread over all parts). The lines copy
    /// the first opening file's lines (valid shelves, batches and conditions) under 1,000-line receipt movements, on the
    /// test's own database; inserts only, the ledger's triggers refuse updates and deletes. The balances are not touched:
    /// K1 and the other-shelf query read the ledger alone. Returns the lines added.
    /// </summary>
    private async Task<int> SeedLedgerAsync(Guid importId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.Database.SetCommandTimeout(TimeSpan.FromMinutes(10));
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync(Ct);
        static async Task<List<string>> ColumnsAsync(System.Data.Common.DbConnection connection, string table)
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COLUMN_NAME FROM INFORMATION_SCHEMA.COLUMNS WHERE TABLE_SCHEMA = 'inventory' AND TABLE_NAME = @table ORDER BY ORDINAL_POSITION";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@table";
            parameter.Value = table;
            command.Parameters.Add(parameter);
            var names = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(Ct);
            while (await reader.ReadAsync(Ct))
            {
                names.Add(reader.GetString(0));
            }

            return names;
        }

        var movementColumns = await ColumnsAsync(connection, "StockMovements");
        var lineColumns = await ColumnsAsync(connection, "StockMovementLines");
        string Source(string column, IReadOnlyDictionary<string, string> replaced) =>
            replaced.TryGetValue(column, out var value) ? value : $"source.[{column}]";
        var movementValues = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = "mov.NewId",
            ["Kind"] = ((byte)MovementKind.Receipt).ToString(CultureInfo.InvariantCulture),
            ["Note"] = "NULL",
            ["Reason"] = "NULL",
            ["DocumentKind"] = "0",
            ["DocumentId"] = "'00000000-0000-0000-0000-000000000000'",
            ["IdempotencyKey"] = "NULL",
            ["RequestHash"] = "NULL",
            ["ReversesMovementId"] = "NULL",
        };
        var lineValues = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["Id"] = "NEWID()",
            ["MovementId"] = "mov.NewId",
            ["LineNo"] = "t.i % 1000 + 1",
            ["ProductId"] = "COALESCE(c.Id, h.Id)",
        };
        var sql = $"""
            SELECT ROW_NUMBER() OVER (ORDER BY Id) - 1 AS n, Id INTO #cards FROM [catalog].[Products];
            DECLARE @cards int = (SELECT COUNT(*) FROM #cards);
            SELECT ROW_NUMBER() OVER (ORDER BY n) - 1 AS n, Id INTO #heavy FROM #cards WHERE n % 10 = 0;
            DECLARE @heavy int = (SELECT COUNT(*) FROM #heavy);
            DECLARE @spread int = @cards * {SpreadLinesPerCard};
            DECLARE @total int = @spread + @heavy * {HeavyLinesPerCard};
            SELECT ROW_NUMBER() OVER (ORDER BY l.Id) - 1 AS n, l.* INTO #template
                FROM [inventory].[StockMovementLines] l JOIN [inventory].[StockMovements] m ON m.Id = l.MovementId
                WHERE m.DocumentKind = {(byte)DocumentKind.OpeningImport} AND m.DocumentId = '{importId}';
            DECLARE @templates int = (SELECT COUNT(*) FROM #template);
            SELECT TOP (@total) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS i INTO #tally FROM sys.all_columns a CROSS JOIN sys.all_columns b;
            SELECT n AS mn, NEWID() AS NewId INTO #mov FROM (SELECT DISTINCT i / 1000 AS n FROM #tally) x;
            INSERT INTO [inventory].[StockMovements] ({string.Join(", ", movementColumns.Select(c => $"[{c}]"))})
                SELECT {string.Join(", ", movementColumns.Select(c => Source(c, movementValues)))}
                FROM [inventory].[StockMovements] source CROSS JOIN #mov mov
                WHERE source.Id = (SELECT TOP 1 MovementId FROM #template);
            INSERT INTO [inventory].[StockMovementLines] ({string.Join(", ", lineColumns.Select(c => $"[{c}]"))})
                SELECT {string.Join(", ", lineColumns.Select(c => Source(c, lineValues)))}
                FROM #tally t
                JOIN #mov mov ON mov.mn = t.i / 1000
                JOIN #template source ON source.n = t.i % @templates
                LEFT JOIN #cards c ON t.i < @spread AND c.n = t.i % @cards
                LEFT JOIN #heavy h ON t.i >= @spread AND h.n = (t.i - @spread) % @heavy;
            SELECT @total;
            """;
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        command.CommandTimeout = 600;
        return Convert.ToInt32(await command.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture);
    }

    private const int SpreadLinesPerCard = 6;
    private const int HeavyLinesPerCard = 50;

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

/// <summary>
/// The process's highest working set (MB) between its creation and <see cref="Stop"/>, sampled every 50 ms: the
/// benchmark's memory target is the import's, not the setup's (review 14, M-9).
/// </summary>
internal sealed class WorkingSetSampler : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task<long> sampling;

    public WorkingSetSampler() => sampling = Task.Run(SampleAsync);

    public double Stop()
    {
        stop.Cancel();
        return sampling.GetAwaiter().GetResult() / 1024.0 / 1024.0;
    }

    public void Dispose()
    {
        stop.Cancel();
        stop.Dispose();
    }

    private async Task<long> SampleAsync()
    {
        using var process = Process.GetCurrentProcess();
        var highest = 0L;
        while (true)
        {
            process.Refresh();
            highest = Math.Max(highest, process.WorkingSet64);
            try
            {
                await Task.Delay(50, stop.Token);
            }
            catch (OperationCanceledException)
            {
                process.Refresh();
                return Math.Max(highest, process.WorkingSet64);
            }
        }
    }
}
