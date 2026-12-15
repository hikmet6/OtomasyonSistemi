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
            sheet.Cell(2, 2).Value = false;
            sheet.Cell(2, 3).Value = new DateTime(2026, 12, 9);
        });

        var row = ExcelSheetReader.Read(file, Columns).Rows[0];

        Assert.Equal("Evet", row["Lokasyon kodu"]);
        Assert.Equal("Hayır", row["Raf kodu"]);
        Assert.Equal("2026-12-09", row["Not"]);
        Assert.Empty(row.Issues);
    }

    [Fact]
    public void A_date_in_a_code_column_is_a_row_issue_not_a_code()
    {
        // Excel turns "6-04" typed in a General cell into a date; pasted with its format it would become a code "2026-06-04".
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(2, 1).Value = "DEPO1";
            sheet.Cell(2, 2).Value = new DateTime(2026, 6, 4);
        });

        var row = ExcelSheetReader.Read(file, Columns).Rows[0];

        var issue = Assert.Single(row.Issues);
        Assert.Equal(("Raf kodu", "Excel bu kodu tarihe çevirmiş (2026-06-04); hücreyi Metin biçimine alıp kodu yeniden yazın."), (issue.Column, issue.Message));
        Assert.Equal(string.Empty, row["Raf kodu"]);
    }

    [Fact]
    public void The_row_says_which_cells_were_number_cells()
    {
        using var file = ExcelTestFiles.Make(sheet =>
        {
            sheet.Cell(1, 1).Value = "Lokasyon kodu";
            sheet.Cell(1, 2).Value = "Raf kodu";
            sheet.Cell(1, 3).Value = "Not";
            sheet.Cell(2, 1).Value = "1.500";
            sheet.Cell(2, 2).Value = "A01";
            sheet.Cell(2, 3).Value = 1.5;
        });

        var row = ExcelSheetReader.Read(file, Columns).Rows[0];

        Assert.False(row.IsNumber("Lokasyon kodu"));
        Assert.True(row.IsNumber("Not"));
        Assert.False(ExcelValue.TryDecimal(row, "Lokasyon kodu", out _, out var error));
        Assert.StartsWith("Belirsiz sayı", error, StringComparison.Ordinal);
        Assert.True(ExcelValue.TryDecimal(row, "Not", out var number, out _));
        Assert.Equal(1.5m, number);
    }

    [Fact]
    public void A_hidden_first_sheet_is_read_with_a_warning()
    {
        using var file = ExcelTestFiles.Make(
            sheet =>
            {
                sheet.Cell(1, 1).Value = "Lokasyon kodu";
                sheet.Cell(1, 2).Value = "Raf kodu";
                sheet.Cell(2, 1).Value = "DEPO1";
                sheet.Cell(2, 2).Value = "A01";
                sheet.Hide();
            },
            workbook => workbook.AddWorksheet(ExcelLimits.GuideSheet).SetTabActive());

        var sheet = ExcelSheetReader.Read(file, Columns);

        Assert.Equal("A01", sheet.Rows[0]["Raf kodu"]);
        Assert.Contains("Okunan ilk sayfa (Veri) gizli; gizli sayfanın satırları okundu.", sheet.Warnings);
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

    [Fact]
    public void A_sheet_with_more_cells_than_the_limit_is_refused_before_it_is_loaded()
    {
        // 2,000 rows × 1,001 formatted blank cells: a few MB of XML that packs to little, under every size cap.
        using var file = Package(sheet =>
        {
            var row = "<row>" + string.Concat(Enumerable.Repeat("<c s=\"1\"/>", 1_001)) + "</row>";
            for (var r = 0; r < 2_000; r++)
            {
                sheet.Write(row);
            }
        });
        var before = GC.GetTotalMemory(forceFullCollection: true);

        var error = ExcelSheetReader.Read(file, Columns).Error;

        Assert.Equal(ExcelSheetReader.TooManyCells, error);
        Assert.True(file.Length < ExcelLimits.MaxFileBytes / 10, $"{file.Length} bytes");
        Assert.True(GC.GetTotalMemory(forceFullCollection: true) - before < 50L * 1024 * 1024);
    }

    [Fact]
    public void A_shared_string_part_above_its_own_cap_is_refused()
    {
        using var file = Package(
            sheet => sheet.Write("<row><c r=\"A1\" t=\"s\"><v>0</v></c></row>"),
            ("xl/sharedStrings.xml", writer =>
            {
                writer.Write("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>");
                var block = new string('a', 1024 * 1024);
                for (var i = 0; i <= ExcelLimits.MaxSharedStringBytes / block.Length; i++)
                {
                    writer.Write(block);
                }

                writer.Write("</t></si></sst>");
            }));

        Assert.Equal(ExcelSheetReader.TooLargeUnpacked, ExcelSheetReader.Read(file, Columns).Error);
    }

    [Fact]
    public void An_entity_bomb_in_the_shared_strings_is_refused_without_expanding_it()
    {
        const string laughs = "<?xml version=\"1.0\"?><!DOCTYPE lolz [<!ENTITY lol \"lol\">"
            + "<!ENTITY lol2 \"&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;&lol;\">"
            + "<!ENTITY lol3 \"&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;&lol2;\">"
            + "<!ENTITY lol4 \"&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;&lol3;\">"
            + "<!ENTITY lol5 \"&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;&lol4;\">"
            + "<!ENTITY lol6 \"&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;&lol5;\">"
            + "<!ENTITY lol7 \"&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;&lol6;\">"
            + "<!ENTITY lol8 \"&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;&lol7;\">"
            + "<!ENTITY lol9 \"&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;&lol8;\">]>"
            + "<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>&lol9;</t></si></sst>";
        using var file = Package(
            sheet => sheet.Write("<row><c r=\"A1\" t=\"s\"><v>0</v></c></row>"),
            ("xl/sharedStrings.xml", writer => writer.Write(laughs)));
        var watch = System.Diagnostics.Stopwatch.StartNew();

        Assert.Equal(ExcelSheetReader.NotExcel, ExcelSheetReader.Read(file, Columns).Error);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), watch.Elapsed.ToString());
    }

    [Fact]
    public void A_macro_enabled_content_type_is_refused()
    {
        using var file = Package(
            sheet => sheet.Write("<row><c r=\"A1\" t=\"inlineStr\"><is><t>Lokasyon kodu</t></is></c></row>"),
            contentType: "application/vnd.ms-excel.sheet.macroEnabled.main+xml");

        Assert.Equal(ExcelSheetReader.Macro, ExcelSheetReader.Read(file, Columns).Error);
    }

    // NF-3: the caps go by what a part is, not by its name. ClosedXML finds a sheet through the workbook's relationships,
    // so a sheet stored elsewhere, even without the .xml extension, is still counted.
    [Theory]
    [InlineData("xl/data/veri.xml")]
    [InlineData("xl/data/veri.dat")]
    public void A_sheet_under_another_name_is_held_to_the_cell_cap(string sheetPath)
    {
        using var file = Package(
            sheet =>
            {
                var row = "<row>" + string.Concat(Enumerable.Repeat("<c s=\"1\"/>", 1_001)) + "</row>";
                for (var r = 0; r < 2_000; r++)
                {
                    sheet.Write(row);
                }
            },
            sheetPath: sheetPath);

        Assert.Equal(ExcelSheetReader.TooManyCells, ExcelSheetReader.Read(file, Columns).Error);
    }

    [Fact]
    public void A_sheet_under_another_name_is_held_to_the_row_cap()
    {
        using var file = Package(
            sheet =>
            {
                for (var r = 0; r <= ExcelLimits.MaxRows + 1_000; r++)
                {
                    sheet.Write("<row/>");
                }
            },
            sheetPath: "xl/data/veri.dat");

        Assert.Equal(ExcelSheetReader.TooManyRows, ExcelSheetReader.Read(file, Columns).Error);
    }

    [Theory]
    [InlineData("xl/metinler.xml", false)]
    [InlineData("xl/metinler.dat", true)]
    public void Shared_strings_under_another_name_are_held_to_their_own_cap(string path, bool typed)
    {
        using var file = Package(
            sheet => sheet.Write("<row><c r=\"A1\" t=\"s\"><v>0</v></c></row>"),
            (path, writer =>
            {
                writer.Write("<sst xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><si><t>");
                var block = new string('a', 1024 * 1024);
                for (var i = 0; i <= ExcelLimits.MaxSharedStringBytes / block.Length; i++)
                {
                    writer.Write(block);
                }

                writer.Write("</t></si></sst>");
            }),
            extraType: typed ? "application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml" : null);

        Assert.Equal(ExcelSheetReader.TooLargeUnpacked, ExcelSheetReader.Read(file, Columns).Error);
    }

    /// <summary>
    /// A bare package written part by part (no ClosedXML), for the checks made before ClosedXML loads a file: the content
    /// types, a workbook and its relationships, one worksheet at <paramref name="sheetPath"/> whose <c>sheetData</c>
    /// <paramref name="rows"/> writes, and an extra part (with <paramref name="extraType"/> as its content type, if given).
    /// </summary>
    private static MemoryStream Package(
        Action<StreamWriter> rows, (string Name, Action<StreamWriter> Write)? extra = null,
        string contentType = "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml",
        string sheetPath = "xl/worksheets/sheet1.xml", string? extraType = null)
    {
        const string sheetType = "application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml";
        var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            void Part(string name, Action<StreamWriter> write)
            {
                using var writer = new StreamWriter(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
                write(writer);
            }

            var extraOverride = extra is { } typedPart && extraType is not null
                ? $"<Override PartName=\"/{typedPart.Name}\" ContentType=\"{extraType}\"/>"
                : string.Empty;
            Part("[Content_Types].xml", w => w.Write(
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">"
                + "<Default Extension=\"xml\" ContentType=\"application/xml\"/>"
                + $"<Override PartName=\"/xl/workbook.xml\" ContentType=\"{contentType}\"/>"
                + $"<Override PartName=\"/{sheetPath}\" ContentType=\"{sheetType}\"/>{extraOverride}</Types>"));
            Part("xl/workbook.xml", w => w.Write("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"/>"));
            Part("xl/_rels/workbook.xml.rels", w => w.Write(
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">"
                + "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" "
                + $"Target=\"/{sheetPath}\"/></Relationships>"));
            Part(sheetPath, w =>
            {
                w.Write("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheetData>");
                rows(w);
                w.Write("</sheetData></worksheet>");
            });
            if (extra is { } part)
            {
                Part(part.Name, part.Write);
            }
        }

        memory.Position = 0;
        return memory;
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

    // Issue 14: the owner's own stock file names its columns its own way; a column may be read under other headers too.
    private static readonly ExcelColumn[] Aliased =
    [
        new("Tam kod", ExcelColumnKind.Code, Required: true) { Aliases = ["Ürün Adı"] },
        new("Miktar", ExcelColumnKind.Number, Required: true) { Aliases = ["Stok"] },
        new("Muhafaza durumu") { Aliases = ["Muhafaza_Durumu", "Muhafaza Durumu"] },
        new("Lokasyon kodu") { Aliases = ["Lokasyon"] },
    ];

    [Fact]
    public void A_column_is_read_under_its_alias_and_answers_to_its_own_header()
    {
        using var file = ExcelTestFiles.Text(["ÜRÜN ADI", "stok", "Muhafaza_Durumu"], ["6004 ZZ C3", "16", "Kutulu"]);

        var sheet = ExcelSheetReader.Read(file, Aliased);

        Assert.Null(sheet.Error);
        Assert.Empty(sheet.Warnings);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(("6004 ZZ C3", "16", "Kutulu"), (row["Tam kod"], row["Miktar"], row["Muhafaza durumu"]));
        Assert.True(sheet.HasColumn("Tam kod"));
        Assert.True(sheet.HasColumn("Muhafaza durumu"));
        Assert.False(sheet.HasColumn("Stok"));
        Assert.Equal(["ÜRÜN ADI", "stok", "Muhafaza_Durumu"], sheet.FileHeaders);
    }

    [Fact]
    public void Own_headers_and_aliases_mix_in_one_file()
    {
        using var file = ExcelTestFiles.Text(["Tam kod", "Stok", "Muhafaza Durumu", "Lokasyon", "Üretim Tarihi"], ["6306", "12", "Açık", "DEPO1", "01.01.2026"]);

        var sheet = ExcelSheetReader.Read(file, Aliased);

        Assert.Null(sheet.Error);
        var row = Assert.Single(sheet.Rows);
        Assert.Equal(("6306", "12", "Açık", "DEPO1"), (row["Tam kod"], row["Miktar"], row["Muhafaza durumu"], row["Lokasyon kodu"]));
        Assert.Equal(["Tanınmayan sütun yok sayıldı: Üretim Tarihi."], sheet.Warnings);
    }

    [Fact]
    public void Two_headers_naming_one_column_are_a_file_error()
    {
        using var file = ExcelTestFiles.Text(["Tam kod", "Stok", "Miktar"], ["6306", "12", "12"]);

        var sheet = ExcelSheetReader.Read(file, Aliased);

        Assert.Equal("İki sütun aynı alanı gösteriyor: Stok, Miktar. Birini silin.", sheet.Error);
    }

    [Fact]
    public void An_alias_is_folded_but_an_underscore_is_not_a_blank()
    {
        ExcelColumn[] onlyUnderscore = [new("Tam kod", Required: true), new("Muhafaza durumu") { Aliases = ["Muhafaza_Durumu"] }];
        using var spaced = ExcelTestFiles.Text(["Tam kod", "muhafaza  durumu"], ["6306", "Açık"]);
        using var underscored = ExcelTestFiles.Text(["Tam kod", "MUHAFAZA_DURUMU"], ["6306", "Açık"]);
        using var other = ExcelTestFiles.Text(["Tam kod", "Muhafaza-Durumu"], ["6306", "Açık"]);

        Assert.Equal("Açık", ExcelSheetReader.Read(spaced, onlyUnderscore).Rows[0]["Muhafaza durumu"]);
        Assert.Equal("Açık", ExcelSheetReader.Read(underscored, onlyUnderscore).Rows[0]["Muhafaza durumu"]);
        var unknown = ExcelSheetReader.Read(other, onlyUnderscore);
        Assert.Equal(string.Empty, unknown.Rows[0]["Muhafaza durumu"]);
        Assert.Contains("Tanınmayan sütun yok sayıldı: Muhafaza-Durumu.", unknown.Warnings);
    }

    [Fact]
    public void A_missing_required_column_with_aliases_is_named_by_its_own_header_and_its_aliases()
    {
        using var file = ExcelTestFiles.Text(["Ürün Adı"], ["6306"]);
        using var none = ExcelTestFiles.Text(["Renk"], ["Mavi"]);

        var sheet = ExcelSheetReader.Read(file, Aliased);

        Assert.Equal("Gerekli sütun yok: Miktar (ya da Stok). İlk dolu satır sütun başlıkları olmalı.", sheet.Error);
        Assert.Equal(
            "Gerekli sütun yok: Tam kod (ya da Ürün Adı), Miktar (ya da Stok). İlk dolu satır sütun başlıkları olmalı.",
            ExcelSheetReader.Read(none, Aliased).Error);
    }

    [Fact]
    public void A_column_is_shown_as_the_file_wrote_it_with_its_own_header_when_they_differ()
    {
        using var file = ExcelTestFiles.Text(["ürün adı", "Miktar", "MUHAFAZA DURUMU"], ["6306", "12", "Açık"]);

        var sheet = ExcelSheetReader.Read(file, Aliased);

        Assert.Equal("ürün adı (Tam kod)", sheet.ColumnAsWritten("Tam kod"));
        Assert.Equal("Miktar", sheet.ColumnAsWritten("Miktar"));
        Assert.Equal("Muhafaza durumu", sheet.ColumnAsWritten("Muhafaza durumu"));
        Assert.Equal("Lokasyon kodu", sheet.ColumnAsWritten("Lokasyon kodu"));
        Assert.Equal(string.Empty, sheet.ColumnAsWritten(string.Empty));
    }
}
