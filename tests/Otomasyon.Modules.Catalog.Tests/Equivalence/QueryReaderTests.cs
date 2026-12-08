using System.Globalization;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// The search box text read without a category: through every context, completing the last token while it is typed,
/// with a brand name in front taken as a preference (issue 08).
/// </summary>
public sealed class QueryReaderTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    private static readonly Guid[] Contexts =
        [Rulman, SabitBilyali, EgikBilyali, KonikMakarali, SeedDictionary.YatakliRulman, Kayis];

    private static QueryRead Read(string query) => QueryReader.Read(query, Contexts, Dictionary);

    [Fact]
    public void A_complete_token_wins_and_is_not_completed()
    {
        var read = Read("6004 2RS");

        var reading = Assert.Single(read.Readings);
        Assert.Equal(["6004|MUHUR-2"], reading.Keys);
        Assert.Equal((null, "6004", Rulman, ParseStatus.Parsed), (reading.Label, reading.CanonicalBase, reading.RootCategoryId, reading.Status));
        Assert.Empty(read.Notices);
    }

    [Fact]
    public void A_token_being_typed_is_completed_and_the_keys_merge_into_one_reading()
    {
        var read = Read("6004 2R");

        var reading = Assert.Single(read.Readings);
        Assert.Contains("6004|MUHUR-2", reading.Keys);
        Assert.Contains("6004|MUHUR-2-TEMASSIZ", reading.Keys);
        Assert.DoesNotContain("6004|", reading.Keys);
        Assert.Equal(ParseStatus.Parsed, reading.Status);
    }

    [Fact]
    public void One_character_being_typed_falls_back_to_the_base_code()
    {
        var read = Read("6004 2");

        var reading = Assert.Single(read.Readings);
        Assert.Empty(reading.Keys);
        Assert.Equal(("6004", ParseStatus.Ambiguous), (reading.CanonicalBase, reading.Status));
        Assert.Contains(QueryReader.TooManyCompletions, read.Notices);
    }

    [Fact]
    public void More_than_twelve_keys_from_completion_fall_back_to_the_base_code()
    {
        var dictionary = new TestDictionary();
        foreach (var letter in "ABCDEFGHIJKLM")
        {
            dictionary.Suffix($"QQ{letter}", $"Q-{letter}");
        }

        var read = QueryReader.Read("6004 QQ", [Rulman], dictionary.Build());

        Assert.Empty(Assert.Single(read.Readings).Keys);
        Assert.Contains(QueryReader.TooManyCompletions, read.Notices);
    }

    [Fact]
    public void Twelve_keys_from_completion_still_merge()
    {
        var dictionary = new TestDictionary();
        foreach (var letter in "ABCDEFGHIJKL")
        {
            dictionary.Suffix($"QQ{letter}", $"Q-{letter}");
        }

        var read = QueryReader.Read("6004 QQ", [Rulman], dictionary.Build());

        Assert.Equal(12, Assert.Single(read.Readings).Keys.Count);
    }

    [Fact]
    public void A_trailing_separator_ends_the_token_so_it_is_not_completed()
    {
        var read = Read("6004 2R ");

        var reading = Assert.Single(read.Readings);
        Assert.Empty(reading.Keys);
        Assert.Contains("Ek kodu tanımlı değil: 2R", read.Notices);
    }

    [Fact]
    public void A_token_known_only_in_a_subcategory_is_read_there()
    {
        var read = Read("7206 B");

        var reading = Assert.Single(read.Readings);
        Assert.Equal(["7206|B40"], reading.Keys);
        Assert.Equal(EgikBilyali, reading.CategoryId);
    }

    [Fact]
    public void A_brand_in_front_is_taken_off_and_kept_as_a_preference()
    {
        var read = Read("SKF 6204 2RS");

        Assert.Equal(SKF, read.BrandId);
        Assert.Equal(["6204|MUHUR-2"], Assert.Single(read.Readings).Keys);
    }

    [Fact]
    public void A_brand_in_front_reads_that_brands_own_affixes()
    {
        var read = Read("NSK 6204VV");

        Assert.Equal(NSK, read.BrandId);
        Assert.Equal(["6204|MUHUR-2-TEMASSIZ"], Assert.Single(read.Readings).Keys);
    }

    [Fact]
    public void A_brands_own_affix_is_read_without_the_brand_too()
    {
        var read = Read("6204 VV");

        Assert.Null(read.BrandId);
        Assert.Equal(["6204|MUHUR-2-TEMASSIZ"], Assert.Single(read.Readings).Keys);
    }

    [Fact]
    public void A_brand_name_alone_is_not_taken_off()
    {
        var read = Read("skf");

        Assert.Null(read.BrandId);
        Assert.Equal(SKF, read.BrandOnly);
        Assert.Empty(read.Readings);
    }

    [Fact]
    public void Lower_case_reads_alike_in_the_turkish_culture()
    {
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = new CultureInfo("tr-TR");

            var read = Read("nachi 6204-2nse");

            Assert.Equal(Nachi, read.BrandId);
            Assert.Equal(["6204|MUHUR-2"], Assert.Single(read.Readings).Keys);
            Assert.Equal(["6204|KAPAK-2"], Assert.Single(Read("6204 zz").Readings).Keys);
        }
        finally
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = culture;
        }
    }

    [Fact]
    public void A_code_cut_two_ways_gives_two_labelled_readings()
    {
        var read = Read("6082RS");

        Assert.Equal(["608 · 2RS", "6082 · RS"], read.Readings.Select(r => r.Label));
        Assert.Equal([["608|MUHUR-2"], ["6082|MUHUR-1"]], read.Readings.Select(r => r.Keys));
    }

    [Fact]
    public void A_code_written_together_read_one_way_has_no_label()
    {
        var reading = Assert.Single(Read("62042RS").Readings);

        Assert.Equal((null, "6204|MUHUR-2"), (reading.Label, Assert.Single(reading.Keys)));
    }

    [Fact]
    public void An_unknown_affix_leaves_a_base_code_reading_with_a_notice()
    {
        var read = Read("22210 EAXY9");

        var reading = Assert.Single(read.Readings);
        Assert.Empty(reading.Keys);
        Assert.Equal("22210", reading.CanonicalBase);
        Assert.Contains("Ek kodu tanımlı değil: XY9", read.Notices);
    }

    [Fact]
    public void A_rule_reads_the_base_code_canonically()
    {
        Assert.Equal(["61806|"], Assert.Single(Read("6806").Readings).Keys);
    }

    [Fact]
    public void A_text_without_digits_has_no_reading()
    {
        Assert.Empty(Read("rulman skf").Readings);
    }

    [Fact]
    public void A_belt_code_is_read_in_the_belt_category()
    {
        var reading = Assert.Single(Read("SPC 5300 Lw").Readings);

        Assert.Equal(Kayis, reading.RootCategoryId);
        Assert.NotNull(reading.Belt);
    }

    [Fact]
    public void A_head_of_one_prefix_written_many_times_reads_at_once()
    {
        // S and SS are both prefixes for FAG: every way to cut the run used to be tried (review 08 I1).
        var watch = System.Diagnostics.Stopwatch.StartNew();

        var read = Read("FAG " + new string('S', 60) + "6204");
        var parse = DesignationParser.ParseReadings(new string('S', 60) + "6204", SabitBilyali, FAG, Dictionary);

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"Took {watch.Elapsed}.");
        Assert.Equal(FAG, read.BrandId);
        Assert.Equal(ParseStatus.Parsed, parse.Status);
        Assert.Equal(30, parse.Affixes.Count(a => a.Token == "SS"));
    }

    [Fact]
    public void One_character_after_a_full_affix_keeps_the_affix_and_says_to_go_on()
    {
        // 6204 2RS D, on the way to a D affix: the 2RS already typed still reads (review 08 M3).
        var read = Read("6204 2RS D");

        var reading = Assert.Single(read.Readings);
        Assert.Equal(["6204|MUHUR-2"], reading.Keys);
        Assert.Equal(ParseStatus.Parsed, reading.Status);
        Assert.Contains(QueryReader.TooManyCompletions, read.Notices);
    }

    [Fact]
    public void A_reading_found_both_labelled_and_unlabelled_in_one_tree_is_one_labelled_reading()
    {
        // 2RS is known in the whole tree, RS only in Sabit Bilyalı: Rulman reads 6082RS one way, Sabit Bilyalı two ways (review 08 M9).
        var dictionary = new TestDictionary().Suffix("2RS", "MUHUR-2").Add("RS", AffixPosition.Suffix, SabitBilyali, null, "MUHUR-1").Build();

        var read = QueryReader.Read("6082RS", [Rulman, SabitBilyali], dictionary);

        Assert.Equal(
            [("608 · 2RS", "608|MUHUR-2"), ("6082 · RS", "6082|MUHUR-1")],
            read.Readings.Select(r => (r.Label, Assert.Single(r.Keys))).Order());
    }

    [Fact]
    public void A_lone_reading_left_of_a_code_cut_two_ways_has_no_label()
    {
        // RS's classes make the key of 6082 + RS too long, so only 608 + 2RS reads.
        var dictionary = new TestDictionary().Suffix("2RS", "MUHUR-2").Suffix("RS", new string('M', EquivalenceRules.KeyLength)).Build();

        var reading = Assert.Single(QueryReader.Read("6082RS", [Rulman], dictionary).Readings);

        Assert.Equal((null, "608|MUHUR-2"), (reading.Label, Assert.Single(reading.Keys)));
    }

    [Fact]
    public void A_brand_name_of_two_words_is_taken_off()
    {
        var dictionary = new TestDictionary().Suffix("2RS", "MUHUR-2").Brand(Koyo, "Koyo Seiko").Build();

        var read = QueryReader.Read("koyo seiko 6204 2RS", [Rulman], dictionary);

        Assert.Equal(Koyo, read.BrandId);
        Assert.Equal(["6204|MUHUR-2"], Assert.Single(read.Readings).Keys);
    }

    [Fact]
    public void Completions_list_the_suffix_tokens_that_start_with_the_text()
    {
        var table = Dictionary.TableFor(SabitBilyali, null);

        var completions = table.Completions("2RS");

        Assert.Contains(completions, e => e.Token == "2RSH");
        Assert.Contains(completions, e => e.Token == "2RSL");
        Assert.DoesNotContain(completions, e => e.Token == "2RS");
        Assert.DoesNotContain(completions, e => e.Token == "VV");
        Assert.True(table.Completions("").Count <= AffixTable.MaxCompletions);
    }
}
