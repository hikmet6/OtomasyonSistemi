using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>A full code read into its base code, affixes and equivalence key, on the owner's examples and the issue's rules.</summary>
public sealed class DesignationParserTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    public static TheoryData<string, string> GoldenCards()
    {
        var data = new TheoryData<string, string>();
        foreach (var row in EquivalenceGoldenData.Rows)
        {
            foreach (var card in row.Cards)
            {
                data.Add(row.Name, card.ToString());
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(GoldenCards))]
    public void Every_code_of_a_golden_row_reads_into_the_row_key_with_no_unclassified_affix(string row, string card)
    {
        var golden = EquivalenceGoldenData.Rows.Single(r => r.Name == row);
        var parsed = Parse(golden.Cards.Single(c => c.ToString() == card));

        Assert.Equal(ParseStatus.Parsed, parsed.Status);
        Assert.All(parsed.Affixes, a => Assert.NotNull(a.Entry));
        Assert.Equal(golden.Key, parsed.Key);
        Assert.Equal(Rulman, parsed.RootCategoryId);
    }

    [Fact]
    public void Two_golden_rows_never_share_a_key()
    {
        var keys = EquivalenceGoldenData.Rows.Select(r => Parse(r.Cards[0]).Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void Fag_c_is_generation_c_on_deep_groove_and_fifteen_degrees_on_angular_contact()
    {
        Assert.Equal("6204|", DesignationParser.Parse("6204-C", SabitBilyali, FAG, Dictionary).Key);
        Assert.Equal("7206|TEMAS-15", DesignationParser.Parse("7206-C", EgikBilyali, FAG, Dictionary).Key);
        Assert.NotEqual(
            DesignationParser.Parse("7206-C", EgikBilyali, FAG, Dictionary).Key, DesignationParser.Parse("7206-B", EgikBilyali, FAG, Dictionary).Key);
        Assert.Equal(ParseStatus.Ambiguous, DesignationParser.Parse("6204-C", SabitBilyali, SKF, Dictionary).Status);
    }

    [Theory]
    [InlineData("6204-2RSL", "SKF")]
    [InlineData("6204VV", "NSK")]
    [InlineData("6204LLB", "NTN")]
    [InlineData("6204LLH", "NTN")]
    [InlineData("6204-C-2BRS", "FAG")]
    [InlineData("6204-2RU", "Koyo")]
    [InlineData("6204-2RD", "Koyo")]
    public void Non_contact_and_light_contact_seals_are_one_class_apart_from_the_contact_seal(string designation, string brand)
    {
        var brandId = Brands.Single(b => b.Value == brand).Key;

        Assert.Equal("6204|MUHUR-2-TEMASSIZ", Key(designation, brandId));
    }

    [Fact]
    public void Vv_is_an_nsk_seal_only() =>
        Assert.Equal(ParseStatus.Ambiguous, DesignationParser.Parse("6204VV", SabitBilyali, Nachi, Dictionary).Status);

    [Theory]
    [InlineData("6204 ZZ C3", "6204 ZZ")]
    [InlineData("62/22", "6222")]
    [InlineData("6204", "6204 2RS")]
    [InlineData("6204 2RS", "6204 ZZ")]
    [InlineData("6204", "6204 ZZ")]
    [InlineData("NU 206", "NJ 206")]
    [InlineData("NU 206", "6206")]
    [InlineData("NJ 206", "6206")]
    [InlineData("6004 2RSL", "6004 2RS")]
    public void Codes_that_are_different_products_get_different_keys(string first, string second) =>
        Assert.NotEqual(Key(first, SKF), Key(second, SKF));

    [Fact]
    public void An_ors_three_digit_code_is_not_the_6_series_bearing()
    {
        Assert.Equal("211|", Key("ORS 211", ORS));
        Assert.Equal("6211|", Key("6211", ORS));
    }

    [Fact]
    public void A_neutral_ball_grade_written_with_the_brand_does_not_change_the_key() =>
        Assert.Equal(Key("6004 ZZ C3", SKF), Key("ORS 6004 ZZ G100 C3", ORS));

    [Fact]
    public void The_6806_spelling_is_the_61806_bearing_but_keeps_its_own_base_code()
    {
        var parsed = DesignationParser.Parse("6806", SabitBilyali, NSK, Dictionary);

        Assert.Equal("6806", parsed.BaseCode);
        Assert.Equal("61806", parsed.CanonicalBase);
        Assert.Equal("61806|", parsed.Key);
    }

    [Theory]
    [InlineData("6204ZZC3")]
    [InlineData("6204 ZZ C3")]
    [InlineData("6204-ZZ-C3")]
    [InlineData("6204.ZZ.C3")]
    [InlineData("6204-2Z/C3")]
    [InlineData("6204 zz c3")]
    public void Separators_are_hints_and_case_does_not_matter(string designation) =>
        Assert.Equal("6204|C3+KAPAK-2", Key(designation, NSK));

    [Fact]
    public void A_code_reads_the_same_under_the_turkish_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("NKI20|", Key("nki 20", SKF));
            Assert.Equal("6204|MUHUR-2", Key("6204-2rs1", SKF));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Fact]
    public void A_series_is_part_of_the_base_code_and_a_prefix_is_not()
    {
        var series = DesignationParser.Parse("NU 206 ECP", SilindirikMakarali, SKF, Dictionary);
        var prefix = DesignationParser.Parse("W 6204-2Z", SabitBilyali, SKF, Dictionary);
        var fag = DesignationParser.Parse("S6204-2Z", SabitBilyali, FAG, Dictionary);

        Assert.Equal("NU206", series.BaseCode);
        Assert.Contains(series.Affixes, a => a is { Token: "NU", Position: AffixPosition.Series });
        Assert.Equal("6204", prefix.BaseCode);
        Assert.Equal("6204|INOX+KAPAK-2", prefix.Key);
        Assert.Equal(prefix.Key, fag.Key);
    }

    [Theory]
    [InlineData("ABC6204", "A", "BC")]
    [InlineData("XYZ6204", "X", "YZ")]
    public void Two_heads_of_equal_count_that_both_end_in_a_series_read_as_the_search_before_review_08_did(
        string code, string prefix, string series)
    {
        // A · BC and AB · C both read the head in two tokens ending in a series. The search that tried every cut kept the
        // last one found (the shortest first token); the reading from the digits back must keep it too, or a card saved
        // before and recomputed after would change key (review 08 fix round R6).
        var dictionary = new TestDictionary()
            .Add(prefix, AffixPosition.Prefix, Rulman, null).Add(code[..2], AffixPosition.Prefix, Rulman, null)
            .Add(series, AffixPosition.Series, Rulman, null).Add(code[2..3], AffixPosition.Series, Rulman, null)
            .Build();

        var parsed = DesignationParser.Parse(code, SabitBilyali, SKF, dictionary);

        Assert.Equal(
            [(prefix, AffixPosition.Prefix), (series, AffixPosition.Series)],
            parsed.Affixes.Where(a => a.Position != AffixPosition.Suffix).Select(a => (a.Token, a.Position)));
    }

    [Fact]
    public void A_brand_prefix_counts_only_for_its_brand()
    {
        var nsk = DesignationParser.Parse("HR30206J", KonikMakarali, NSK, Dictionary);
        var skf = DesignationParser.Parse("HR30206J", KonikMakarali, SKF, Dictionary);

        Assert.Equal("30206|", nsk.Key);
        Assert.Equal(ParseStatus.Ambiguous, skf.Status);
        Assert.Contains(skf.Affixes, a => a is { Token: "HR", Position: AffixPosition.Prefix, Entry: null });
        Assert.False(skf.BaseCodeDerivable);
    }

    [Fact]
    public void An_unclassified_affix_leaves_the_card_belirsiz_with_the_unknown_part_as_one_token()
    {
        var parsed = DesignationParser.Parse("22210EAUV9", OynakMakarali, NSK, Dictionary);

        Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
        Assert.Null(parsed.Key);
        Assert.Equal("22210", parsed.BaseCode);
        Assert.True(parsed.BaseCodeDerivable);
        var unknown = Assert.Single(parsed.Affixes, a => a.Entry is null);
        Assert.Equal("UV9", unknown.Token);
        Assert.Equal(AffixPosition.Suffix, unknown.Position);
        Assert.NotNull(parsed.Reason);
    }

    [Fact]
    public void A_code_without_digits_has_no_base_code()
    {
        var parsed = DesignationParser.Parse("KAPAK", SabitBilyali, SKF, Dictionary);

        Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
        Assert.Null(parsed.BaseCode);
        Assert.Null(parsed.Key);
    }

    [Fact]
    public void A_category_kept_by_hand_is_not_read()
    {
        var parsed = DesignationParser.Parse("6204 2RS", Gres, SKF, Dictionary);

        Assert.Equal(ParseStatus.Manual, parsed.Status);
        Assert.Null(parsed.Key);
        Assert.Empty(parsed.Affixes);
    }

    [Fact]
    public void B_is_forty_degrees_in_the_angular_contact_subcategory_and_unknown_elsewhere()
    {
        Assert.Equal("7206|B40", DesignationParser.Parse("7206 B", EgikBilyali, SKF, Dictionary).Key);
        Assert.Equal(ParseStatus.Ambiguous, DesignationParser.Parse("6206 B", SabitBilyali, SKF, Dictionary).Status);
    }

    [Fact]
    public void B_is_a_belt_profile_in_a_belt_category()
    {
        var parsed = DesignationParser.Parse("B 1350", Kayis, SKF, Dictionary);

        Assert.Equal(ParseStatus.Parsed, parsed.Status);
        Assert.Equal("B1350LI|", parsed.Key);
    }

    [Fact]
    public void The_same_code_in_two_root_categories_is_two_scopes()
    {
        var bearing = DesignationParser.Parse("6204", SabitBilyali, SKF, Dictionary);
        var linear = DesignationParser.Parse("6204", Lineer, SKF, Dictionary);

        Assert.Equal(bearing.Key, linear.Key);
        Assert.NotEqual(bearing.RootCategoryId, linear.RootCategoryId);
    }

    /// <summary>Review 07 domain I1: a part that splits two ways goes to the queue whole, so defining it settles it.</summary>
    [Fact]
    public void A_part_that_splits_two_ways_is_one_undefined_affix()
    {
        var dictionary = new TestDictionary().Suffix("Z", "KAPAK-1").Suffix("ZZ", "KAPAK-2").Suffix("NR", "SEGMAN").Suffix("ZNR", "KAPAK-1", "SEGMAN").Build();

        var parsed = DesignationParser.Parse("6305ZZNR", SabitBilyali, NSK, dictionary);

        Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
        Assert.Equal(["ZZNR"], parsed.Affixes.Where(a => a.Entry is null).Select(a => a.Token));
        Assert.Contains("birden çok biçimde", parsed.Reason, StringComparison.Ordinal);
    }

    /// <summary>Review 07 domain I2: digits written together are cut where the rest reads; two such cuts leave the card Belirsiz.</summary>
    [Theory]
    [InlineData("62042RS", "6204|MUHUR-2")]
    [InlineData("63052RS", "6305|MUHUR-2")]
    [InlineData("160022RS", "16002|MUHUR-2")]
    [InlineData("6202RS", "6202|MUHUR-1")]
    [InlineData("6202Z", "6202|KAPAK-1")]
    [InlineData("6082RS", null)]
    [InlineData("6262RS", null)]
    [InlineData("62202RS", null)]
    [InlineData("62/222RS", null)]
    public void Digits_written_together_are_cut_only_where_one_reading_is_clean(string designation, string? key)
    {
        var parsed = DesignationParser.Parse(designation, SabitBilyali, ORS, Dictionary);

        Assert.Equal(key, parsed.Key);
        if (key is null)
        {
            // A reading is kept but not derivable, so a chosen base code does not make the card Elle (fix-round N3).
            Assert.Equal((ParseStatus.Ambiguous, false), (parsed.Status, parsed.BaseCodeDerivable));
            Assert.NotNull(parsed.BaseCode);
            Assert.Contains("birden çok biçimde okunabiliyor", parsed.Reason, StringComparison.Ordinal);
        }
    }

    /// <summary>Review 07 I4: a key longer than its column leaves the card Belirsiz with a reason instead of failing the save.</summary>
    [Fact]
    public void A_key_longer_than_its_column_leaves_the_card_ambiguous()
    {
        var classes = Enumerable.Range(1, 4).Select(i => new string((char)('A' + i), 40)).ToArray();
        var dictionary = new TestDictionary().Suffix("XY", classes).Build();

        var parsed = DesignationParser.Parse("6204 XY", SabitBilyali, SKF, dictionary);

        Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
        Assert.Null(parsed.Key);
        Assert.Contains("anahtarı çok uzun", parsed.Reason, StringComparison.Ordinal);
    }

    private static DesignationParse Parse(EquivalenceGoldenData.Card card) =>
        DesignationParser.Parse(card.Designation, card.Category, card.Brand, Dictionary);

    private static string? Key(string designation, Guid brand) => DesignationParser.Parse(designation, SabitBilyali, brand, Dictionary).Key;
}
