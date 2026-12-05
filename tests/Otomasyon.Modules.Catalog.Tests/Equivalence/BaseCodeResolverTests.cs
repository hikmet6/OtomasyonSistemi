using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>Turning a base code into the canonical one the key uses: an alias first, then a rule; never a chain.</summary>
public sealed class BaseCodeResolverTests
{
    private static readonly EquivalenceDictionary Dictionary = SeedDictionary.Seeded;

    [Theory]
    [InlineData("6806", "61806")]
    [InlineData("6822", "61822")]
    [InlineData("6906", "61906")]
    [InlineData("3206", "3206")]
    [InlineData("61806", "61806")]
    [InlineData("62/22", "62/22")]
    [InlineData("6222", "6222")]
    [InlineData("211", "211")]
    [InlineData("68222", "68222")]
    [InlineData("680", "680")]
    [InlineData("UC205", "UC205")]
    public void A_base_code_is_turned_into_its_canonical_code(string code, string canonical) =>
        Assert.Equal(canonical, BaseCodeResolver.Resolve(code, Dictionary.Chain(SabitBilyali), Dictionary));

    [Fact]
    public void A_rule_pattern_matches_the_whole_code_only() =>
        Assert.Equal("6822A", BaseCodeResolver.Resolve("6822A", Dictionary.Chain(SabitBilyali), Dictionary));

    [Fact]
    public void An_alias_wins_over_a_rule_and_the_result_is_not_resolved_again()
    {
        var dictionary = new TestDictionary().Rule("68##", "618##").Alias("6806", "9999").Alias("9999", "1111").Build();

        Assert.Equal("9999", BaseCodeResolver.Resolve("6806", dictionary.Chain(SabitBilyali), dictionary));
    }

    [Fact]
    public void A_conditional_alias_does_not_change_the_code() =>
        Assert.Equal("UCP205", BaseCodeResolver.Resolve("UCP205", Dictionary.Chain(SabitBilyali), Dictionary));

    [Fact]
    public void An_alias_of_a_deeper_category_wins_and_an_alias_of_another_tree_does_not_apply()
    {
        var dictionary = new TestDictionary().Alias("1234", "1000").Alias("1234", "2000", category: EgikBilyali).Alias("5555", "6666", category: Lineer).Build();

        Assert.Equal("2000", BaseCodeResolver.Resolve("1234", dictionary.Chain(EgikBilyali), dictionary));
        Assert.Equal("1000", BaseCodeResolver.Resolve("1234", dictionary.Chain(SabitBilyali), dictionary));
        Assert.Equal("5555", BaseCodeResolver.Resolve("5555", dictionary.Chain(SabitBilyali), dictionary));
    }

    [Theory]
    [InlineData("68##", "618##", true)]
    [InlineData("68##", "618#", false)]
    [InlineData("6#", "61#", true)]
    [InlineData("68", "618", false)]
    [InlineData("##", "6##", true)]
    public void A_rule_carries_each_digit_placeholder_once(string from, string to, bool valid) =>
        Assert.Equal(valid, BaseCodeResolver.IsValidRule(from, to));

    [Fact]
    public void The_resolver_reads_the_kind_of_alias()
    {
        var aliases = SeedDictionary.Seeded.Aliases;

        Assert.Contains(aliases, a => a is { FromCode: "UC205", Kind: BaseCodeAliasKind.Conditional });
        Assert.Contains(aliases, a => a is { FromCode: "3206", ToCode: "5206", Kind: BaseCodeAliasKind.Conditional });
    }
}
