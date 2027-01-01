using System.Diagnostics;
using System.Globalization;
using System.Text;
using Microsoft.Data.SqlClient;
using Otomasyon.Modules.Crm.Contracts;
using static Otomasyon.IntegrationTests.QuoteTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Teklifler at a size of many years (CRM-08): 10,000 quotes of 50 lines (45 main lines, 5 alternatives), a sixth ordered in full, a
/// sixth in part, the rest at every other status, some with a newer draft; 2,000 of them one customer's. Every read is over HTTP, the
/// median of 10 after a warm-up. Writes the numbers to <c>otomasyon-quote-list.txt</c> in the temp folder. Explicit: it runs only when
/// asked (<c>dotnet test --project tests/Otomasyon.IntegrationTests -- --filter-class "*QuoteListBenchmark" --explicit only</c>).
/// </summary>
public sealed class QuoteListBenchmark(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Count = 10_000;
    private const int Lines = 50;
    private const int Runs = 10;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact(Explicit = true)]
    public async Task The_list_of_quotes_stays_within_its_budgets()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var customer = await admin.CreateCustomerAsync();
        var template = await admin.CreateQuoteAsync(Form(customer, Text((await admin.CreateUnitAsync()).Id)));
        await FillAsync(template.Id);

        var report = new StringBuilder().AppendLine(CultureInfo.InvariantCulture, $"QUOTE LIST benchmark: {Count} quotes of {Lines} lines");
        var failures = new List<string>();
        foreach (var state in Enum.GetValues<QuoteListState>())
        {
            await MeasureAsync($"First page and count, {state}", $"{Quotes}?state={state}", 300);
        }

        await MeasureAsync("Text in the subject, Open", $"{Quotes}?state=Open&q=rulman", 300);
        await MeasureAsync("Text in the subject, All", $"{Quotes}?state=All&q=rulman", 300);
        await MeasureAsync("Text found nowhere, Open", $"{Quotes}?state=Open&q=yokboyle", 300);
        await MeasureAsync("A number, All", $"{Quotes}?state=All&q=TB-004242", 300);
        await MeasureAsync("One customer, Open", $"{Quotes}?state=Open&partyId={customer}", 300);
        await MeasureAsync("Last page, All", $"{Quotes}?state=All&skip={Count - 50}", 300);
        await MeasureAsync("Counts of a company card (2,000 quotes)", $"{Quotes}/counts?partyId={customer}", 300);
        await MeasureAsync("Who wrote a quote", $"{Quotes}/preparers", 300);
        await MeasureAsync("Excel, Open", "/api/excel/exports/teklifler?state=Open", 30_000, runs: 1);
        await MeasureAsync("Excel, All", "/api/excel/exports/teklifler?state=All", 30_000, runs: 1);

        TestContext.Current.TestOutputHelper?.WriteLine(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(Path.GetTempPath(), "otomasyon-quote-list.txt"), report.ToString(), Ct);
        Assert.Empty(failures);

        async Task MeasureAsync(string name, string address, double targetMs, int runs = Runs)
        {
            var times = new List<double>();
            for (var run = 0; run <= runs; run++)
            {
                var clock = Stopwatch.StartNew();
                using var response = await admin.GetAsync(address, Ct);
                await response.Content.ReadAsByteArrayAsync(Ct);
                Assert.True(response.IsSuccessStatusCode, name);
                times.Add(clock.Elapsed.TotalMilliseconds);
            }

            var median = times.Skip(1).Order().ElementAt(runs / 2);
            var line = string.Create(CultureInfo.InvariantCulture, $"{name}: {median:0} ms, the first {times[0]:0} ms (target <= {targetMs:0} ms)");
            report.AppendLine(line);
            if (median > targetMs)
            {
                failures.Add(line);
            }
        }
    }

    /// <summary>The lines come before their revision is sent: the database takes none after it.</summary>
    private async Task FillAsync(Guid template)
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandTimeout = 600;
        command.CommandText = $"""
            SET NOCOUNT ON;
            DECLARE @today date = '{Today:yyyy-MM-dd}', @now datetimeoffset = SYSUTCDATETIME();
            SELECT TOP ({Count}) n, n % 12 AS kind, NEWID() AS QuoteId, NEWID() AS RevisionId, NEWID() AS DraftId, NEWID() AS OrderId INTO #q
                FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_objects a CROSS JOIN sys.all_objects b) x;
            SELECT n AS no, CASE WHEN n % 10 = 2 THEN 1 ELSE 0 END AS alternative INTO #l FROM #q WHERE n <= {Lines};
            SELECT DISTINCT n % 200 AS p, NEWID() AS PartyId INTO #p FROM (SELECT DISTINCT n % 200 AS n FROM #q) x;

            INSERT crm.Quotes (Id, CompanyId, Code, PartyId, PartyTitle, RequestHash, CloseKind, LossReason, ClosedAt, CreatedAt, CreatedBy)
                SELECT q.QuoteId, t.CompanyId, 'TB-' + FORMAT(q.n, '000000'), CASE WHEN q.n % 5 = 0 THEN t.PartyId ELSE p.PartyId END,
                       CONCAT(N'Işıklı Çelik Sanayi ', CASE WHEN q.n % 5 = 0 THEN 0 ELSE p.p END, N' A.Ş.'), t.RequestHash,
                       CASE q.kind WHEN 10 THEN {(int)QuoteCloseKind.Lost} WHEN 11 THEN {(int)QuoteCloseKind.Closed} END,
                       CASE q.kind WHEN 10 THEN {(int)QuoteLossReason.Price} END, CASE WHEN q.kind >= 10 THEN @now END, @now, t.CreatedBy
                FROM #q q JOIN #p p ON p.p = q.n % 200 CROSS JOIN crm.Quotes t WHERE t.Id = '{template}';
            INSERT crm.QuoteRevisions (Id, QuoteId, No, QuoteDate, ValidUntil, Subject, ShowDiscount, CreatedAt)
                SELECT RevisionId, QuoteId, 1, DATEADD(day, -(n % 700), @today), DATEADD(day, CASE WHEN kind IN (8, 9) THEN -1 ELSE 15 END, @today),
                       CONCAT(CASE n % 3 WHEN 0 THEN N'Rulman' WHEN 1 THEN N'Kayış ve kasnak' ELSE N'Yıllık bakım' END, N' ihtiyacı ', n), 0, @now
                FROM #q;
            {LinesOf("RevisionId", "#q")}
            UPDATE r SET SentAt = @now FROM crm.QuoteRevisions r JOIN #q q ON q.RevisionId = r.Id WHERE q.kind <> 4;

            SELECT * INTO #d FROM #q WHERE kind <> 4 AND n % 10 = 7;
            INSERT crm.QuoteRevisions (Id, QuoteId, No, QuoteDate, ValidUntil, ShowDiscount, CreatedAt) SELECT DraftId, QuoteId, 2, @today, @today, 0, @now FROM #d;
            {LinesOf("DraftId", "#d")}

            INSERT crm.QuoteOrders (Id, QuoteId, RevisionId, RequestHash, [State], BranchId, Priority, Note, OrderId, OrderCode, CreatedAt)
                SELECT OrderId, QuoteId, RevisionId, 0x00, 2, NEWID(), 1, N'Teklif', NEWID(), CONCAT('SP-', n), @now FROM #q WHERE kind < 4;
            INSERT crm.QuoteOrderLines (QuoteOrderId, [LineNo], LineId, ProductId, UnitId, Quantity, UnitPrice, Currency)
                SELECT q.OrderId, l.[LineNo], l.Id, NEWID(), l.UnitId, l.Quantity, l.NetPrice, l.Currency
                FROM #q q JOIN crm.QuoteLines l ON l.RevisionId = q.RevisionId WHERE l.MainLineId IS NULL AND (q.kind < 2 OR (q.kind < 4 AND l.[LineNo] <= 40));
            """;
        await command.ExecuteNonQueryAsync(Ct);

        // An alternative stands right after its main line and has to find that line there.
        string LinesOf(string revision, string quotes) => $"""
            SELECT q.{revision} AS RevisionId, l.no, l.alternative, NEWID() AS Id INTO #l{revision} FROM {quotes} q CROSS JOIN #l l;
            INSERT crm.QuoteLines (Id, RevisionId, [LineNo], MainLineId, Description, Quantity, UnitId, UnitName, NetPrice, Currency, VatRate)
                SELECT x.Id, x.RevisionId, x.no, main.Id, CONCAT(N'Sabit bilyalı rulman ', x.no), 1 + (x.no - x.alternative) % 9, t.UnitId, t.UnitName, 12.5 * x.no,
                       CASE WHEN x.no % 7 = 0 THEN 'USD' ELSE 'TRY' END, 20
                FROM #l{revision} x LEFT JOIN #l{revision} main ON x.alternative = 1 AND main.RevisionId = x.RevisionId AND main.no = x.no - 1
                CROSS JOIN (SELECT TOP (1) l.UnitId, l.UnitName FROM crm.QuoteLines l JOIN crm.QuoteRevisions r ON r.Id = l.RevisionId WHERE r.QuoteId = '{template}') t;
            """;
    }
}
