using ClosedXML.Excel;
using Otomasyon.Infrastructure.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ExcelBuilderTests
{
    private static readonly ExcelColumn[] Columns =
    [
        new("Kod", ExcelColumnKind.Code, Required: true, Description: "Raf kodu", Example: "A01", IsKey: true),
        new("Ad"),
        new("Fiyat", ExcelColumnKind.Number),
        new("Tarih", ExcelColumnKind.Date),
        new("Aktif", ExcelColumnKind.Boolean),
    ];

    [Fact]
    public void The_header_row_is_bold_frozen_and_filtered_and_code_columns_are_text()
    {
        using var workbook = Build(writer => writer.Add(["0012", "Rulman", 12.5m, new DateOnly(2026, 12, 9), true]));
        var sheet = workbook.Worksheet(1);

        Assert.True(sheet.Cell(1, 1).Style.Font.Bold);
        Assert.Equal(1, sheet.SheetView.SplitRow);
        Assert.True(sheet.AutoFilter.IsEnabled);
        Assert.Equal("@", sheet.Column(1).Style.NumberFormat.Format);
        Assert.Equal(XLDataType.Text, sheet.Cell(2, 1).DataType);
        Assert.Equal("0012", sheet.Cell(2, 1).GetText());
        Assert.Equal(12.5, sheet.Cell(2, 3).GetDouble());
        Assert.Equal(new DateTime(2026, 12, 9), sheet.Cell(2, 4).GetDateTime());
        Assert.Equal("dd.MM.yyyy", sheet.Column(4).Style.NumberFormat.Format);
        Assert.Equal("Evet", sheet.Cell(2, 5).GetText());
    }

    [Theory]
    [InlineData("=1+1")]
    [InlineData("+90 212 555 00 00")]
    [InlineData("-HAYIR")]
    [InlineData("@SUM(A1)")]
    public void Text_that_looks_like_a_formula_is_written_as_text(string text)
    {
        using var workbook = Build(writer => writer.Add(["A01", text]));
        var cell = workbook.Worksheet(1).Cell(2, 2);

        Assert.False(cell.HasFormula);
        Assert.Equal(XLDataType.Text, cell.DataType);
        Assert.Equal(text, cell.GetText());
    }

    [Fact]
    public void A_moment_is_written_in_istanbul_time_whatever_offset_it_was_stored_with()
    {
        // 22:30 UTC on 8 December is 01:30 on 9 December in Istanbul (UTC+3): the screens show the 9th.
        using var workbook = Build(writer => writer.Add(["A01", "x", null, new DateTimeOffset(2026, 12, 8, 22, 30, 0, TimeSpan.Zero)]));

        Assert.Equal(new DateTime(2026, 12, 9, 1, 30, 0), workbook.Worksheet(1).Cell(2, 4).GetDateTime());
    }

    [Fact]
    public void A_negative_number_stays_a_number()
    {
        using var workbook = Build(writer => writer.Add(["A01", "x", -3.5m]));

        Assert.Equal(XLDataType.Number, workbook.Worksheet(1).Cell(2, 3).DataType);
        Assert.Equal(-3.5, workbook.Worksheet(1).Cell(2, 3).GetDouble());
    }

    [Fact]
    public void The_guide_sheet_lists_the_columns_and_an_example_and_the_reader_ignores_it()
    {
        using var builder = new ExcelBuilder();
        builder.AddSheet("Raflar", Columns);
        builder.AddGuide(Columns, "Raflar");
        var bytes = builder.ToArray();

        using (var workbook = new XLWorkbook(new MemoryStream(bytes)))
        {
            var guide = workbook.Worksheet(ExcelLimits.GuideSheet);
            Assert.Equal("Sütun", guide.Cell(3, 1).GetText());
            Assert.Equal("Kod", guide.Cell(4, 1).GetText());
            Assert.Equal("Evet", guide.Cell(4, 2).GetText());
            Assert.Equal("A01", guide.Cell(4, 4).GetText());
            Assert.Equal("Evet", guide.Cell(4, 5).GetText());
        }

        // The blank template has no data row: the example sits on the guide sheet only.
        var read = ExcelSheetReader.Read(new MemoryStream(bytes), Columns);
        Assert.Equal(ExcelSheetReader.NoDataRows, read.Error);
    }

    [Fact]
    public void The_guide_sheet_names_the_other_headers_a_column_is_read_under()
    {
        ExcelColumn[] aliased =
        [
            new("Miktar", ExcelColumnKind.Number, Required: true, Description: "Raftaki miktar.") { Aliases = ["Stok"] },
            new("Muhafaza durumu", Description: "Boşsa Belirtilmemiş.") { Aliases = ["Muhafaza_Durumu", "Muhafaza Durumu"] },
            new("Raf kodu", Description: "Raf."),
        ];
        using var builder = new ExcelBuilder();
        builder.AddSheet("Açılış stoğu", aliased);
        builder.AddGuide(aliased, "Açılış stoğu");

        using var workbook = new XLWorkbook(new MemoryStream(builder.ToArray()));
        var guide = workbook.Worksheet(ExcelLimits.GuideSheet);
        Assert.Equal("Raftaki miktar. Dosyada Stok başlığıyla da okunur.", guide.Cell(4, 3).GetText());
        Assert.Equal("Boşsa Belirtilmemiş. Dosyada Muhafaza_Durumu ya da Muhafaza Durumu başlığıyla da okunur.", guide.Cell(5, 3).GetText());
        Assert.Equal("Raf.", guide.Cell(6, 3).GetText());
    }

    [Fact]
    public void What_the_builder_writes_the_reader_reads_back()
    {
        using var builder = new ExcelBuilder();
        var writer = builder.AddSheet("Raflar", Columns);
        writer.Add(["0012", "=1+1", 1.5m, new DateOnly(2026, 12, 9), false]);
        writer.Add(["6004 ZZ", "İç ışık", null, null, true]);
        var bytes = builder.ToArray();

        var sheet = ExcelSheetReader.Read(new MemoryStream(bytes), Columns);

        Assert.Null(sheet.Error);
        Assert.Equal(2, sheet.Rows.Count);
        Assert.Equal("0012", sheet.Rows[0]["Kod"]);
        Assert.Equal("=1+1", sheet.Rows[0]["Ad"]);
        Assert.Equal("1.5", sheet.Rows[0]["Fiyat"]);
        Assert.Equal("2026-12-09", sheet.Rows[0]["Tarih"]);
        Assert.Equal("Hayır", sheet.Rows[0]["Aktif"]);
        Assert.Equal("6004 ZZ", sheet.Rows[1]["Kod"]);
        Assert.Equal("İç ışık", sheet.Rows[1]["Ad"]);
    }

    private static XLWorkbook Build(Action<ExcelSheetWriter> fill)
    {
        using var builder = new ExcelBuilder();
        fill(builder.AddSheet("Veri", Columns));
        return new XLWorkbook(new MemoryStream(builder.ToArray()));
    }
}
