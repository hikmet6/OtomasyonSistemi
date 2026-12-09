using System.Net;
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
