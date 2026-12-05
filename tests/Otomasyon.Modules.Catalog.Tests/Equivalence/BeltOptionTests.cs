using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>A belt full code: option tokens at the end come off as whole words, the rest is the belt code.</summary>
public sealed class BeltOptionTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    [Theory]
    [InlineData("SPC 5300 Lw PU", "SPC5300LW|PU", "SPC 5300 Lw")]
    [InlineData("SPC 5300 Lw", "SPC5300LW|", "SPC 5300 Lw")]
    [InlineData("SPC5300", "SPC5300LW|", "SPC5300")]
    [InlineData("B 1350 L", "B1350LI|ACIK-UC", "B 1350")]
    [InlineData("B 1350 Li PVC PU", "B1350LI|PU+PVC", "B 1350 Li")]
    public void Options_go_into_the_key_and_the_rest_is_read_as_a_belt(string designation, string key, string beltCode)
    {
        var parsed = DesignationParser.Parse(designation, Kayis, SKF, Dictionary);

        Assert.Equal(ParseStatus.Parsed, parsed.Status);
        Assert.Equal(key, parsed.Key);
        Assert.Equal(beltCode, parsed.BeltCode);
    }

    [Fact]
    public void L_comes_off_only_as_a_whole_word_so_lw_stays_a_length_type() =>
        Assert.Equal("SPC5300LW|", DesignationParser.Parse("SPC 5300 Lw", Kayis, SKF, Dictionary).Key);

    [Fact]
    public void A_text_that_is_no_belt_is_belirsiz_with_the_reason()
    {
        var parsed = DesignationParser.Parse("B 1350 XYZ", Kayis, SKF, Dictionary);

        Assert.Equal(ParseStatus.Ambiguous, parsed.Status);
        Assert.Null(parsed.Key);
        Assert.Null(parsed.BaseCode);
        Assert.NotNull(parsed.Reason);
    }
}
