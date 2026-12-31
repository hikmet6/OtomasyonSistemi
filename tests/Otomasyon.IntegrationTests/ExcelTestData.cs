using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>Builds Excel files and calls the Excel endpoints for the import tests (issue 13).</summary>
internal static class ExcelTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>An <c>.xlsx</c> whose first sheet has <paramref name="headers"/> and <paramref name="rows"/> as text cells.</summary>
    public static byte[] Xlsx(string[] headers, params string[][] rows)
    {
        using var builder = new ExcelBuilder();
        var writer = builder.AddSheet("Veri", [.. headers.Select(header => new ExcelColumn(header, ExcelColumnKind.Code))]);
        foreach (var row in rows)
        {
            writer.Add([.. row.Select(value => (object?)value)]);
        }

        return builder.ToArray();
    }

    /// <summary>Reads an <c>.xlsx</c> answer: the first sheet's rows as text (header first).</summary>
    public static List<string[]> ReadSheet(byte[] bytes, string? sheetName = null)
    {
        using var workbook = new XLWorkbook(new MemoryStream(bytes));
        var sheet = sheetName is null ? workbook.Worksheet(1) : workbook.Worksheet(sheetName);
        var last = sheet.LastColumnUsed()?.ColumnNumber() ?? 0;
        return [.. sheet.RowsUsed().Select(row => Enumerable.Range(1, last).Select(c => row.Cell(c).GetFormattedString()).ToArray())];
    }

    public static MultipartFormDataContent Upload(byte[] bytes, string fileName = "dosya.xlsx")
    {
        var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = MediaTypeHeaderValue.Parse("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        return new MultipartFormDataContent { { content, "file", fileName } };
    }

    /// <summary>A dry run; the report must come back.</summary>
    public static async Task<ImportReport> TryAsync(this HttpClient client, string key, byte[] file, string query = "")
    {
        using var response = await client.PostAsync($"/api/excel/imports/{key}?commit=false{query}", Upload(file), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
    }

    /// <summary>A dry run followed by the write with its hash; the write's report.</summary>
    public static async Task<ImportReport> ImportAsync(this HttpClient client, string key, byte[] file, string query = "")
    {
        var dry = await client.TryAsync(key, file, query);
        using var response = await client.PostAsync(
            $"/api/excel/imports/{key}?commit=true&expectedHash={dry.FileHash}{query}", Upload(file), Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
        return (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
    }

    /// <summary>The issues of a report as "row · column · message" lines, for readable assertions.</summary>
    public static string Describe(this ImportReport report) =>
        string.Join(Environment.NewLine, report.Issues.Select(issue => $"{issue.Row} · {issue.Column} · {issue.Message}"));
}

/// <summary>
/// Every row of the module schemas, summarised per table (row count and a checksum over all columns): two equal snapshots
/// mean a dry run wrote nothing, counters and the equivalence version included (issue 13, DryRunWritesNothingTests).
/// </summary>
internal static class DatabaseSnapshot
{
    public static async Task<Dictionary<string, (int Rows, int Checksum)>> TakeAsync(OtomasyonApiFactory factory)
    {
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<Otomasyon.Modules.Catalog.Persistence.CatalogDbContext>();
        var connection = db.Database.GetDbConnection();
        await connection.OpenAsync(TestContext.Current.CancellationToken);
        try
        {
            var tables = new List<string>();
            await using (var list = connection.CreateCommand())
            {
                list.CommandText = "SELECT s.name + '.' + t.name FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id "
                    + "WHERE s.name IN ('catalog', 'parties', 'inventory', 'org', 'crm') AND t.name NOT LIKE '__EF%'";
                await using var reader = await list.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                {
                    tables.Add(reader.GetString(0));
                }
            }

            var result = new Dictionary<string, (int, int)>(StringComparer.Ordinal);
            foreach (var table in tables)
            {
                var parts = table.Split('.');
                await using var count = connection.CreateCommand();
                count.CommandText = $"SELECT COUNT(*), ISNULL(CHECKSUM_AGG(BINARY_CHECKSUM(*)), 0) FROM [{parts[0]}].[{parts[1]}]";
                await using var reader = await count.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                await reader.ReadAsync(TestContext.Current.CancellationToken);
                result[table] = (reader.GetInt32(0), reader.GetInt32(1));
            }

            // Sequences (cari codes, reservation codes…) are counters too.
            await using (var sequences = connection.CreateCommand())
            {
                sequences.CommandText = "SELECT SCHEMA_NAME(schema_id) + '.' + name, CAST(current_value AS int) FROM sys.sequences";
                await using var reader = await sequences.ExecuteReaderAsync(TestContext.Current.CancellationToken);
                while (await reader.ReadAsync(TestContext.Current.CancellationToken))
                {
                    result["seq:" + reader.GetString(0)] = (reader.GetInt32(1), 0);
                }
            }

            return result;
        }
        finally
        {
            await connection.CloseAsync();
        }
    }

    /// <summary>The tables whose rows or contents differ between two snapshots.</summary>
    public static List<string> Changed(Dictionary<string, (int Rows, int Checksum)> before, Dictionary<string, (int Rows, int Checksum)> after) =>
        [.. before.Keys.Union(after.Keys).Where(key => !before.TryGetValue(key, out var b) || !after.TryGetValue(key, out var a) || a != b)];
}
