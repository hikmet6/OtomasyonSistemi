using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.IntegrationTests;

/// <summary>The texts and readings the stock operation screens share (issue 11). Pure.</summary>
public sealed class OperationTextsTests
{
    [Theory]
    [InlineData("aa01", "DEPO1", "B:DEPO1:AA01", null)]
    [InlineData(" gelenler ", "DEPO1", "B:DEPO1:GELENLER", null)]
    [InlineData("b:depo1:aa02", "DEPO1", "B:DEPO1:AA02", null)]
    [InlineData("B:MAGAZA:AA02", "DEPO1", null, BinInput.OtherLocation)]
    [InlineData("B:DEPO1", "DEPO1", null, BinInput.UnreadableLabel)]
    [InlineData("AA01", null, null, BinInput.NoLocation)]
    [InlineData("B:MAGAZA:AB01", null, "B:MAGAZA:AB01", null)]
    [InlineData("  ", "DEPO1", null, null)]
    public void A_bin_box_reads_a_code_of_its_location_or_a_label(string text, string? branchCode, string? label, string? error)
    {
        Assert.Equal((label, error), BinInput.Read(text, branchCode));
    }

    [Theory]
    [InlineData("bi01")]
    [InlineData("bı01")]
    [InlineData("Bİ01")]
    [InlineData("b:ızmır:bı01")]
    public void A_code_with_an_i_is_uppercased_without_the_Turkish_dotted_capital(string typed)
    {
        Assert.Equal("B:IZMIR:BI01", BinInput.Read(typed, "IZMIR").Label);
    }

    /// <summary>The box shows an area by its Turkish name (Hasarlı, not HASARLI), so it reads the name too, however its i and ı were typed.</summary>
    [Fact]
    public void An_area_is_read_by_the_name_the_screens_give_it()
    {
        foreach (var kind in BinAreas.Kinds)
        {
            var (name, label) = (BinNames.KindOf(kind), $"B:DEPO1:{BinAreas.CodeOf(kind)}");
            string[] typed = [name, name.ToUpper(OperationTexts.Turkish), name.ToLower(OperationTexts.Turkish), name.ToUpperInvariant(), name.ToLowerInvariant(), BinAreas.CodeOf(kind).ToLowerInvariant(),
                name.Replace('ı', 'i').ToUpper(OperationTexts.Turkish), name.Replace('i', 'ı')]; // HASARLİ, Gıdecekler
            Assert.All(typed, text => Assert.Equal((label, null), BinInput.Read($" {text} ", "DEPO1")));
            Assert.All(typed, text => Assert.Equal((label, null), BinInput.Read($"b:depo1:{text}", "DEPO1")));
        }

        Assert.Equal("B:DEPO1:RAF", BinInput.Read("raf", "DEPO1").Label); // no area
    }

    [Theory]
    [InlineData("lines[0].quantity", 0)]
    [InlineData("lines[12].toBinId", 12)]
    [InlineData("lines[3]", 3)]
    [InlineData("partyId", null)]
    [InlineData("idempotencyKey", null)]
    public void The_line_of_a_field_is_read_from_its_name(string field, int? line)
    {
        Assert.Equal(line, OperationTexts.LineOf(field));
    }

    [Fact]
    public void A_failure_splits_into_header_and_line_messages()
    {
        var failure = new ApiResult
        {
            Errors = ["Müşteri seçin.", "Miktar sıfırdan büyük olmalı."],
            Fields = new Dictionary<string, IReadOnlyList<string>>
            {
                ["partyId"] = ["Müşteri seçin."],
                ["lines[1].quantity"] = ["Miktar sıfırdan büyük olmalı."],
            },
        };

        Assert.Equal(["Müşteri seçin."], OperationTexts.BandErrors(failure, null, ["quantity"], numberLines: false));
        Assert.Equal(["Miktar sıfırdan büyük olmalı."], OperationTexts.LineErrors(failure, 1));
        Assert.Empty(OperationTexts.LineErrors(failure, 0));
        Assert.Equal(1, OperationTexts.ShortLine(failure));
        Assert.Equal(["Bir hata"], OperationTexts.BandErrors(ApiResult.Failed(["Bir hata"]), null, null, numberLines: false));
    }

