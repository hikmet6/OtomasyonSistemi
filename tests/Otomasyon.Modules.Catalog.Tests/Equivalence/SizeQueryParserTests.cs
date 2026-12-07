using System.Globalization;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>A size typed in the search box: a bearing's d × D [× B], or a belt's top width × length (issue 08).</summary>
public sealed class SizeQueryParserTests
{
    [Theory]
    [InlineData("20x42x12")]
    [InlineData("20X42X12")]
    [InlineData("20*42*12")]
    [InlineData("20×42×12")]
    [InlineData(" 20 x 42 x 12 ")]
    public void Three_numbers_are_a_bearing_size(string text)
    {
        var size = SizeQueryParser.Parse(text);

        Assert.NotNull(size);
        Assert.Equal((20m, 42m, (decimal?)12m), (size.Bore, size.Outer, size.Width));
        Assert.Null(size.Belt);
    }

    [Theory]
    [InlineData("20x42")]
    [InlineData("20X42")]
    [InlineData("20*42")]
    public void Two_numbers_too_short_for_a_belt_are_a_bearing_size(string text)
    {
        var size = SizeQueryParser.Parse(text);

        Assert.NotNull(size);
        Assert.Equal((20m, 42m, (decimal?)null), (size.Bore, size.Outer, size.Width));
        Assert.Null(size.Belt);
    }

    [Theory]
    [InlineData("17x1350")]
    [InlineData("17X1350")]
    [InlineData("17*1350")]
    [InlineData("17×1350")]
    [InlineData("17 x 1350")]
    public void Two_numbers_that_fit_the_belt_rule_are_a_belt_size_too(string text)
    {
        var size = SizeQueryParser.Parse(text);

        Assert.NotNull(size);
        Assert.Equal((17m, 1350), (size.Belt!.TopWidthMm, size.Belt.LengthMm));
        Assert.Equal((17m, 1350m), (size.Bore, size.Outer));
    }

    [Theory]
    [InlineData("12,5x28x8", 12.5)]
    [InlineData("12.5x28x8", 12.5)]
    [InlineData("16,3x1350", 16.3)]
    public void A_comma_or_a_dot_is_the_decimal_mark(string text, double bore)
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = new CultureInfo("tr-TR");

            Assert.Equal((decimal)bore, SizeQueryParser.Parse(text)!.Bore);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData("20 42 12")]
    [InlineData("6204 2")]
    [InlineData("12,5")]
    [InlineData("20")]
    [InlineData("20x")]
    [InlineData("x42")]
    [InlineData("20x42x12x5")]
    [InlineData("6204-2RS")]
    [InlineData("0x42")]
    [InlineData("")]
    public void Other_texts_are_not_sizes(string text) => Assert.Null(SizeQueryParser.Parse(text));

    [Fact]
    public void Sizes_compare_to_a_hundredth()
    {
        Assert.Equal(SizeQueryParser.Round(12.499m), SizeQueryParser.Round(12.5m));
        Assert.NotEqual(SizeQueryParser.Round(12.48m), SizeQueryParser.Round(12.5m));
    }
}
