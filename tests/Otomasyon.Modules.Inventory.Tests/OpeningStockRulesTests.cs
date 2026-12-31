using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Tests;

/// <summary>The pure rules of the opening stock import (issue 14, step 4): K2 condition, K3 dates, K4 merging, K7 quantities, K9 keys.</summary>
public sealed class OpeningStockRulesTests
{
    private static readonly DateOnly Today = new(2026, 12, 15);
    private static readonly DateOnly Opening = new(2026, 12, 1);

    private static readonly StorageConditionInfo Open = new(Guid.NewGuid(), "Açık", 1, false, false, true);
    private static readonly StorageConditionInfo Boxed = new(Guid.NewGuid(), "Kutulu", 6, true, false, true);
    private static readonly StorageConditionInfo Bagged = new(Guid.NewGuid(), "Poşetli", 4, false, false, true);
    private static readonly StorageConditionInfo Unspecified = new(Guid.NewGuid(), "Belirtilmemiş", 6, false, true, true);
    private static readonly StorageConditionInfo Retired = new(Guid.NewGuid(), "Çuvallı", 3, false, false, false);
    private static readonly IReadOnlyList<StorageConditionInfo> Conditions = [Open, Boxed, Bagged, Unspecified, Retired];

    [Fact]
    public void The_owners_headers_are_aliases_of_the_template_columns()
    {
        var columns = OpeningStockRules.Columns.ToDictionary(c => c.Header);

        Assert.Equal(
            ["Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi"],
            OpeningStockRules.Columns.Select(c => c.Header));
        Assert.Equal(["Tür"], columns["Kategori"].Aliases);
        Assert.Equal(["Ürün Kodu"], columns["Ana kod"].Aliases);
        Assert.Equal(["Ürün Adı"], columns["Tam kod"].Aliases);
        Assert.Equal(["Stok"], columns["Miktar"].Aliases);
        Assert.Equal(["Muhafaza_Durumu"], columns["Muhafaza durumu"].Aliases);
        Assert.Equal(["Lokasyon"], columns["Lokasyon kodu"].Aliases);
        Assert.Equal(
            ["Marka", "Kategori", "Tam kod", "Miktar", "Birim", "Raf kodu", "Lokasyon kodu"],
            OpeningStockRules.Columns.Where(c => c.Required).Select(c => c.Header));
        Assert.Equal(ExcelColumnKind.Code, columns["Tam kod"].Kind);
        Assert.Equal(ExcelColumnKind.Date, columns["Giriş tarihi"].Kind);
    }

