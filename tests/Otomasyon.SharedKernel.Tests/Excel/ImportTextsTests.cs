using Otomasyon.SharedKernel.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ImportTextsTests
{
    private static ImportReport Report(
        int created = 0, int updated = 0, int unchanged = 0, int invalid = 0, int shown = 0, int total = 0, bool committed = false,
        string hash = "H", string? stopped = null, int written = 0) =>
        new("deneme", ImportMode.AddOnly, committed, hash, Guid.Empty, created + updated + unchanged + invalid, created, updated, unchanged, invalid,
            [.. Enumerable.Range(2, shown).Select(row => new ImportIssue(row, "Kod", "Hatalı"))], total, [], [], stopped, written);

    [Fact]
    public void Chips_name_a_dry_run_and_a_write_differently()
    {
        Assert.Equal([("Yeni", 3), ("Güncellenecek", 1), ("Aynı", 5), ("Hatalı", 2)], ImportTexts.Chips(Report(3, 1, 5, 2)));
        Assert.Equal([("Yazıldı", 3), ("Güncellendi", 1), ("Aynı", 5), ("Hatalı", 0)], ImportTexts.Chips(Report(3, 1, 5, committed: true)));
    }

    [Fact]
    public void A_cut_error_table_says_how_many_more_there_are()
    {
        Assert.Equal("… ve 1.340 hata daha (hata raporunda hepsi var).", ImportTexts.MoreIssues(Report(invalid: 1540, shown: 200, total: 1540)));
        Assert.Null(ImportTexts.MoreIssues(Report(invalid: 3, shown: 3, total: 3)));
    }

    [Fact]
    public void Writing_needs_a_clean_dry_run_of_the_same_file_with_something_to_write()
    {
        Assert.True(ImportTexts.CanWrite(Report(created: 2), "H"));
        Assert.False(ImportTexts.CanWrite(Report(created: 2), "başka"));
        Assert.False(ImportTexts.CanWrite(Report(created: 2, invalid: 1), "H"));
        Assert.False(ImportTexts.CanWrite(Report(unchanged: 4), "H"));
        Assert.False(ImportTexts.CanWrite(Report(created: 2, committed: true), "H"));
        Assert.False(ImportTexts.CanWrite(null, "H"));
    }

    [Fact]
    public void Writing_also_needs_the_dry_run_to_be_of_the_template_and_parameter_on_the_screen_now()
    {
        var tried = ImportTexts.RequestKey("acilis-stogu", ImportTexts.OpeningDateQuery(new DateOnly(2026, 12, 15)));

        Assert.True(ImportTexts.CanWrite(Report(created: 2), "H", tried, ImportTexts.RequestKey("acilis-stogu", "openingDate=2026-12-15")));
        Assert.False(ImportTexts.CanWrite(Report(created: 2), "H", tried, ImportTexts.RequestKey("acilis-stogu", "openingDate=2026-12-01")));
        Assert.False(ImportTexts.CanWrite(Report(created: 2), "H", tried, ImportTexts.RequestKey("raflar", null)));
        Assert.False(ImportTexts.CanWrite(Report(created: 2), "H", null, tried));
        Assert.False(ImportTexts.CanWrite(Report(created: 2), "başka", tried, tried));
    }

    [Theory]
    [InlineData("2026-12-15", null)]
    [InlineData("2026-11-01", null)]
    [InlineData("2026-12-16", "Açılış tarihi bugünden sonra olamaz.")]
    [InlineData(null, "Açılış tarihi seçin.")]
    public void A_future_or_missing_opening_date_says_why_the_buttons_wait(string? date, string? error) =>
        Assert.Equal(error, ImportTexts.OpeningDateError(
            date is null ? null : DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), new DateOnly(2026, 12, 15)));

    [Fact]
    public void A_write_without_an_answer_drops_the_dry_run_so_it_cannot_be_written_again()
    {
        var unanswered = ImportTexts.FailedWrite("Sunucuya ulaşılamadı.", noAnswer: true, fileChanged: false);
        Assert.Equal((false, ImportTexts.WriteUnanswered), unanswered);
        Assert.Contains("\"Dene\"", ImportTexts.WriteUnanswered, StringComparison.Ordinal);

        Assert.Equal((false, ImportTexts.FileChanged), ImportTexts.FailedWrite("Dosya farklı.", noAnswer: false, fileChanged: true));

        // An answered refusal (409 "Başka bir içe aktarım sürüyor") keeps the dry run: nothing was written.
        Assert.Equal((true, "Başka bir içe aktarım sürüyor."), ImportTexts.FailedWrite("Başka bir içe aktarım sürüyor.", noAnswer: false, fileChanged: false));
    }

    [Fact]
    public void The_result_line_counts_with_turkish_separators()
    {
        Assert.Equal("2.318 kayıt yazıldı (2.000 yeni, 318 güncellendi).", ImportTexts.Result(Report(2000, 318, committed: true)));
        Assert.Equal("Yazılacak değişiklik yoktu.", ImportTexts.Result(Report(unchanged: 3, committed: true)));
        Assert.Equal("Yazılmadı: 2 hatalı satır var.", ImportTexts.Result(Report(invalid: 2)));
        Assert.Equal("500 kayıt yazıldıktan sonra durdu: bağlantı koptu", ImportTexts.Result(Report(stopped: "bağlantı koptu", written: 500)));
    }

    [Theory]
    [InlineData("liste.xlsx", 1024, null)]
    [InlineData("LISTE.XLSX", 1024, null)]
    [InlineData("liste.xls", 1024, ImportTexts.NotExcel)]
    [InlineData("liste.csv", 1024, ImportTexts.NotExcel)]
    [InlineData("liste.xlsx", 0, ImportTexts.NotExcel)]
    [InlineData("liste.xlsx", 40L * 1024 * 1024 + 1, ImportTexts.FileTooLarge)]
    public void A_file_is_checked_before_it_is_read(string name, long size, string? refusal) =>
        Assert.Equal(refusal, ImportTexts.CheckFile(name, size));

    [Fact]
    public void The_opening_date_goes_to_the_query_as_an_iso_date()
    {
        Assert.Equal("openingDate=2026-12-01", ImportTexts.OpeningDateQuery(new DateOnly(2026, 12, 1)));
        Assert.Equal("Giriş tarihi boş satırlara yazılır.", ImportTexts.OpeningDateHelp);
    }

    [Fact]
    public void A_column_is_listed_with_its_mark_and_the_other_headers_it_is_read_under()
    {
        Assert.Equal("Miktar * (ya da Stok)", ImportTexts.ColumnLabel(new ImportColumnInfo("Miktar", true, "", "", false, ["Stok"])));
        Assert.Equal(
            "Muhafaza durumu (ya da Muhafaza_Durumu, Muhafaza Durumu)",
            ImportTexts.ColumnLabel(new ImportColumnInfo("Muhafaza durumu", false, "", "", false, ["Muhafaza_Durumu", "Muhafaza Durumu"])));
        Assert.Equal("Kod *", ImportTexts.ColumnLabel(new ImportColumnInfo("Kod", true, "", "", true)));
        Assert.Equal("Ad", ImportTexts.ColumnLabel(new ImportColumnInfo("Ad", false, "", "", false)));
    }

    [Theory]
    [InlineData("2026-12-15", "2026-12-15", true)]
    [InlineData("2026-11-01", "2026-12-15", true)]
    [InlineData("2026-12-16", "2026-12-15", false)]
    public void An_opening_date_is_ready_unless_it_is_in_the_future(string date, string today, bool ready) =>
        Assert.Equal(ready, ImportTexts.OpeningDateReady(DateOnly.Parse(date, System.Globalization.CultureInfo.InvariantCulture), DateOnly.Parse(today, System.Globalization.CultureInfo.InvariantCulture)));
}
