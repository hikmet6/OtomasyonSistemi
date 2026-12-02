using System.Globalization;
using Otomasyon.Modules.Catalog;

namespace Otomasyon.Modules.Catalog.Tests;

public sealed class CodeNormalizerTests
{
    [Theory]
    [InlineData("6204-2RSH", "62042RSH")]
    [InlineData("6204 2RSH", "62042RSH")]
    [InlineData("6204.2RSH", "62042RSH")]
    [InlineData("  6004 ZZ C3  ", "6004ZZC3")]
    [InlineData("spc 5300 lw", "SPC5300LW")]
    [InlineData("6004-ZZ/C3", "6004ZZC3")] // a slash between letters and digits is not a fraction
    [InlineData("", "")]
    [InlineData("- . -", "")]
    public void Case_blanks_hyphens_and_dots_are_removed(string input, string expected) =>
        Assert.Equal(expected, CodeNormalizer.Normalize(input));

    [Theory]
    [InlineData("62/22", "62/22")]
    [InlineData("62 / 22", "62/22")]
    [InlineData("1/2", "1/2")]
    [InlineData("3/8\"", "3/8\"")]
    [InlineData("1-1/4", "11/4")]
    public void A_slash_between_two_digits_and_the_inch_mark_are_kept(string input, string expected) =>
        Assert.Equal(expected, CodeNormalizer.Normalize(input));

    [Fact]
    public void A_code_with_a_slash_is_not_the_same_as_the_one_without()
    {
        Assert.NotEqual(CodeNormalizer.Normalize("6222"), CodeNormalizer.Normalize("62/22"));
        Assert.NotEqual(CodeNormalizer.Normalize("62/22"), CodeNormalizer.Normalize("6222"));
    }

    [Theory]
    [InlineData("tr-TR")]
    [InlineData("en-US")]
    [InlineData("")]
    public void Upper_casing_does_not_depend_on_the_culture(string cultureName)
    {
        var original = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo(cultureName);

            Assert.Equal("SKF6004ZZ", CodeNormalizer.Normalize("skf 6004 zz"));
            Assert.Equal("INA", CodeNormalizer.Normalize("ina"));
        }
        finally
        {
            CultureInfo.CurrentCulture = original;
        }
    }

    [Theory]
    [InlineData("İna", "INA")]
    [InlineData("ına", "INA")]
    public void The_dotted_and_dotless_turkish_letters_become_the_plain_capital_I(string input, string expected) =>
        Assert.Equal(expected, CodeNormalizer.Normalize(input));

    [Fact]
    public void A_null_code_is_empty() => Assert.Equal(string.Empty, CodeNormalizer.Normalize(null));

    [Theory]
    [InlineData("62/", "62")] // a trailing slash has no digit after it
    [InlineData("/62", "62")] // a leading slash has no digit before it
    [InlineData("62//22", "6222")] // neither slash sits between two digits
    [InlineData("1/2\"", "1/2\"")] // an inch fraction keeps its slash and the inch mark
    [InlineData("", "")]
    [InlineData("   \t ", "")]
    [InlineData("/", "")]
    public void Edge_cases_of_slashes_and_blank_input(string input, string expected) =>
        Assert.Equal(expected, CodeNormalizer.Normalize(input));
}
