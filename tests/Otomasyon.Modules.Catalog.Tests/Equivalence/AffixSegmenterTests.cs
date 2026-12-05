using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>How the text after the base code is split into dictionary tokens.</summary>
public sealed class AffixSegmenterTests
{
    [Fact]
    public void The_split_that_covers_the_most_text_wins_then_the_one_with_fewest_tokens()
    {
        var table = SeedDictionary.Seeded.TableFor(SabitBilyali, SKF);

        var split = AffixSegmenter.Segment("2RSZ", table);

        Assert.False(split.Ambiguous);
        var token = Assert.Single(split.Tokens);
        Assert.Equal("2RSZ", token.Text);
        Assert.Equal(["KAPAK-1", "MUHUR-1"], token.Entry!.Classes.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void A_text_written_together_is_split_into_its_tokens()
    {
        var table = SeedDictionary.Seeded.TableFor(SabitBilyali, SKF);

        var split = AffixSegmenter.Segment("ZZC3", table);

        Assert.Equal(["ZZ", "C3"], split.Tokens.Select(t => t.Text));
    }

    [Fact]
    public void Two_equally_good_splits_with_different_classes_are_ambiguous()
    {
        var table = new TestDictionary().Suffix("XY", "P").Suffix("Z", "R").Suffix("X", "S").Suffix("YZ", "T").Build().TableFor(SabitBilyali, SKF);

        var split = AffixSegmenter.Segment("XYZ", table);

        Assert.True(split.Ambiguous);
    }

    [Fact]
    public void Two_equally_good_splits_with_the_same_classes_are_not_ambiguous()
    {
        var table = new TestDictionary().Suffix("BW", "B40").Suffix("B", "B40").Neutral("W").Suffix("XY", "Q").Neutral("Z").Suffix("X", "Q").Neutral("YZ")
            .Build().TableFor(SabitBilyali, SKF);

        Assert.False(AffixSegmenter.Segment("XYZ", table).Ambiguous);
        Assert.Equal(["BW"], AffixSegmenter.Segment("BW", table).Tokens.Select(t => t.Text));
    }

    [Fact]
    public void An_unmatched_run_is_one_unclassified_token()
    {
        var table = new TestDictionary().Suffix("ZZ", "KAPAK-2").Build().TableFor(SabitBilyali, SKF);

        var split = AffixSegmenter.Segment("ZZUV9", table);

        Assert.Equal(["ZZ", "UV9"], split.Tokens.Select(t => t.Text));
        Assert.Null(split.Tokens[1].Entry);
    }

    /// <summary>Review 07 I4: the queue shows the real undefined affix, not the digit left after neutral letters were read.</summary>
    [Fact]
    public void An_unclassified_run_takes_in_the_neutral_single_letters_next_to_it_but_not_a_determining_one()
    {
        var table = new TestDictionary().Neutral("EA").Neutral("X").Neutral("Y").Suffix("B", "B40").Build().TableFor(SabitBilyali, SKF);

        Assert.Equal(["EA", "XY9"], AffixSegmenter.Segment("EAXY9", table).Tokens.Select(t => t.Text));
        Assert.Equal(["B", "XQ"], AffixSegmenter.Segment("BXQ", table).Tokens.Select(t => t.Text));
        Assert.Null(AffixSegmenter.Segment("BXQ", table).Tokens[1].Entry);
    }

    [Fact]
    public void A_digit_pattern_matches_a_letter_and_one_to_four_digits()
    {
        var table = SeedDictionary.Seeded.TableFor(SabitBilyali, SKF);

        Assert.Equal(["G100"], AffixSegmenter.Segment("G100", table).Tokens.Select(t => t.Text));
        Assert.NotNull(AffixSegmenter.Segment("G10", table).Tokens[0].Entry);
        Assert.Null(AffixSegmenter.Segment("G", table).Tokens[0].Entry);
    }

    [Fact]
    public void A_literal_token_wins_over_a_pattern_at_the_same_place()
    {
        var table = new TestDictionary().Neutral("G#").Suffix("G10", "G-ON").Build().TableFor(SabitBilyali, SKF);

        var split = AffixSegmenter.Segment("G10", table);

        Assert.Equal(["G-ON"], split.Tokens[0].Entry!.Classes);
    }

    [Fact]
    public void A_deeper_category_entry_wins_over_the_general_one()
    {
        var dictionary = new TestDictionary().Suffix("B", "GENEL").Add("B", AffixPosition.Suffix, EgikBilyali, null, "B40").Build();

        Assert.Equal(["B40"], AffixSegmenter.Segment("B", dictionary.TableFor(EgikBilyali, SKF)).Tokens[0].Entry!.Classes);
        Assert.Equal(["GENEL"], AffixSegmenter.Segment("B", dictionary.TableFor(SabitBilyali, SKF)).Tokens[0].Entry!.Classes);
    }

    [Fact]
    public void A_brand_entry_wins_over_the_general_one_for_its_brand_only()
    {
        var dictionary = new TestDictionary().Suffix("W", "GENEL").Add("W", AffixPosition.Suffix, Rulman, NSK).Build();

        Assert.Empty(AffixSegmenter.Segment("W", dictionary.TableFor(SabitBilyali, NSK)).Tokens[0].Entry!.Classes);
        Assert.Equal(["GENEL"], AffixSegmenter.Segment("W", dictionary.TableFor(SabitBilyali, SKF)).Tokens[0].Entry!.Classes);
    }

    [Fact]
    public void A_digit_only_token_of_a_brand_is_unknown_to_the_others()
    {
        var dictionary = SeedDictionary.Seeded;

        Assert.NotNull(AffixSegmenter.Segment("3", dictionary.TableFor(SabitBilyali, PRS)).Tokens[0].Entry);
        Assert.Null(AffixSegmenter.Segment("3", dictionary.TableFor(SabitBilyali, SKF)).Tokens[0].Entry);
    }

    [Fact]
    public void Splitting_does_not_depend_on_the_turkish_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            var table = new TestDictionary().Suffix("LI", "I-SINIFI").Build().TableFor(SabitBilyali, SKF);

            Assert.Equal(["I-SINIFI"], AffixSegmenter.Segment("LI", table).Tokens[0].Entry!.Classes);
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }
}
