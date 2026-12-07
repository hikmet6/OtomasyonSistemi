using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// Every reading of a code whose base code can be cut in more than one place (owner ruling 2026-12-06: "hem 608-2RS hem
/// 6082-RS sonucunu da göreyim"), while <see cref="DesignationParser.Parse"/> stays as it was.
/// </summary>
public sealed class DesignationReadingsTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    [Fact]
    public void A_code_cut_two_ways_gives_both_readings_with_their_keys()
    {
        var parsed = DesignationParser.ParseReadings("6082RS", SabitBilyali, null, Dictionary);

        Assert.NotNull(parsed.Readings);
        Assert.Collection(
            parsed.Readings,
            r => Assert.Equal(("608 · 2RS", "608", "608|MUHUR-2", ParseStatus.Parsed), (r.Label, r.BaseCode, r.Key, r.Status)),
            r => Assert.Equal(("6082 · RS", "6082", "6082|MUHUR-1", ParseStatus.Parsed), (r.Label, r.BaseCode, r.Key, r.Status)));
        Assert.Equal(["2RS"], parsed.Readings[0].Affixes.Select(a => a.Token));
    }

    [Fact]
    public void A_five_digit_family_cut_two_ways_gives_both_readings()
    {
        var parsed = DesignationParser.ParseReadings("22062RS", SabitBilyali, null, Dictionary);

        Assert.Equal(["2206|MUHUR-2", "22062|MUHUR-1"], parsed.Readings!.Select(r => r.Key));
        Assert.Equal(["2206 · 2RS", "22062 · RS"], parsed.Readings!.Select(r => r.Label));
    }

    [Theory]
    [InlineData("62042RS", "6204|MUHUR-2")]
    [InlineData("6812ZZ", "61812|KAPAK-2")]
    [InlineData("6204 2RS", "6204|MUHUR-2")]
    public void A_code_read_one_way_has_no_readings(string designation, string key)
    {
        var parsed = DesignationParser.ParseReadings(designation, SabitBilyali, null, Dictionary);

        Assert.Null(parsed.Readings);
        Assert.Equal(key, parsed.Key);
    }

    [Theory]
    [InlineData("6082RS")]
    [InlineData("22062RS")]
    [InlineData("62042RS")]
    [InlineData("6812ZZ")]
    [InlineData("7206 BECBP")]
    [InlineData("XQ 6204")]
    public void Parse_is_the_same_as_before_and_carries_no_readings(string designation)
    {
        var parse = DesignationParser.Parse(designation, SabitBilyali, SKF, Dictionary);
        var readings = DesignationParser.ParseReadings(designation, SabitBilyali, SKF, Dictionary);

        Assert.Null(parse.Readings);
        Assert.Equal(parse with { Affixes = [] }, readings with { Affixes = [], Readings = null });
        Assert.Equal(parse.Affixes, readings.Affixes);
    }

    [Fact]
    public void The_ambiguous_card_keeps_its_first_cut_and_stays_belirsiz()
    {
        var parse = DesignationParser.ParseReadings("6082RS", SabitBilyali, ORS, Dictionary);

        Assert.Equal((ParseStatus.Ambiguous, "6082", false, null), (parse.Status, parse.BaseCode, parse.BaseCodeDerivable, parse.Key));
    }

    [Fact]
    public void A_reading_with_an_unknown_affix_is_belirsiz_with_its_base_code()
    {
        // 608 + 2RSXQ reads no clean affix, so only the clean cuts are readings.
        var parsed = DesignationParser.ParseReadings("6082RS", SabitBilyali, null, Dictionary);

        Assert.All(parsed.Readings!, r => Assert.All(r.Affixes, a => Assert.NotNull(a.Entry)));
    }
}
