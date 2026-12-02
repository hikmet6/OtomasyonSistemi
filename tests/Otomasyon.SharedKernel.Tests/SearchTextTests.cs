namespace Otomasyon.SharedKernel.Tests;

public sealed class SearchTextTests
{
    [Theory]
    [InlineData("istanbul", "ISTANBUL")]
    [InlineData("İSTANBUL", "ISTANBUL")]
    [InlineData("İstanbul Rulman", "ISTANBUL RULMAN")]
    [InlineData("timken", "TIMKEN")]
    [InlineData("TİMKEN", "TIMKEN")]
    [InlineData("TIMKEN", "TIMKEN")]
    [InlineData("tımken", "TIMKEN")]
    [InlineData("Şahin Çağ", "SAHIN CAG")]
    [InlineData("ÇAĞ", "CAG")]
    [InlineData("çağ", "CAG")]
    [InlineData("Öz Ünlü Gıda", "OZ UNLU GIDA")]
    [InlineData("ışık", "ISIK")]
    [InlineData("Işık", "ISIK")]
    [InlineData("Kâğıt", "KAGIT")]
    [InlineData("Îmâr", "IMAR")]
    [InlineData("Ûmit", "UMIT")]
    [InlineData("café crème", "CAFE CREME")]
    [InlineData("Škoda Ñandú", "SKODA NANDU")]
    public void Folds_turkish_and_other_letters_to_plain_capitals(string text, string expected) =>
        Assert.Equal(expected, SearchText.Fold(text));

    [Theory]
    [InlineData("  çok   boşluklu \t ad\n ", "COK BOSLUKLU AD")]
    [InlineData("a b", "A B")]
    [InlineData("   ", "")]
    [InlineData("", "")]
    public void Trims_and_collapses_whitespace(string text, string expected) =>
        Assert.Equal(expected, SearchText.Fold(text));

    [Fact]
    public void Null_folds_to_an_empty_text() =>
        Assert.Equal(string.Empty, SearchText.Fold(null));

    [Fact]
    public void A_dotted_i_written_as_a_letter_and_a_combining_dot_folds_like_the_precomposed_one() =>
        Assert.Equal("ISTANBUL", SearchText.Fold("i̇stanbul"));

    [Theory]
    [InlineData("6204-2RS C3")]
    [InlineData("Rulman %50 _x_")]
    [InlineData("Zincir 08B-1 (1/2\")")]
    public void Digits_and_punctuation_stay_as_they_are(string text) =>
        Assert.Equal(text.ToUpperInvariant(), SearchText.Fold(text));

    [Theory]
    [InlineData("İSTANBUL RULMAN")]
    [InlineData("Şahin Çağ")]
    [InlineData("한국 베어링")]
    public void Folding_twice_changes_nothing(string text)
    {
        var once = SearchText.Fold(text);

        Assert.Equal(once, SearchText.Fold(once));
    }

    [Fact]
    public void The_result_does_not_depend_on_the_current_culture()
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("tr-TR");
            Assert.Equal("TIMKEN", SearchText.Fold("timken"));
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("Rul­man", "RULMAN")]
    [InlineData("tim​ken", "TIMKEN")]
    [InlineData("﻿İstanbul", "ISTANBUL")]
    [InlineData("Çağ‍ Rulman⁠", "CAG RULMAN")]
    [InlineData("a ​ b", "A B")]
    public void Drops_format_characters_like_zero_width_spaces_and_soft_hyphens(string text, string expected) =>
        Assert.Equal(expected, SearchText.Fold(text));

    [Theory]
    [InlineData("́̈")]
    [InlineData("​​​")]
    [InlineData(" ­ ̇ ")]
    public void Text_made_only_of_marks_or_format_characters_folds_to_an_empty_text(string text) =>
        Assert.Equal(string.Empty, SearchText.Fold(text));

    [Fact]
    public void A_few_symbols_decompose_into_more_characters_so_the_key_can_grow() =>
        Assert.Equal(4, SearchText.Fold("\U0001D15E").Length);

    [Theory]
    [InlineData(100)]
    [InlineData(101)]
    [InlineData(5)]
    public void A_clamped_key_never_exceeds_the_column_and_never_cuts_a_surrogate_pair(int maxLength)
    {
        var text = string.Concat(Enumerable.Repeat("\U0001D15E", 60));

        var key = SearchText.Fold(text, maxLength);

        Assert.True(key.Length <= maxLength);
        Assert.False(char.IsHighSurrogate(key[^1]));
        Assert.StartsWith(key, SearchText.Fold(text), StringComparison.Ordinal);
    }

    [Fact]
    public void A_clamped_key_that_fits_is_the_plain_fold() =>
        Assert.Equal("SAHIN CAG", SearchText.Fold("  Şahin   Çağ ", 9));

    [Fact]
    public void A_clamped_key_drops_a_blank_left_at_the_cut() =>
        Assert.Equal("SAHIN", SearchText.Fold("Şahin Çağ", 6));
}