    [Fact]
    public void The_texts_are_Turkish()
    {
        Assert.Equal("Rafta 3 adet var, 5 adet istendi.", OperationTexts.Insufficient(3, 5, "adet"));
        Assert.Equal("Rafta 2,5 var, 4 istendi.", OperationTexts.Insufficient(2.5m, 4, string.Empty));
        Assert.Equal("Süresi doldu · 3 gün", OperationTexts.ExpiredFor(new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 8)));
        Assert.Equal("125,00", OperationTexts.Price(125));
        Assert.Equal(["1.250,50", "0,0125", "41,6667", "3,125"], new[] { 1250.5m, 0.0125m, 41.6667m, 3.1250m }.Select(OperationTexts.Price)); // four decimals are kept (T2-04, P-9)
        Assert.Equal("03.11.2026", OperationTexts.Date(new DateOnly(2026, 11, 3)));
        Assert.Equal("Gelenler", OperationTexts.BinName(new BinInfo(Guid.NewGuid(), Guid.NewGuid(), "DEPO1", BinKind.Incoming, "GELENLER", null, true, true)));
    }

    [Fact]
    public void The_band_shows_every_line_message_the_form_draws_no_box_for()
    {
        var failure = new ApiResult
        {
            Errors = ["x"],
            Fields = new Dictionary<string, IReadOnlyList<string>>
            {
                ["partyId"] = ["Müşteri seçin."],
                ["reasonId"] = ["Gerekçe seçin."],
                ["lines[0].quantity"] = ["Miktar sıfırdan büyük olmalı."],
                ["lines[1].fromConditionId"] = ["Bu muhafaza durumu bu rafta yok."],
                ["lines[1].fromBatchId"] = ["Bu parti bu rafta yok."],
            },
        };

        // Review 11 M1: a message of a line field with no box (fromConditionId on Raf Taşı's quick form) is not swallowed.
        Assert.Equal(
            ["Müşteri seçin.", "Satır 2: Bu muhafaza durumu bu rafta yok.", "Satır 2: Bu parti bu rafta yok."],
            OperationTexts.BandErrors(failure, ["reasonId"], ["quantity"], numberLines: true));
        Assert.Equal(
            ["Müşteri seçin.", "Gerekçe seçin.", "Bu muhafaza durumu bu rafta yok."],
            OperationTexts.BandErrors(failure, null, ["quantity", "fromBatchId"], numberLines: false));
        Assert.Equal(["Bağlantı yok."], OperationTexts.BandErrors(ApiResult.Failed(["Bağlantı yok."]), null, null, numberLines: false));

        // Review 11 fix round, R7: a dialog that sends only its filled rows numbers a message by the row the user sees.
        Assert.Equal(
            ["Müşteri seçin.", "Gerekçe seçin.", "Satır 4: Bu muhafaza durumu bu rafta yok.", "Satır 4: Bu parti bu rafta yok."],
            OperationTexts.BandErrors(failure, null, ["quantity"], numberLines: true, rowOf: sent => sent + 2));
    }

    [Fact]
    public void A_shortage_band_uses_the_engines_words_for_the_line_that_ran_short()
    {
        var located = new ApiResult
        {
            Errors = ["Bu lokasyonda 3 adet var, 5 adet istendi."],
            Fields = new Dictionary<string, IReadOnlyList<string>> { ["lines[1].quantity"] = ["Bu lokasyonda 3 adet var, 5 adet istendi."] },
            Available = 3,
        };
        var bare = new ApiResult { Errors = ["Yetersiz stok."], Available = 3 };

        // Review 11 N3: a location-wide pick is not "raf".
        Assert.Equal("Bu lokasyonda 3 adet var, 5 adet istendi.", OperationTexts.Shortage(located, 3, 5, "adet"));
        Assert.Equal("Rafta 3 adet var, 5 adet istendi.", OperationTexts.Shortage(bare, 3, 5, "adet"));
    }

    [Fact]
    public void A_move_summary_names_where_each_line_was_taken_from_and_where_it_went()
    {
        var (aa01, aa04, open) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
        var lookups = StockLookups.Empty with
        {
            Conditions = new Dictionary<Guid, StorageConditionInfo> { [open] = new(open, "Açık", 1, true, false, true) },
        };
        var product = Guid.NewGuid();
        var picked = new StockOperationResult(Guid.NewGuid(), false,
        [
            new OperationResultLine(1, product, 2, aa01, aa04, Guid.NewGuid(), open, open),
            new OperationResultLine(2, product, 1, null, aa04, Guid.NewGuid(), null, open),
        ]);
        var codes = new Dictionary<Guid, string> { [aa01] = "AA01", [aa04] = "AA04" };

        // Review 11 I1: the form named no source shelf (the smart pick chose it), and an unknown or missing one never throws.
        Assert.Equal(
            "AA01 → AA04 · Açık · 2 adet ; AA04 · Açık · 1 adet",
            OperationTexts.MoveSummary(picked, id => codes.GetValueOrDefault(id), lookups, _ => "adet"));
        Assert.Equal(
            "Açık · 2 adet ; Açık · 1 adet",
            OperationTexts.MoveSummary(picked, _ => null, lookups, _ => "adet"));
    }

    [Theory]
    [InlineData("Koli", "Alış fiyatı (1 Koli)")]
    [InlineData("Adet", "Alış fiyatı (1 Adet)")]
    [InlineData("", "Alış fiyatı")]
    public void The_purchase_price_box_names_the_unit_it_is_for(string unit, string label) =>
        Assert.Equal(label, OperationTexts.PurchasePriceLabel(unit));

    /// <summary>T2-06, P-10: the hint says on which page a transfer is opened; where "Depodan getir" stands, or nobody may open one, it does not (T2-08).</summary>
    [Theory]
    [InlineData(true, "Mağaza lokasyonunda 1250,5 Kg var (buraya getirmek için: Transferler sayfası)")]
    [InlineData(false, "Mağaza lokasyonunda 1250,5 Kg var")]
    public void Stock_of_another_location_names_the_page_that_brings_it_here(bool byTransfer, string text) =>
        Assert.Equal(text, OperationTexts.StockThere("Mağaza", 1250.5m, "Kg", byTransfer));
}
