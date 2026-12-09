using System.Diagnostics;
using System.Globalization;
using System.Text;
using ClosedXML.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

/// <summary>
/// Issue 13, step 0: can ClosedXML read a 50,000-row, 14-column card file within 15 s and 500 MB? Writes the numbers to
/// <c>otomasyon-excel-read.txt</c> in the temp folder. Explicit: it runs only when asked
/// (<c>dotnet test --project tests/Otomasyon.SharedKernel.Tests -- --filter-class "*ExcelReadBenchmark" --explicit only</c>).
/// </summary>
public sealed class ExcelReadBenchmark
{
    private const int Rows = 50_000;
    private const int Columns = 14;

    [Fact(Explicit = true)]
    public void ClosedXML_reads_fifty_thousand_rows_within_the_budget()
    {
        var path = Path.Combine(Path.GetTempPath(), "otomasyon-excel-50000.xlsx");
        var write = Stopwatch.StartNew();
        Write(path);
        write.Stop();

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var peakBefore = process.PeakWorkingSet64;
        var managedBefore = GC.GetTotalMemory(forceFullCollection: true);
        var maxManaged = managedBefore;

        var read = Stopwatch.StartNew();
        var cells = 0L;
        using (var workbook = new XLWorkbook(path))
        {
            var sheet = workbook.Worksheet(1);
            foreach (var row in sheet.RowsUsed())
            {
                for (var column = 1; column <= Columns; column++)
                {
                    var text = row.Cell(column).GetFormattedString();
                    if (text.Length > 0)
                    {
                        cells++;
                    }
                }

                if (row.RowNumber() % 10_000 == 0)
                {
                    maxManaged = Math.Max(maxManaged, GC.GetTotalMemory(forceFullCollection: false));
                }
            }

            maxManaged = Math.Max(maxManaged, GC.GetTotalMemory(forceFullCollection: false));
        }

        read.Stop();
        process.Refresh();
        var peak = process.PeakWorkingSet64;

        var report = new StringBuilder()
            .AppendLine(CultureInfo.InvariantCulture, $"EXCEL read benchmark: {Rows} rows x {Columns} columns, file {new FileInfo(path).Length / 1024} KB")
            .AppendLine(CultureInfo.InvariantCulture, $"write (ClosedXML) {write.Elapsed.TotalSeconds:0.00} s")
            .AppendLine(CultureInfo.InvariantCulture, $"read (ClosedXML) {read.Elapsed.TotalSeconds:0.00} s, {cells} non-empty cells")
            .AppendLine(CultureInfo.InvariantCulture, $"managed heap max {maxManaged / 1024 / 1024} MB (before {managedBefore / 1024 / 1024} MB)")
            .AppendLine(CultureInfo.InvariantCulture, $"process peak working set {peak / 1024 / 1024} MB (before the read {peakBefore / 1024 / 1024} MB)")
            .ToString();
        File.WriteAllText(Path.Combine(Path.GetTempPath(), "otomasyon-excel-read.txt"), report);
        TestContext.Current.SendDiagnosticMessage(report);

        Assert.Equal((long)(Rows + 1) * Columns - (Rows / 2), cells);
        Assert.True(read.Elapsed < TimeSpan.FromSeconds(15), report);
        Assert.True(peak < 500L * 1024 * 1024, report);
    }

    /// <summary>The card template's shape: codes as text, a price as a number, a blank note on every other row.</summary>
    private static void Write(string path)
    {
        string[] headers =
        [
            "Marka", "Kategori", "Tam kod", "Ad", "Birim", "Takip tipi", "Barkodlar", "Alternatif kodlar",
            "Tercih edilen tedarikçi", "Liste fiyatı", "Para birimi", "Not", "Aktif", "İç kod",
        ];

        using var workbook = new XLWorkbook();
        var sheet = workbook.AddWorksheet("Ürün kartları");
        for (var column = 0; column < Columns; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
        }

        for (var i = 0; i < Rows; i++)
        {
            var row = i + 2;
            sheet.Cell(row, 1).Value = i % 3 == 0 ? "SKF" : "FAG";
            sheet.Cell(row, 2).Value = "Rulman";
            sheet.Cell(row, 3).Value = $"{6000 + (i % 4000)} 2RS C{i % 5}";
            sheet.Cell(row, 4).Value = $"Rulman {i}";
            sheet.Cell(row, 5).Value = "Adet";
            sheet.Cell(row, 6).Value = "Yok";
            sheet.Cell(row, 7).Value = $"869{i:D10}";
            sheet.Cell(row, 8).Value = $"ALT-{i}";
            sheet.Cell(row, 9).Value = "C0001";
            sheet.Cell(row, 10).Value = 12.5 + i;
            sheet.Cell(row, 11).Value = "TRY";
            if (i % 2 == 0)
            {
                sheet.Cell(row, 12).Value = "Not";
            }

            sheet.Cell(row, 13).Value = "Evet";
            sheet.Cell(row, 14).Value = $"RUL-{i:D6}";
        }

        workbook.SaveAs(path);
    }
}
