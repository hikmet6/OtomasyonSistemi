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
    public void Folding_twice_changes_nothing_and_never_makes_the_text_longer(string text)
    {
        var once = SearchText.Fold(text);

        Assert.Equal(once, SearchText.Fold(once));
        Assert.True(once.Length <= text.Length);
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
}
