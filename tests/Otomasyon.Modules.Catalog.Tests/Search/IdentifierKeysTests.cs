using System.Globalization;
using Otomasyon.Modules.Catalog.Search;

namespace Otomasyon.Modules.Catalog.Tests.Search;

/// <summary>The forms a barcode, an internal code and an alternative code are looked up by (issue 08).</summary>
public sealed class IdentifierKeysTests
{
    [Theory]
    [InlineData("RSB-000001")]
    [InlineData("rsb-000001")]
    [InlineData("RSB000001")]
    [InlineData(" rsb 000001 ")]
    public void An_internal_code_reads_alike_however_it_is_written(string text) =>
        Assert.Equal(IdentifierKeys.InternalCode("RSB-000001"), IdentifierKeys.InternalCode(text));

    [Fact]
    public void Codes_upper_case_without_the_turkish_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.Equal("RLMI000001", IdentifierKeys.InternalCode("rlmi-000001"));
            Assert.Equal("ABCI123", IdentifierKeys.AltCode("abci-123"));
            Assert.Equal("ABCI", IdentifierKeys.Barcode(" abci "));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_barcode_is_compared_as_written_without_case() =>
        Assert.Equal(IdentifierKeys.Barcode("8690000000012"), IdentifierKeys.Barcode(" 8690000000012 "));

    [Fact]
    public void A_barcode_keeps_its_hyphens() =>
        Assert.NotEqual(IdentifierKeys.Barcode("AB-12"), IdentifierKeys.Barcode("AB12"));

    [Fact]
    public void An_alternative_code_is_normalized_like_the_catalog_stores_it() =>
        Assert.Equal("ABC123", IdentifierKeys.AltCode("abc-123"));

    [Theory]
    [InlineData("B:MAGAZA:AB01", "MAGAZA", "AB01")]
    [InlineData("b:depo1:aa01", "DEPO1", "AA01")]
    public void A_bin_label_is_recognized(string text, string branch, string bin)
    {
        Assert.True(IdentifierKeys.TryBinLabel(text, out var branchCode, out var binCode));
        Assert.Equal((branch, bin), (branchCode, binCode));
    }

    [Fact]
    public void A_code_is_not_a_bin_label() => Assert.False(IdentifierKeys.TryBinLabel("6204-2RS", out _, out _));
}
