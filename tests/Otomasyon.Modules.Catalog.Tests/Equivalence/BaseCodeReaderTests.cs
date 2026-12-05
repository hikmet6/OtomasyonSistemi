using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>Where the base code of a full code ends, with or without separators.</summary>
public sealed class BaseCodeReaderTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    [Theory]
    [InlineData("62042RS", "6204", "2RS")]
    [InlineData("6204-2RS", "6204", "2RS")]
    [InlineData("63082RS", "6308", "2RS")]
    [InlineData("22210EAE4", "22210", "EA,E4")]
    [InlineData("222102RS", "22210", "2RS")]
    [InlineData("160042RS", "16004", "2RS")]
    [InlineData("61806", "61806", "")]
    [InlineData("618062RS", "61806", "2RS")]
    [InlineData("62/22", "62/22", "")]
    [InlineData("62/22DDU", "62/22", "DDU")]
    [InlineData("618/500", "618/500", "")]
    [InlineData("6205/2RS", "6205", "2RS")]
    [InlineData("30206", "30206", "")]
    [InlineData("51206", "51206", "")]
    [InlineData("6220 2RS", "6220", "2RS")]
    public void The_base_code_is_the_first_digit_run_cut_to_four_digits_unless_it_is_a_five_digit_family(string designation, string baseCode, string affixes)
    {
        var parsed = DesignationParser.Parse(designation, SabitBilyali, SKF, Dictionary);

        Assert.Equal(baseCode, parsed.BaseCode);
        Assert.Equal(affixes, string.Join(",", parsed.Affixes.Select(a => a.Token)));
    }

    [Theory]
    [InlineData("NU 206", "NU206")]
    [InlineData("NU206ET", "NU206")]
    [InlineData("NUP 206", "NUP206")]
    [InlineData("N 206", "N206")]
    [InlineData("UCP 205", "UCP205")]
    public void A_series_prefix_is_read_with_the_digits(string designation, string baseCode) =>
        Assert.Equal(baseCode, DesignationParser.Parse(designation, SilindirikMakarali, SKF, Dictionary).BaseCode);

    [Theory]
    [InlineData("4T-30206", "4T")]
    [InlineData("5S-6204", "5S")]
    public void A_prefix_that_starts_with_a_digit_is_split_off_before_the_base_code(string designation, string prefix)
    {
        var parsed = DesignationParser.Parse(designation, KonikMakarali, NTN, Dictionary);

        Assert.Equal(designation[^(designation.Length - prefix.Length - 1)..], parsed.BaseCode);
        Assert.Contains(parsed.Affixes, a => a.Token == prefix && a.Entry is not null);
    }

    [Fact]
    public void A_brand_prefix_is_split_off_for_its_brand()
    {
        var parsed = DesignationParser.Parse("HR30206J", KonikMakarali, NSK, Dictionary);

        Assert.Equal("30206", parsed.BaseCode);
        Assert.Equal(["HR", "J"], parsed.Affixes.Select(a => a.Token));
    }

    [Theory]
    [InlineData("22", true)]
    [InlineData("23", true)]
    [InlineData("24", true)]
    [InlineData("21", true)]
    [InlineData("29", true)]
    [InlineData("30", true)]
    [InlineData("33", true)]
    [InlineData("51", true)]
    [InlineData("54", true)]
    [InlineData("81", true)]
    [InlineData("89", true)]
    [InlineData("618", true)]
    [InlineData("619", true)]
    [InlineData("160", true)]
    [InlineData("622", true)]
    [InlineData("623", true)]
    [InlineData("630", true)]
    [InlineData("718", true)]
    [InlineData("719", true)]
    [InlineData("620", false)]
    [InlineData("63", false)]
    [InlineData("60", false)]
    [InlineData("72", false)]
    [InlineData("12", false)]
    [InlineData("13", false)]
    [InlineData("55", false)]
    public void The_five_digit_families_are_fixed(string start, bool family) =>
        Assert.Equal(family, BaseCodeReader.FiveDigitFamilies.Contains(start));
}
