using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Tests;

public sealed class LabelLayoutTests
{
    [Fact]
    public void A_short_code_is_written_large()
    {
        Assert.Equal(LabelLayout.MaxCodeFontPt, LabelLayout.CodeFontPt(4, 31));
    }

    [Fact]
    public void A_longer_code_is_never_written_larger_than_a_shorter_one()
    {
        var sizes = Enumerable.Range(1, 20).Select(length => LabelLayout.CodeFontPt(length, 25)).ToList();

        Assert.Equal(sizes.OrderDescending(), sizes);
        Assert.True(sizes[^1] < sizes[0]);
    }

    [Fact]
    public void The_code_never_shrinks_below_the_floor()
    {
        Assert.Equal(LabelLayout.MinCodeFontPt, LabelLayout.CodeFontPt(20, 5));
        Assert.Equal(10, LabelLayout.MinCodeFontPt);
    }

    [Fact]
    public void Twenty_characters_fit_the_text_width_when_the_floor_allows()
    {
        var size = LabelLayout.CodeFontPt(20, 60);

        Assert.True(size > LabelLayout.MinCodeFontPt);
        Assert.True(20 * LabelLayout.CharacterWidthEm * size * LabelLayout.MmPerPoint <= 60.001);
    }

    [Theory]
    [InlineData(70, 37.125, 34.125)]
    [InlineData(105, 74.25, 57.75)]
    [InlineData(50, 30, 27)]
    [InlineData(30, 40, 16.5)]
    public void The_qr_code_is_as_tall_as_the_label_allows_and_at_most_a_little_over_half_its_width(double width, double height, double expected) =>
        Assert.Equal(expected, LabelLayout.QrSizeMm(width, height), 3);

    [Fact]
    public void The_location_caption_shrinks_for_a_long_name_but_stays_readable()
    {
        Assert.Equal(LabelLayout.MaxCaptionFontPt, LabelLayout.CaptionFontPt(12, 31));
        Assert.Equal(LabelLayout.MinCaptionFontPt, LabelLayout.CaptionFontPt(60, 20));
    }

    /// <summary>Advance widths of Arial Bold (per 1000 em), the font the label is printed in.</summary>
    private static readonly Dictionary<char, int> ArialBold = new()
    {
        ['A'] = 722, ['C'] = 722, ['D'] = 722, ['E'] = 667, ['G'] = 778, ['H'] = 722, ['I'] = 278, ['İ'] = 278, ['K'] = 722,
        ['L'] = 611, ['M'] = 833, ['N'] = 722, ['R'] = 722, ['S'] = 667, ['W'] = 944, ['Y'] = 667, ['0'] = 556, ['1'] = 556,
        ['9'] = 556, ['.'] = 278, ['-'] = 333,
    };

    [Theory]
    [InlineData("GELENLER")]
    [InlineData("GİDECEKLER")]
    [InlineData("AYRILANLAR")]
    [InlineData("HASARLI")]
    [InlineData("AA01")]
    [InlineData("MW99")]
    [InlineData("A-10.1")]
    public void Bold_capitals_written_at_the_chosen_size_fit_beside_the_qr_code_on_a_24_label(string text)
    {
        var textWidth = LabelLayout.TextWidthMm(70, 37.125);
        var size = LabelLayout.CodeFontPt(text.Length, textWidth);

        var printed = text.Sum(c => ArialBold[c]) / 1000.0 * size * LabelLayout.MmPerPoint;

        Assert.True(printed <= textWidth, $"{text} at {size} pt is {printed:F1} mm wide; {textWidth:F1} mm is free.");
    }
}
