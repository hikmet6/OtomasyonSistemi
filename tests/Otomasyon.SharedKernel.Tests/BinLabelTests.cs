using System.Globalization;

namespace Otomasyon.SharedKernel.Tests;

public sealed class BinLabelTests
{
    [Fact]
    public void Formats_the_location_and_bin_codes_behind_the_bin_prefix() =>
        Assert.Equal("B:MAGAZA:AB01", BinLabel.Format("MAGAZA", "AB01"));

    [Fact]
    public void Formatting_keeps_the_codes_as_given() =>
        Assert.Equal("B:Magaza:ab01", BinLabel.Format("Magaza", "ab01"));

    [Theory]
    [InlineData("", "AB01")]
    [InlineData("MAGAZA", "")]
    [InlineData("  ", "AB01")]
    [InlineData("MA:GAZA", "AB01")]
    [InlineData("MAGAZA", "AB:01")]
    public void Formatting_refuses_an_empty_code_or_one_holding_the_separator(string branch, string bin) =>
        Assert.Throws<ArgumentException>(() => BinLabel.Format(branch, bin));

    [Theory]
    [InlineData("B:MAGAZA:AB01", "MAGAZA", "AB01")]
    [InlineData("b:magaza:ab01", "MAGAZA", "AB01")]
    [InlineData("  B:MAGAZA:AB01 \n", "MAGAZA", "AB01")]
    [InlineData("B:DEPO-1:PALET-10", "DEPO-1", "PALET-10")]
    [InlineData("B:MAGAZA:GELENLER", "MAGAZA", "GELENLER")]
    [InlineData("b:ızmır:aı01", "IZMIR", "AI01")]
    [InlineData("B:İZMİR:Aİ01", "IZMIR", "AI01")]
    public void Reads_a_label_and_returns_its_codes_in_capitals(string text, string branch, string bin)
    {
        Assert.True(BinLabel.TryParse(text, out var branchCode, out var binCode));
        Assert.Equal(branch, branchCode);
        Assert.Equal(bin, binCode);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("AB01")]
    [InlineData("X:MAGAZA:AB01")]
    [InlineData("BMAGAZA:AB01")]
    [InlineData("B:MAGAZA")]
    [InlineData("B:MAGAZA:AB:01")]
    [InlineData("B::AB01")]
    [InlineData("B:MAGAZA:")]
    [InlineData("B:MAGAZA: ")]
    public void Refuses_anything_that_is_not_a_label(string? text)
    {
        Assert.False(BinLabel.TryParse(text, out var branchCode, out var binCode));
        Assert.Equal(string.Empty, branchCode);
        Assert.Equal(string.Empty, binCode);
    }

    [Fact]
    public void Reading_under_the_turkish_culture_keeps_an_i_an_i()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.True(BinLabel.TryParse("b:depoi:ai01", out var branchCode, out var binCode));
            Assert.Equal("DEPOI", branchCode);
            Assert.Equal("AI01", binCode);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }
}
