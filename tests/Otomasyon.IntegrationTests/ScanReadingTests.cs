using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What Tara does with a reading (issue 16b, K8): a shelf label opens Raf Sorgula, a malformed label is reported and never
/// searched, a code too long or holding control characters (GS1) is refused, anything else is resolved by the catalog and
/// opens Ürün Ara (one card: its detail) or says nothing was found. The same code within two seconds is a repeat. Pure.
/// </summary>
public sealed class ScanReadingTests
{
    private static readonly Func<string, bool> Everything = _ => true;

    [Theory]
    [InlineData("B:DEPO1:AA01", "/raf-sorgula?etiket=B%3ADEPO1%3AAA01")]
    [InlineData("b:magaza:ab01", "/raf-sorgula?etiket=B%3AMAGAZA%3AAB01")]
    [InlineData("  B:MAGAZA:AB01\r\n", "/raf-sorgula?etiket=B%3AMAGAZA%3AAB01")]
    public void A_shelf_label_opens_raf_sorgula(string read, string route)
    {
        var reading = ScanReading.Classify(read);

        Assert.Equal(ScanKind.Bin, reading.Kind);
        Assert.Equal(route, reading.Route);
    }

    [Fact]
    public void A_label_never_gets_a_dotted_capital_i_in_a_turkish_culture()
    {
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("/raf-sorgula?etiket=B%3AIZMIR%3AIC01", ScanReading.Classify("b:izmir:ic01").Route);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("B:MAGAZA")]
    [InlineData("b:a:b:c")]
    [InlineData("B::AB01")]
    public void A_malformed_label_is_reported_and_not_searched(string read)
    {
        var reading = ScanReading.Classify(read);

        Assert.Equal(ScanKind.Unreadable, reading.Kind);
        Assert.Equal(BinInput.UnreadableLabel, reading.Message);
        Assert.Null(reading.Route);
    }

    [Theory]
    [InlineData("\u001d0108690000000999")]
    [InlineData("869\t0000")]
    [InlineData("8690000\u200b000999")]
    [InlineData("\u202e8690000000999")]
    [InlineData("\ufeff8690000000999")]
    public void A_code_with_control_characters_is_refused(string read)
    {
        var reading = ScanReading.Classify(read);

        Assert.Equal((ScanKind.Invalid, ScanTexts.InvalidCode), (reading.Kind, reading.Message));
    }

    [Fact]
    public void A_code_over_100_characters_is_refused_and_100_are_taken()
    {
        Assert.Equal(ScanKind.Invalid, ScanReading.Classify(new string('7', 101)).Kind);
        Assert.Equal(ScanKind.Resolve, ScanReading.Classify(new string('7', 100)).Kind);
    }

    [Theory]
    [InlineData("8690000000999", "8690000000999")]
    [InlineData(" rlm-000123 \r\n", "rlm-000123")]
    public void Any_other_code_is_resolved_as_read(string read, string text)
    {
        var reading = ScanReading.Classify(read);

        Assert.Equal((ScanKind.Resolve, text), (reading.Kind, reading.Text));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" \r\n")]
    [InlineData(null)]
    public void Nothing_read_is_empty(string? read)
    {
        Assert.Equal(ScanKind.Empty, ScanReading.Classify(read).Kind);
    }

    [Fact]
    public void One_card_opens_its_detail_on_urun_ara()
    {
        var outcome = ScanReading.AfterResolve(Resolved(SearchResolveKind.Product, Guid.NewGuid()), "8690000000999");

        Assert.Equal("/urun-ara?q=8690000000999&ac=1", outcome.Route);
        Assert.Null(outcome.Message);
    }

    [Fact]
    public void Several_cards_open_the_list_on_urun_ara()
    {
        var outcome = ScanReading.AfterResolve(Resolved(SearchResolveKind.Products, Guid.NewGuid(), Guid.NewGuid()), "OEM 77A");

        Assert.Equal("/urun-ara?q=OEM%2077A", outcome.Route);
    }

    [Fact]
    public void Nothing_found_keeps_the_dialog_open_with_the_reading()
    {
        var outcome = ScanReading.AfterResolve(Resolved(SearchResolveKind.None), "YOK-123");

        Assert.Null(outcome.Route);
        Assert.Equal("Kayıtlı ürün ya da raf bulunamadı: YOK-123", outcome.Message);
        Assert.False(outcome.CanRetry);
    }

    [Fact]
    public void A_failed_call_says_why_and_offers_a_retry()
    {
        var outcome = ScanReading.AfterResolve(ApiResult<SearchResolveResult>.Failed(["Arama hazırlanıyor; birazdan yeniden deneyin."]), "869");

        Assert.Null(outcome.Route);
        Assert.Equal("Arama hazırlanıyor; birazdan yeniden deneyin.", outcome.Message);
        Assert.True(outcome.CanRetry);
    }

    [Fact]
    public void The_general_mode_checks_the_permission_of_where_it_goes()
    {
        Func<string, bool> productsOnly = key => key == CatalogPermissions.ProductsView;
        Func<string, bool> binsOnly = key => key is InventoryPermissions.BinsView or InventoryPermissions.StockView;

        Assert.Null(ScanReading.Refusal(ScanReading.Classify("B:DEPO1:AA01"), binsOnly));
        Assert.Equal(ScanTexts.NoPermission, ScanReading.Refusal(ScanReading.Classify("B:DEPO1:AA01"), productsOnly));
        Assert.Equal(ScanTexts.NoPermission, ScanReading.Refusal(ScanReading.Classify("B:DEPO1:AA01"), key => key == InventoryPermissions.BinsView));
        Assert.Null(ScanReading.Refusal(ScanReading.Classify("8690000000999"), productsOnly));
        Assert.Equal(ScanTexts.NoPermission, ScanReading.Refusal(ScanReading.Classify("8690000000999"), binsOnly));
        Assert.Null(ScanReading.Refusal(ScanReading.Classify("B:MAGAZA"), _ => false));
    }

    [Fact]
    public void Tara_is_offered_to_a_user_who_may_query_a_shelf_or_search_products()
    {
        Assert.True(ScanReading.CanScan(Everything));
        Assert.True(ScanReading.CanScan(key => key == CatalogPermissions.ProductsView));
        Assert.True(ScanReading.CanScan(key => key is InventoryPermissions.BinsView or InventoryPermissions.StockView));
        Assert.False(ScanReading.CanScan(key => key == InventoryPermissions.BinsView));
        Assert.False(ScanReading.CanScan(key => key == IdentityPermissions.Login));
    }

    [Fact]
    public void The_same_code_within_two_seconds_is_a_repeat()
    {
        var first = new DateTimeOffset(2026, 12, 16, 10, 0, 0, TimeSpan.Zero);
        var repeats = new ScanRepeats();

        Assert.False(repeats.IsRepeat("8690000000999", first));
        Assert.True(repeats.IsRepeat("8690000000999", first.AddMilliseconds(1999)));
        Assert.False(repeats.IsRepeat("8690000000998", first.AddMilliseconds(2100)));
        Assert.False(repeats.IsRepeat("8690000000999", first.AddMilliseconds(2200)));
        Assert.True(repeats.IsRepeat("8690000000999", first.AddMilliseconds(4100)));
        Assert.False(repeats.IsRepeat("8690000000999", first.AddMilliseconds(6300)));
    }

    private static ApiResult<SearchResolveResult> Resolved(SearchResolveKind kind, params Guid[] ids) =>
        ApiResult<SearchResolveResult>.Success(new SearchResolveResult(kind, null, ids, null, null));
}
