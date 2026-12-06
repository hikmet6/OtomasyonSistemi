using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests;

public sealed class BinCodeRulesTests
{
    [Theory]
    [InlineData("AB01", "AB01")]
    [InlineData("ab01", "AB01")]
    [InlineData("  aa07 \t", "AA07")]
    [InlineData("PALET-1", "PALET-1")]
    [InlineData("A.1", "A.1")]
    [InlineData("1", "1")]
    [InlineData("12345678901234567890", "12345678901234567890")]
    public void Accepts_letters_digits_hyphens_and_dots_and_stores_them_in_capitals(string input, string expected)
    {
        Assert.True(BinCodeRules.TryNormalize(input, out var code, out var message));
        Assert.Equal(expected, code);
        Assert.Null(message);
    }

    [Fact]
    public void Under_the_turkish_culture_an_i_stays_an_i()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.True(BinCodeRules.TryNormalize("ai01", out var code, out _));
            Assert.Equal("AI01", code);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("AA 07")]
    [InlineData("AA:07")]
    [InlineData("ÇAY1")]
    [InlineData("çay1")]
    [InlineData("İ01")]
    [InlineData("ŞÖ1")]
    [InlineData("AA_07")]
    [InlineData("AA/07")]
    public void Refuses_blanks_the_label_separator_turkish_letters_and_other_signs(string input)
    {
        Assert.False(BinCodeRules.TryNormalize(input, out _, out var message));
        Assert.Equal(BinCodeRules.FormatMessage, message);
    }

    [Theory]
    [InlineData("-AA")]
    [InlineData(".1")]
    public void A_code_starts_with_a_letter_or_a_digit(string input)
    {
        Assert.False(BinCodeRules.TryNormalize(input, out _, out var message));
        Assert.Contains("harf ya da rakamla başlamalı", message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void A_code_is_required(string? input)
    {
        Assert.False(BinCodeRules.TryNormalize(input, out _, out var message));
        Assert.Equal("Raf kodu gerekli.", message);
    }

    [Fact]
    public void A_code_is_at_most_twenty_characters()
    {
        Assert.False(BinCodeRules.TryNormalize("123456789012345678901", out _, out var message));
        Assert.Equal("Raf kodu en fazla 20 karakter olabilir.", message);
    }

    [Theory]
    [InlineData("GELENLER")]
    [InlineData("gelenler")]
    [InlineData("GIDECEKLER")]
    [InlineData("AYRILANLAR")]
    [InlineData("HASARLI")]
    [InlineData("yoldaki")]
    public void The_codes_of_the_special_areas_are_reserved(string input)
    {
        Assert.False(BinCodeRules.TryNormalize(input, out _, out var message));
        Assert.Contains("özel alan", message, StringComparison.Ordinal);
    }
}
