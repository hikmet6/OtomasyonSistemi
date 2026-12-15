using Otomasyon.Infrastructure.Excel;

namespace Otomasyon.SharedKernel.Tests.Excel;

public sealed class ExcelValueTests
{
    [Theory]
    [InlineData("1,5", "1.5")]
    [InlineData("1.5", "1.5")]
    [InlineData("12", "12")]
    [InlineData("-3,25", "-3.25")]
    [InlineData(" 7 ", "7")]
    public void Decimals_take_a_comma_or_a_dot(string text, string expected)
    {
        Assert.True(ExcelValue.TryDecimal(text, out var value, out _));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("1.234,5")]
    [InlineData("1.234.567")]
    [InlineData("12 TL")]
    [InlineData("")]
    [InlineData("on iki")]
    public void Ambiguous_or_foreign_decimals_are_refused(string text)
    {
        Assert.False(ExcelValue.TryDecimal(text, out _, out var error));
        Assert.StartsWith("Sayı değil", error, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1.500")]
    [InlineData("12.000")]
    [InlineData("-2.500")]
    [InlineData(" 16.300 ")]
    public void A_text_cell_with_one_dot_and_three_digits_is_refused_as_ambiguous(string text)
    {
        Assert.False(ExcelValue.TryDecimal(text, out _, out var error));
        Assert.Equal($"Belirsiz sayı: '{text.Trim()}'. Bin beş yüz için 1500, bir buçuk için 1,5 yazın.", error);
    }

    [Theory]
    [InlineData("1.500", "1.5")]
    [InlineData("1.234", "1.234")]
    public void A_number_cell_with_three_decimals_is_taken(string text, string expected)
    {
        Assert.True(ExcelValue.TryDecimal(text, out var value, out _, textCell: false));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("1.50", "1.5")]
    [InlineData("1.5000", "1.5")]
    [InlineData("1,500", "1.5")]
    [InlineData("1500", "1500")]
    public void Other_dots_and_a_comma_with_three_digits_stay_decimal_separators(string text, string expected)
    {
        Assert.True(ExcelValue.TryDecimal(text, out var value, out _));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Fact]
    public void Integers_refuse_fractions()
    {
        Assert.True(ExcelValue.TryInteger("12", out var twelve, out _));
        Assert.Equal(12, twelve);
        Assert.False(ExcelValue.TryInteger("12,5", out _, out _));
    }

    [Theory]
    [InlineData("Evet", true)]
    [InlineData("evet", true)]
    [InlineData("E", true)]
    [InlineData("1", true)]
    [InlineData("Aktif", true)]
    [InlineData("AKTİF", true)]
    [InlineData("Hayır", false)]
    [InlineData("HAYIR", false)]
    [InlineData("h", false)]
    [InlineData("0", false)]
    [InlineData("Pasif", false)]
    public void Yes_and_no_take_the_turkish_words(string text, bool expected)
    {
        Assert.True(ExcelValue.TryBoolean(text, out var value, out _));
        Assert.Equal(expected, value);
    }

    [Fact]
    public void Anything_else_is_not_a_yes_or_no()
    {
        Assert.False(ExcelValue.TryBoolean("Belki", out _, out var error));
        Assert.Equal("Evet ya da Hayır yazın: 'Belki'.", error);
    }

    [Theory]
    [InlineData("09.12.2026")]
    [InlineData("2026-12-09")]
    [InlineData("46365")]
    public void Dates_take_three_forms(string text)
    {
        Assert.True(ExcelValue.TryDate(text, out var date, out _));
        Assert.Equal(new DateOnly(2026, 12, 9), date);
    }

    [Fact]
    public void A_date_in_another_form_is_refused()
    {
        Assert.False(ExcelValue.TryDate("12/09/2026", out _, out var error));
        Assert.StartsWith("Tarih değil", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Lists_split_on_semicolons()
    {
        Assert.Equal(["8690001", "8690002"], ExcelValue.List(" 8690001 ; ;8690002;"));
        Assert.Empty(ExcelValue.List(""));
    }

    [Theory]
    [InlineData("i", "I")]
    [InlineData("ı", "I")]
    [InlineData("6204 zz", "6204 ZZ")]
    [InlineData("  spc  ", "SPC")]
    public void Codes_are_upper_cased_with_the_invariant_culture(string text, string expected) =>
        Assert.Equal(expected, ExcelValue.Upper(text));
}
