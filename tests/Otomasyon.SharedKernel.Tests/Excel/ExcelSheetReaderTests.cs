using System.IO.Compression;
using System.Text;
using ClosedXML.Excel;
using Otomasyon.Infrastructure.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ExcelSheetReaderTests
{
    private static readonly ExcelColumn[] Columns =
    [
        new("Lokasyon kodu", Required: true),
        new("Raf kodu", ExcelColumnKind.Code, Required: true),
        new("Not"),
    ];

    [Fact]
    public void Columns_are_matched_by_folded_header_in_any_order()
    {
        using var file = ExcelTestFiles.Text(["  not ", "RAF KODU", "lokasyon  kodu"], ["Bir not", "A01", "DEPO1"]);

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Null(sheet.Error);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal("DEPO1", row["Lokasyon kodu"]);
        Assert.Equal("A01", row["Raf kodu"]);
        Assert.Equal("Bir not", row["Not"]);
    }

    [Fact]
    public void Turkish_letters_in_headers_do_not_matter()
    {
        ExcelColumn[] columns = [new("Müşteri mi", Required: true), new("İç kod")];
        using var file = ExcelTestFiles.Text(["MUSTERI MI", "ic kod"], ["Evet", "X1"]);

        var sheet = ExcelSheetReader.Read(file, columns);

        Assert.Null(sheet.Error);
        Assert.Equal("Evet", sheet.Rows[0]["Müşteri mi"]);
        Assert.Equal("X1", sheet.Rows[0]["İç kod"]);
    }

    [Fact]
    public void A_missing_required_column_is_a_file_error()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Not"], ["DEPO1", "x"]);

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Equal("Gerekli sütun yok: Raf kodu. İlk dolu satır sütun başlıkları olmalı.", sheet.Error);
    }

    [Fact]
    public void An_unknown_column_is_a_warning()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Raf kodu", "Renk"], ["DEPO1", "A01", "Mavi"]);

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Null(sheet.Error);
        Assert.Contains("Tanınmayan sütun yok sayıldı: Renk.", sheet.Warnings);
    }

    [Fact]
    public void A_header_written_twice_is_a_file_error()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Raf kodu", "RAF KODU"], ["DEPO1", "A01", "A02"]);

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.StartsWith("Sütun başlığı iki kez yazılmış", sheet.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_rows_are_skipped_and_row_numbers_are_the_excel_numbers()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(3, 1).Value = "Lokasyon kodu";
            sheet.Cell(3, 2).Value = "Raf kodu";
            sheet.Cell(4, 1).Value = "DEPO1";
            sheet.Cell(4, 2).Value = "A01";
            sheet.Cell(6, 1).Value = "DEPO1";
            sheet.Cell(6, 2).Value = "A02";
            sheet.Cell(7, 1).Value = "   ";
        });

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Null(sheet.Error);
        Assert.Equal([4, 6], sheet.Rows.Select(row => row.Number));
    }

    [Fact]
    public void A_number_cell_reads_without_a_trailing_zero_and_a_text_cell_keeps_its_leading_zero()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(1, 3).Value = "Not";
            sheet.Cell(2, 1).Value = "DEPO1";
            sheet.Cell(2, 2).Value = 6204;
            sheet.Cell(2, 3).Value = 1.5;
            sheet.Cell(3, 1).Value = "DEPO1";
            sheet.Cell(3, 2).Value = "0012";
            sheet.Cell(3, 3).Value = 8690000000001d;
        });

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Equal("6204", sheet.Rows[0]["Raf kodu"]);
        Assert.Equal("1.5", sheet.Rows[0]["Not"]);
        Assert.Equal("0012", sheet.Rows[1]["Raf kodu"]);
        Assert.Equal("8690000000001", sheet.Rows[1]["Not"]);
    }

    [Fact]
    public void Dates_and_booleans_read_as_text()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(1, 3).Value = "Not";
            sheet.Cell(2, 1).Value = true;
            sheet.Cell(2, 2).Value = new DateTime(2026, 12, 9);
            sheet.Cell(2, 3).Value = false;
        });

        var row = ExcelSheetReader.Read(file, Columns).Rows[0];

        Assert.Equal("Evet", row["Lokasyon kodu"]);
        Assert.Equal("2026-12-09", row["Raf kodu"]);
        Assert.Equal("Hayır", row["Not"]);
    }

    [Fact]
    public void A_formula_is_read_from_its_stored_value_and_one_without_a_value_is_a_row_issue()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(2, 1).Value = "DEPO1";
            sheet.Cell(2, 2).FormulaA1 = "\"A\"&\"01\"";
            sheet.Cell(3, 1).Value = "DEPO1";
            sheet.Cell(3, 2).Value = "A02";
        });

        // Excel stores the computed value next to the formula; ClosedXML (and some other tools) store none.
        using var withValue = AddCachedValue(file, "A01");
        Assert.Equal("A01", ExcelSheetReader.Read(withValue, Columns).Rows[0]["Raf kodu"]);

        var sheet = ExcelSheetReader.Read(file, Columns);
        var issue = Assert.Single(sheet.Rows[0].Issues);
        Assert.Equal("Raf kodu", issue.Column);
        Assert.Equal("Formül içeren hücre; değer olarak yapıştırın.", issue.Message);
        Assert.Empty(sheet.Rows[1].Issues);
    }

    [Fact]
    public void A_file_that_is_not_xlsx_is_a_file_error()
    {
        using var csv = new MemoryStream(Encoding.UTF8.GetBytes("Lokasyon kodu;Raf kodu\nDEPO1;A01\n"));
        Assert.Equal("Dosya Excel (.xlsx) biçiminde değil.", ExcelSheetReader.Read(csv, Columns).Error);

        using var empty = new MemoryStream();
        Assert.Equal("Dosya Excel (.xlsx) biçiminde değil.", ExcelSheetReader.Read(empty, Columns).Error);

        using var zip = new MemoryStream();
        using (var archive = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using var writer = new StreamWriter(archive.CreateEntry("readme.txt").Open());
            writer.Write("not a workbook");
        }

        Assert.Equal("Dosya Excel (.xlsx) biçiminde değil.", ExcelSheetReader.Read(zip, Columns).Error);
    }

    [Fact]
    public void A_header_only_file_has_no_data_rows()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Raf kodu"]);

        Assert.Equal("Dosyada veri satırı yok.", ExcelSheetReader.Read(file, Columns).Error);
    }

    [Fact]
    public void A_cell_longer_than_the_limit_is_a_row_issue()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Raf kodu", "Not"], ["DEPO1", "A01", new string('x', 1001)]);

        var row = ExcelSheetReader.Read(file, Columns).Rows[0];

        Assert.Equal("Not", Assert.Single(row.Issues).Column);
        Assert.Equal(string.Empty, row["Not"]);
    }

    [Fact]
    public void More_rows_than_the_limit_are_refused()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            for (var r = 2; r <= ExcelLimits.MaxRows + 2; r++)
            {
                sheet.Cell(r, 1).Value = "D";
            }
        });

        Assert.Equal(ExcelSheetReader.TooManyRows, ExcelSheetReader.Read(file, Columns).Error);
    }

    [Fact]
    public void A_file_over_forty_megabytes_is_refused_before_it_is_opened()
    {
        using var big = new MemoryStream(new byte[(int)ExcelLimits.MaxFileBytes + 1]);

        Assert.Equal(ExcelSheetReader.TooLarge, ExcelSheetReader.Read(big, Columns).Error);
    }

    [Fact]
    public void Line_breaks_and_control_characters_are_cleaned()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Raf kodu", "Not"], ["DEPO1", "A01", "birinci\nikinci\0 son\t"]);

        Assert.Equal("birinci ikinci son", ExcelSheetReader.Read(file, Columns).Rows[0]["Not"]);
    }

    [Fact]
    public void A_second_sheet_other_than_the_guide_is_a_warning()
    {
        using var file = ExcelTestFiles.Make(
            sheet =>
            {
                sheet.Cell(1, 1).Value = "Lokasyon kodu";
                sheet.Cell(1, 2).Value = "Raf kodu";
                sheet.Cell(2, 1).Value = "DEPO1";
                sheet.Cell(2, 2).Value = "A01";
            },
            workbook =>
            {
                workbook.AddWorksheet(ExcelLimits.GuideSheet);
                workbook.AddWorksheet("Diğer");
            });

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Contains(sheet.Warnings, warning => warning.StartsWith("Dosyada birden çok sayfa var", StringComparison.Ordinal));
    }

    /// <summary>Copies the workbook with <paramref name="value"/> stored as the text result of its formula cells, as Excel saves them.</summary>
    internal static MemoryStream AddCachedValue(MemoryStream source, string value)
    {
        var copy = new MemoryStream();
        source.Position = 0;
        source.CopyTo(copy);
        copy.Position = 0;
        using (var archive = new ZipArchive(copy, ZipArchiveMode.Update, leaveOpen: true))
        {
            foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("xl/worksheets/", StringComparison.Ordinal)).ToList())
            {
                string xml;
                using (var reader = new StreamReader(entry.Open()))
                {
                    xml = reader.ReadToEnd();
                }

                var withValue = System.Text.RegularExpressions.Regex.Replace(xml, "(<x:c [^>]*?)>(<x:f>[^<]*</x:f>)", "$1 t=\"str\">$2<x:v>" + value + "</x:v>");
                var name = entry.FullName;
                entry.Delete();
                using var writer = new StreamWriter(archive.CreateEntry(name).Open());
                writer.Write(withValue);
            }
        }

        copy.Position = 0;
        return copy;
    }

    [Fact]
    public void Cells_of_unknown_columns_are_kept_for_the_error_report()
    {
        using var file = ExcelTestFiles.Text(["Lokasyon kodu", "Renk", "Raf kodu"], ["DEPO1", "Mavi", "A01"]);

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Equal(["Lokasyon kodu", "Renk", "Raf kodu"], sheet.FileHeaders);
        Assert.Equal(["DEPO1", "Mavi", "A01"], sheet.Rows[0].Original);
        Assert.True(sheet.HasColumn("Raf kodu"));
        Assert.False(sheet.HasColumn("Not"));
    }

    [Fact]
    public void An_error_value_is_a_row_issue()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(2, 1).Value = "DEPO1";
            sheet.Cell(2, 2).Value = XLError.NoValueAvailable;
        });

        var issue = Assert.Single(ExcelSheetReader.Read(file, Columns).Rows[0].Issues);
        Assert.Contains("#N/A", issue.Message, StringComparison.Ordinal);
    }
}
