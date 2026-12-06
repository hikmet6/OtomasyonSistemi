using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests;

public sealed class BinCodeSeriesTests
{
    [Fact]
    public void Expands_a_prefix_and_a_numbered_range_with_zero_padding()
    {
        Assert.True(BinCodeSeries.TryExpand("AA", 1, 12, 2, out var codes, out var message));

        Assert.Null(message);
        Assert.Equal([.. Enumerable.Range(1, 12).Select(i => $"AA{i:00}")], codes);
        Assert.Equal("AA01", codes[0]);
        Assert.Equal("AA12", codes[^1]);
    }

    [Fact]
    public void The_prefix_is_trimmed_and_capitalised_even_under_the_turkish_culture()
    {
        var previous = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = new CultureInfo("tr-TR");
        try
        {
            Assert.True(BinCodeSeries.TryExpand(" ai ", 8, 10, 2, out var codes, out _));
            Assert.Equal(["AI08", "AI09", "AI10"], codes);
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void A_number_wider_than_the_width_keeps_its_digits()
    {
        Assert.True(BinCodeSeries.TryExpand("G", 9, 11, 1, out var codes, out _));
        Assert.Equal(["G9", "G10", "G11"], codes);
    }

    [Fact]
    public void An_empty_prefix_gives_plain_numbers()
    {
        Assert.True(BinCodeSeries.TryExpand("", 1, 3, 3, out var codes, out _));
        Assert.Equal(["001", "002", "003"], codes);
    }

    [Theory]
    [InlineData("AA", 5, 1, 2, "Bitiş")]
    [InlineData("AA", 1, 501, 3, "500")]
    [InlineData("AA", -1, 3, 2, "Başlangıç")]
    [InlineData("AA", 1, 3, 0, "Hane")]
    [InlineData("AA", 1, 3, 7, "Hane")]
    [InlineData("Ç", 1, 3, 2, "A-Z")]
    [InlineData("A B", 1, 3, 2, "A-Z")]
    [InlineData("A:", 1, 3, 2, "A-Z")]
    [InlineData("ABCDEFGHIJKLMNOPQR", 1, 3, 3, "20")]
    [InlineData("A", 1000000, 1000002, 1, "999999")]
    [InlineData("A", 999998, 1000000, 6, "999999")]
    [InlineData("A", 2147483645, 2147483647, 1, "999999")]
    public void Refuses_a_range_it_cannot_expand_into_valid_codes(string prefix, int from, int to, int width, string hint)
    {
        Assert.False(BinCodeSeries.TryExpand(prefix, from, to, width, out var codes, out var message));
        Assert.Empty(codes);
        Assert.Contains(hint, message, StringComparison.Ordinal);
    }

    [Fact]
    public void Five_hundred_codes_are_the_most()
    {
        Assert.True(BinCodeSeries.TryExpand("R", 1, 500, 3, out var codes, out _));
        Assert.Equal(500, codes.Count);
    }
}
