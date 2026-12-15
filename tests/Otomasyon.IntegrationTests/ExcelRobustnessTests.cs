using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using ClosedXML.Excel;
using Microsoft.AspNetCore.Mvc;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The import's file handling over HTTP (issue 13, step 14): a zip bomb, a macro file and external links are handled
/// before anything is read, odd sheets read as documented, and no cell of the file reaches the log. The reader's own unit
/// tests (<c>ExcelSheetReaderTests</c>) cover the row limit, long cells and control characters cell by cell.
/// Rules: hidden sheets and columns are read like visible ones (a hidden first sheet with a warning); a merged area gives its first cell and
/// a warning; a line break in a cell (Alt+Enter) becomes a space; external links are never opened (a warning says so).
/// </summary>
public sealed class ExcelRobustnessTests(FakeTemplateApiFactory factory) : IClassFixture<FakeTemplateApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_zip_bomb_is_refused_by_its_unpacked_size_without_the_memory_growing()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var bomb = WithEntry(ExcelTestData.Xlsx(["Kod"], ["A1"]), "xl/media/image1.bin", ExcelLimits.MaxUnpackedBytes + (1024 * 1024));
        var before = GC.GetTotalMemory(forceFullCollection: true);

        using var response = await PostAsync(admin, bomb);

        var grown = (GC.GetTotalMemory(forceFullCollection: true) - before) / 1024 / 1024;
        Assert.True(bomb.Length < 2 * 1024 * 1024, $"{bomb.Length} bytes");
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(ExcelSheetReader.TooLargeUnpacked, await ErrorAsync(response));
        Assert.True(grown < 100, $"{grown} MB");
    }

    [Fact]
    public async Task A_macro_file_is_refused_and_external_links_are_only_a_warning()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var macro = WithEntry(ExcelTestData.Xlsx(["Kod"], ["A1"]), "xl/vbaProject.bin", 1024);
        var linked = WithEntry(
            ExcelTestData.Xlsx(["Kod"], ["A1"]), "xl/externalLinks/externalLink1.xml", 0,
            "<externalLink xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><externalBook r:id=\"rId1\" xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"/></externalLink>");

        using var refused = await PostAsync(admin, macro);
        using var warned = await PostAsync(admin, linked);

        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Equal(ExcelSheetReader.Macro, await ErrorAsync(refused));
        Assert.Equal(HttpStatusCode.OK, warned.StatusCode);
        var report = (await warned.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        Assert.Equal(1, report.Created);
        Assert.Contains(report.Warnings, w => w.Contains("bağlantılar açılmaz", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Hidden_columns_merged_cells_line_breaks_and_turkish_letters_read_as_documented()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Veri");
        sheet.Cell(1, 1).Value = "KOD";
        sheet.Cell(1, 2).Value = "NOT";
        sheet.Cell(2, 1).Value = "ŞİŞLİ-1";
        sheet.Cell(2, 2).Value = "ılık\nİçerik\0";
        sheet.Cell(3, 1).Value = "BİRLEŞİK";
        sheet.Cell(3, 2).Value = "ilk";
        sheet.Range(3, 2, 4, 2).Merge();
        sheet.Cell(4, 1).Value = "ALT";
        sheet.Column(2).Hide();
        sheet.Hide();
        workbook.AddWorksheet("Görünür");
        workbook.Worksheet("Görünür").SetTabActive();
        using var stream = new MemoryStream();
        workbook.SaveAs(stream);
        lock (factory.Template.Seen)
        {
            factory.Template.Seen.Clear();
        }

        using var response = await PostAsync(admin, stream.ToArray());

        var report = (await response.Content.ReadFromJsonAsync<ImportReport>(Ct))!;
        Assert.True(response.StatusCode == HttpStatusCode.OK, report.ToString());
        List<(string Kod, string Not)> seen;
        lock (factory.Template.Seen)
        {
            seen = [.. factory.Template.Seen];
        }

        Assert.Equal([("ŞİŞLİ-1", "ılık İçerik"), ("BİRLEŞİK", "ilk"), ("ALT", "")], seen);
        Assert.Contains(report.Warnings, w => w.Contains("birleştirilmiş", StringComparison.Ordinal));
        Assert.Contains(report.Warnings, w => w.StartsWith("Okunan ilk sayfa (Veri) gizli", StringComparison.Ordinal));
    }

    [Fact]
    public async Task No_cell_of_the_file_reaches_the_log()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        const string secret = "GIZLI-ICERIK-4711";
        var file = ExcelTestData.Xlsx(["Kod", "Not"], [secret, "MUSTERI-ADI-0815"], ["BAD-" + secret, ""]);

        using var dry = await PostAsync(admin, file);
        using var upload = ExcelTestData.Upload(file);
        using var report = await admin.PostAsync("/api/excel/imports/deneme/error-report", upload, Ct);

        Assert.Equal(HttpStatusCode.OK, dry.StatusCode);
        Assert.Equal(HttpStatusCode.OK, report.StatusCode);
        Assert.DoesNotContain(factory.Logs.Lines, line => line.Contains(secret, StringComparison.Ordinal) || line.Contains("MUSTERI-ADI", StringComparison.Ordinal));
        Assert.Contains(factory.Logs.Lines, line => line.Contains("deneme", StringComparison.Ordinal));
    }

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, byte[] file)
    {
        using var upload = ExcelTestData.Upload(file);
        return await client.PostAsync("/api/excel/imports/deneme", upload, Ct);
    }

    private static async Task<string> ErrorAsync(HttpResponseMessage response) =>
        Assert.Single((await response.Content.ReadFromJsonAsync<ValidationProblemDetails>(Ct))!.Errors["file"]);

    /// <summary>The file with one more zip entry: <paramref name="zeros"/> zero bytes (they pack to almost nothing) or the text.</summary>
    private static byte[] WithEntry(byte[] xlsx, string name, long zeros, string? text = null)
    {
        using var memory = new MemoryStream();
        memory.Write(xlsx);
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Update, leaveOpen: true))
        {
            using var entry = zip.CreateEntry(name, CompressionLevel.SmallestSize).Open();
            if (text is not null)
            {
                entry.Write(System.Text.Encoding.UTF8.GetBytes(text));
            }

            var chunk = new byte[1024 * 1024];
            for (var left = zeros; left > 0; left -= chunk.Length)
            {
                entry.Write(chunk, 0, (int)Math.Min(chunk.Length, left));
            }
        }

        return memory.ToArray();
    }
}