    [Theory]
    [InlineData(null, "2026-12-15")]
    [InlineData("", "2026-12-15")]
    [InlineData("2026-12-01", "2026-12-01")]
    [InlineData("01.09.2026", "2026-09-01")]
    public void The_opening_date_is_the_screens_date_or_today(string? parameter, string expected)
    {
        var (date, problem) = OpeningStockRules.OpeningDate(parameter, Today);

        Assert.Null(problem);
        Assert.Equal(DateOnly.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), date);
    }

    [Theory]
    [InlineData("2026-12-16", "Açılış tarihi ileri bir tarih olamaz.")]
    [InlineData("dün", "Açılış tarihi okunamadı: 'dün'. gg.aa.yyyy biçiminde yazın (ör. 09.12.2026).")]
    public void A_future_or_unreadable_opening_date_is_refused(string parameter, string message) =>
        Assert.Equal(message, OpeningStockRules.OpeningDate(parameter, Today).Problem);

    [Fact]
    public void A_receipt_date_is_the_cell_else_the_opening_date_and_never_in_the_future()
    {
        Assert.Equal((new DateOnly(2026, 9, 1), (string?)null), OpeningStockRules.ReceiptDate("01.09.2026", Opening, Today));
        Assert.Equal((new DateOnly(2026, 9, 1), (string?)null), OpeningStockRules.ReceiptDate("2026-09-01", Opening, Today));
        Assert.Equal((Opening, (string?)null), OpeningStockRules.ReceiptDate("", Opening, Today));
        Assert.Equal((Today, (string?)null), OpeningStockRules.ReceiptDate("15.12.2026", Opening, Today));
        Assert.Equal("Giriş tarihi ileri bir tarih olamaz.", OpeningStockRules.ReceiptDate("16.12.2026", Opening, Today).Problem);
        Assert.StartsWith("Tarih değil: 'yarın'", OpeningStockRules.ReceiptDate("yarın", Opening, Today).Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_blank_condition_is_unspecified_even_where_the_category_tracks_it()
    {
        Assert.Equal(Unspecified.Id, OpeningStockRules.Condition("", tracks: true, Conditions).Id);
        Assert.Equal(Unspecified.Id, OpeningStockRules.Condition("", tracks: false, Conditions).Id);
        Assert.False(OpeningStockRules.Condition("", tracks: false, Conditions).Ignored);
    }

    [Fact]
    public void A_named_condition_is_read_folded_and_an_unknown_or_passive_one_is_refused()
    {
        Assert.Equal(Bagged.Id, OpeningStockRules.Condition("POSETLI", tracks: true, Conditions).Id);
        Assert.Equal(Boxed.Id, OpeningStockRules.Condition(" kutulu ", tracks: true, Conditions).Id);
        Assert.Equal(Unspecified.Id, OpeningStockRules.Condition("Belirtilmemiş", tracks: true, Conditions).Id);
        Assert.Equal(
            "Muhafaza durumu bulunamadı ya da pasif: 'Çuvallı' (Stok › Muhafaza Durumları'ndaki adı yazın).",
            OpeningStockRules.Condition("Çuvallı", tracks: true, Conditions).Problem);
        Assert.Null(OpeningStockRules.Condition("Islak", tracks: true, Conditions).Id);
    }

    [Fact]
    public void Where_the_category_does_not_track_it_a_written_condition_is_ignored_with_a_warning()
    {
        var kutulu = OpeningStockRules.Condition("Kutulu", tracks: false, Conditions);
        var unknown = OpeningStockRules.Condition("Islak", tracks: false, Conditions);
        var unspecified = OpeningStockRules.Condition("belirtilmemis", tracks: false, Conditions);

        Assert.Equal((Unspecified.Id, true, (string?)null), (kutulu.Id, kutulu.Ignored, kutulu.Problem));
        Assert.Equal((Unspecified.Id, true, (string?)null), (unknown.Id, unknown.Ignored, unknown.Problem));
        Assert.False(unspecified.Ignored);
        Assert.Equal(
            "3 satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş yazılacak: 2, 5, 9. satır.",
            OpeningStockRules.IgnoredConditionsWarning([2, 5, 9], written: false));
        Assert.Equal(
            "1 satırda muhafaza yazılı ama kategori takip etmiyor; Belirtilmemiş yazıldı: 4. satır.",
            OpeningStockRules.IgnoredConditionsWarning([4], written: true));
    }

    [Fact]
    public void Two_rows_of_one_card_shelf_condition_and_receipt_date_are_one_balance_whatever_else_they_say()
    {
        const string shelf = "DEPO1/AA07";
        var aa07 = OpeningStockRules.BalanceKey("ORS|K:6004ZZC3", shelf, Boxed.Id, Opening);
        var aa07Again = OpeningStockRules.BalanceKey("ORS|K:6004ZZC3", shelf, Boxed.Id, Opening);
        var gg01Produced2024 = OpeningStockRules.BalanceKey("NSK|K:6306", shelf, Unspecified.Id, Opening);
        var gg01Produced2025 = OpeningStockRules.BalanceKey("NSK|K:6306", shelf, Unspecified.Id, Opening);

        Assert.Equal(aa07, aa07Again);
        Assert.Equal(gg01Produced2024, gg01Produced2025);
        Assert.NotEqual(aa07, OpeningStockRules.BalanceKey("ORS|K:6004ZZC3", shelf, Boxed.Id, Opening.AddDays(-1)));
        Assert.NotEqual(aa07, OpeningStockRules.BalanceKey("ORS|K:6004ZZC3", shelf, Open.Id, Opening));
        Assert.NotEqual(aa07, OpeningStockRules.BalanceKey("ORS|K:6004ZZC3", "DEPO1/AA08", Boxed.Id, Opening));
    }

    [Fact]
    public void The_tally_counts_new_cards_shelves_batches_and_the_rows_that_merge()
    {
        var tally = new OpeningTally();


        tally.Row("ORS|K:6004ZZC3", isNewCard: true, "DEPO1", "ZZ07", newShelf: true, Boxed.Id, Opening);
        tally.Row("ORS|K:6004ZZC3", isNewCard: true, "DEPO1", "ZZ07", newShelf: true, Boxed.Id, Opening);
        tally.Row("ORS|K:6004ZZG100C3", isNewCard: true, "DEPO1", "ZZ07", newShelf: true, Unspecified.Id, Opening);
        tally.Row("SKF|K:62052RSHV7", isNewCard: true, "DEPO1", "ZZ07", newShelf: true, Bagged.Id, Opening);
        tally.Row("NSK|K:6306", isNewCard: true, "DEPO1", "ZZ08", newShelf: true, Unspecified.Id, Opening);
        tally.Row("NSK|K:6306", isNewCard: true, "DEPO1", "ZZ08", newShelf: true, Unspecified.Id, Opening);

        Assert.Equal(
            ["4 yeni kart açılacak.", "2 yeni raf açılacak: DEPO1 / ZZ07, DEPO1 / ZZ08.", "4 parti yazılacak.", "6 satır 4 bakiyede birleşir."],
            tally.Notes());
    }

    [Fact]
    public void Without_anything_new_or_merged_the_tally_only_counts_the_batches()
    {
        var tally = new OpeningTally();
        tally.Row("A|K:1", isNewCard: false, "DEPO1", "AA01", newShelf: false, Boxed.Id, Opening);

        Assert.Equal(["1 parti yazılacak."], tally.Notes());
    }

    [Fact]
    public void A_parts_key_carries_the_import_and_the_part_number_and_fits_the_column()
    {
        var importId = Guid.Parse("0f8fad5b-d9cb-469f-a165-70867728950e");

        Assert.Equal("import-0f8fad5bd9cb469fa16570867728950e-0", OpeningStockRules.PartKey(importId, 0));
        Assert.True(OpeningStockRules.PartKey(importId, 99_999).Length <= MovementRules.KeyLength);
    }

    [Fact]
    public void A_parts_note_keeps_its_opening_date_and_a_fingerprint_of_its_rows()
    {
        var fingerprint = OpeningStockRules.PartFingerprint([2, 3, 7]);
        var note = OpeningStockRules.PartNote(new DateOnly(2026, 12, 1), fingerprint);

        Assert.Equal(16, fingerprint.Length);
        Assert.Equal(fingerprint, OpeningStockRules.PartFingerprint([7, 2, 3]));
        Assert.NotEqual(fingerprint, OpeningStockRules.PartFingerprint([2, 3, 8]));
        Assert.NotEqual(OpeningStockRules.PartFingerprint([12, 3]), OpeningStockRules.PartFingerprint([1, 23]));
        Assert.Equal($"Açılış tarihi: 01.12.2026; satırlar: {fingerprint}", note);
        Assert.Equal((new DateOnly(2026, 12, 1), fingerprint), OpeningStockRules.ReadPartNote(note));
        Assert.Equal((new DateOnly(2026, 12, 1), (string?)null), OpeningStockRules.ReadPartNote("Açılış tarihi: 01.12.2026"));
        Assert.Equal(((DateOnly?)null, (string?)null), OpeningStockRules.ReadPartNote(null));
        Assert.True(note.Length <= MovementRules.NoteLength);
    }

    [Theory]
    [InlineData("16", false, 1, false, 16)]
    [InlineData("1,5", false, 1, true, 1.5)]
    [InlineData("1.5", false, 1, true, 1.5)]
    [InlineData("1.234", true, 1, true, 1.234)]
    [InlineData("2", false, 12, false, 24)]
    public void A_quantity_is_read_and_turned_into_base_units_as_the_posting_will(string text, bool numberCell, decimal factor, bool fraction, decimal expected)
    {
        var (quantity, problem) = OpeningStockRules.Quantity(text, numberCell, factor, fraction);

        Assert.Null(problem);
        Assert.Equal(expected, quantity);
    }

    [Theory]
    [InlineData("0", false, 1, false, "Miktar sıfırdan büyük olmalı.")]
    [InlineData("-3", false, 1, false, "Miktar sıfırdan büyük olmalı.")]
    [InlineData("1,5", false, 1, false, StockQuantityRules.WholeMessage)]
    [InlineData("1.500", false, 1, false, "Belirsiz sayı: '1.500'. Bin beş yüz için 1500, bir buçuk için 1,5 yazın.")]
    [InlineData("1,2345", false, 1, true, "Miktar en çok üç ondalık olabilir.")]
    [InlineData("0,333", false, 0.001, true, StockQuantityRules.ConversionMessage)]
    public void A_quantity_the_posting_would_refuse_is_refused_in_the_dry_run(string text, bool numberCell, decimal factor, bool fraction, string message) =>
        Assert.Equal(message, OpeningStockRules.Quantity(text, numberCell, factor, fraction).Problem);

    [Fact]
    public void A_card_and_shelf_opened_by_another_import_are_refused_with_the_ways_to_correct()
    {
        Assert.Equal(
            "Bu kart bu rafa daha önce açılış olarak yazılmış (DEPO1 / AA07, 09.12.2026). Yarıda kalmış bir yazmayı tamamlıyorsanız aynı "
            + "dosyayı düzeltmeden yeniden yükleyin ya da bu satırı dosyadan silin. Açılış bir kart ve raf için bir kez yazılır: yanlış "
            + "miktarı Raf Sayımı (gerekçe 'Açılış stoğundaki hata'), eksiği Stok Giriş › Düzeltme girişi ile düzeltin.",
            OpeningStockRules.AlreadyOpened("DEPO1", "AA07", new DateOnly(2026, 12, 9)));
    }

    [Fact]
    public void A_base_code_column_that_disagrees_with_the_full_code_is_a_warning_listing_up_to_twenty_rows()
    {
        Assert.Equal(
            "2 satırda Ana kod, Tam koddan okunanla uyuşmuyor: 3. satır (6004 ↔ 6204), 7. satır (6305 ↔ 6306); kart tam koddan okunan ana kodla açılır.",
            OpeningStockRules.BaseCodeWarning([(3, "6004", "6204"), (7, "6305", "6306")]));
        var many = Enumerable.Range(1, 25).Select(i => (i, "1", "2")).ToList();
        Assert.EndsWith("ve 5 satır daha; kart tam koddan okunan ana kodla açılır.", OpeningStockRules.BaseCodeWarning(many), StringComparison.Ordinal);
    }

    [Fact]
    public void A_card_opened_earlier_on_another_shelf_of_the_location_is_a_warning_naming_the_first_five()
    {
        Assert.Equal(
            "2 satırın kartı bu lokasyonda daha önce başka bir rafa açılışla yazılmış: 3. satır: 6204 2RS daha önce DEPO1 / AA70 rafına açılışla yazıldı; "
            + "8. satır: 6305 daha önce DEPO1 / AB01 rafına açılışla yazıldı. İkisi de doğru olabilir; raf kodunu düzelttiyseniz önce eski rafı kontrol edin, yanlışsa Raf Sayımı ile düzeltin.",
            OpeningStockRules.OtherShelfWarning([(3, "6204 2RS", "DEPO1 / AA70"), (8, "6305", "DEPO1 / AB01")]));
        var many = Enumerable.Range(1, 7).Select(i => (i, "6004", "DEPO1 / AA01")).ToList();
        Assert.Contains("5. satır: 6004 daha önce DEPO1 / AA01 rafına açılışla yazıldı ve 2 satır daha.", OpeningStockRules.OtherShelfWarning(many), StringComparison.Ordinal);
    }

    [Fact]
    public void A_receipt_date_before_2000_is_a_warning_not_an_error()
    {
        Assert.True(OpeningStockRules.IsVeryOld(new DateOnly(1999, 12, 31)));
        Assert.False(OpeningStockRules.IsVeryOld(new DateOnly(2000, 1, 1)));
        Assert.Equal(
            "2 satırda giriş tarihi 01.01.2000'den önce: 4, 6. satır. Yazım hatası olabilir; tarih doğruysa böyle yazılır.",
            OpeningStockRules.VeryOldDateWarning([4, 6]));
    }

    [Fact]
    public void Rows_of_lot_tracked_cards_are_a_warning_that_the_opening_has_no_lot() =>
        Assert.Equal("2 satırın kartı lot takipli; açılış lotsuz yazılır: 3, 9. satır.", OpeningStockRules.LotWarning([3, 9]));

    [Fact]
    public void Undefined_affixes_are_listed_with_their_card_counts()
    {
        Assert.Equal(
            "2 tanımsız ek var: HV7 (2 kart), XQ1 (1 kart) (Eşdeğerlik › Tanımsız Ekler'den sözlüğe ekleyin).",
            OpeningStockRules.UndefinedAffixesNote(new Dictionary<string, int> { ["XQ1"] = 1, ["HV7"] = 2 }));
    }
}
