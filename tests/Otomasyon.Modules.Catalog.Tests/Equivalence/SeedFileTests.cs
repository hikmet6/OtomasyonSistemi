using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// The default dictionary files (<c>Equivalence/Defaults/*.csv</c>): every row keeps the dictionary rules, the owner's
/// golden rows read cleanly with the seeded dictionary, and the owner's rulings S8–S16 are in the files.
/// </summary>
public sealed class SeedFileTests
{
    private static readonly Guid OynakBilyali = Guid.Parse("00000000-0000-0000-0000-000000000011");
    private static readonly Guid Igneli = Guid.Parse("00000000-0000-0000-0000-000000000012");
    private static readonly Guid YatakliRulman = Guid.Parse("00000000-0000-0000-0000-000000000013");
    private static readonly Guid Aksesuar = Guid.Parse("00000000-0000-0000-0000-000000000014");

    private static readonly IReadOnlyDictionary<string, Guid> CategoryKeys = new Dictionary<string, Guid>
    {
        ["Rulman"] = Rulman,
        ["Rulman/Sabit Bilyalı"] = SabitBilyali,
        ["Rulman/Eğik Bilyalı"] = EgikBilyali,
        ["Rulman/Oynak Bilyalı"] = OynakBilyali,
        ["Rulman/Silindirik Makaralı"] = SilindirikMakarali,
        ["Rulman/Konik Makaralı"] = KonikMakarali,
        ["Rulman/Oynak Makaralı"] = OynakMakarali,
        ["Rulman/İğneli"] = Igneli,
        ["Rulman/Eksenel"] = Eksenel,
        ["Rulman/Yataklı Rulman"] = YatakliRulman,
        ["RulmanAksesuar"] = Aksesuar,
        ["Lineer"] = Lineer,
        ["Kayis"] = Kayis,
    };

    private static readonly IReadOnlyList<DefaultAffixRow> Affixes = EquivalenceDefaultFiles.Affixes();
    private static readonly IReadOnlyList<DefaultRelationRow> Relations = EquivalenceDefaultFiles.Relations();
    private static readonly EquivalenceDictionary Seeded = Build();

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

    [Fact]
    public void Every_file_reads_without_a_bad_row()
    {
        Assert.NotEmpty(EquivalenceDefaultFiles.Categories());
        Assert.True(Affixes.Count > 200);
        Assert.NotEmpty(Relations);
    }

    [Fact]
    public void Every_affix_row_keeps_the_dictionary_rules_and_is_written_normalized()
    {
        foreach (var row in Affixes)
        {
            var (affix, field, message) = AffixRules.Check(row.Token, row.Position, row.Brands.Count > 0, row.Classes, row.Effect);

            Assert.True(affix is not null, $"Satır {row.Line} ({row.Token}): {field} {message}");
            Assert.Equal(row.Token, affix.Token);
            Assert.Equal(row.Classes.Order(StringComparer.Ordinal), affix.Classes);
        }
    }

    [Fact]
    public void A_natural_key_is_in_the_file_once()
    {
        var keys = Affixes.SelectMany(r => (r.Brands.Count == 0 ? [string.Empty] : r.Brands).Select(b => (r.Group, r.Position, r.Token, b))).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void An_all_digit_token_always_has_a_brand() =>
        Assert.DoesNotContain(Affixes, r => r.Brands.Count == 0 && r.Token.TrimEnd('#').All(char.IsAsciiDigit));

    [Fact]
    public void Every_group_named_in_a_row_is_a_category_of_the_file()
    {
        var keys = EquivalenceDefaultFiles.Categories().Select(c => c.Key).ToHashSet();

        Assert.All(Affixes, r => Assert.Contains(r.Group, keys));
        Assert.All(Relations.Where(r => r.Group is not null), r => Assert.Contains(r.Group!, keys));
        Assert.Equal(keys.Order(), CategoryKeys.Keys.Order());
    }

    [Fact]
    public void Every_class_of_a_relation_is_used_by_the_dictionary()
    {
        var used = Affixes.SelectMany(r => r.Classes).ToHashSet();

        Assert.All(
            Relations.Where(r => r.Kind == DefaultRelationKind.ClassRelation).SelectMany(r => new[] { r.From, r.To }),
            c => Assert.Contains(c, used));
    }

    [Fact]
    public void Every_rule_carries_its_digits() =>
        Assert.All(Relations.Where(r => r.Kind == DefaultRelationKind.Rule), r => Assert.True(BaseCodeResolver.IsValidRule(r.From, r.To)));

    [Theory]
    [MemberData(nameof(GoldenCards))]
    public void Every_golden_code_reads_with_the_seeded_dictionary_into_its_row_key(string row, string card)
    {
        var golden = EquivalenceGoldenData.Rows.Single(r => r.Name == row);
        var code = golden.Cards.Single(c => c.ToString() == card);

        var parsed = DesignationParser.Parse(code.Designation, code.Category, code.Brand, Seeded);

        Assert.True(parsed.Status == ParseStatus.Parsed, parsed.Reason);
        Assert.Equal(golden.Key, parsed.Key);
    }

    [Fact]
    public void Two_golden_rows_never_share_a_key_with_the_seeded_dictionary()
    {
        var keys = EquivalenceGoldenData.Rows.Select(r => DesignationParser.Parse(r.Cards[0].Designation, r.Cards[0].Category, r.Cards[0].Brand, Seeded).Key).ToList();

        Assert.Equal(keys.Count, keys.Distinct().Count());
    }

    [Fact]
    public void S8_w_is_the_skf_and_s_the_fag_ina_stainless_prefix_and_ss_has_no_brand()
    {
        Assert.Equal(["SKF"], Row("Rulman/Sabit Bilyalı", "W", AffixPosition.Prefix).Brands);
        Assert.Equal(["FAG", "INA"], Row("Rulman/Sabit Bilyalı", "S", AffixPosition.Prefix).Brands);
        Assert.Empty(Row("Rulman/Sabit Bilyalı", "SS", AffixPosition.Prefix).Brands);
        Assert.All(new[] { "W", "S", "SS" }, t => Assert.Equal(["INOX"], Row("Rulman/Sabit Bilyalı", t, AffixPosition.Prefix).Classes));
        Assert.Equal(Parse("W 6204-2Z", SabitBilyali, SKF).Key, Parse("S6204-2Z", SabitBilyali, FAG).Key);
        Assert.Equal(ParseStatus.Ambiguous, Parse("W 6204-2Z", SabitBilyali, NSK).Status);
    }

    [Fact]
    public void S9_h_is_an_adapter_sleeve_series_and_not_stainless()
    {
        var h = Assert.Single(Affixes, r => r.Token == "H");

        Assert.Equal(("RulmanAksesuar", AffixPosition.Series), (h.Group, h.Position));
        Assert.Equal("H208|", Parse("H 208", Aksesuar, SKF).Key);
    }

    [Fact]
    public void S10_vv_is_an_nsk_non_contact_seal_and_there_is_no_koyo_ll()
    {
        Assert.Equal(["NSK"], Assert.Single(Affixes, r => r.Token == "VV").Brands);
        Assert.DoesNotContain(Affixes, r => r.Token == "LL");
        Assert.Equal("6204|MUHUR-2-TEMASSIZ", Parse("6204VV", SabitBilyali, NSK).Key);
        Assert.Equal(ParseStatus.Ambiguous, Parse("6204VV", SabitBilyali, Nachi).Status);
        Assert.Equal("6204|MUHUR-2", Parse("6204-2RK", SabitBilyali, Koyo).Key);
        Assert.Equal("6204|MUHUR-2-TEMASSIZ", Parse("6204-2RU", SabitBilyali, Koyo).Key);
    }

    [Theory]
    [InlineData("2RSL")]
    [InlineData("LLH")]
    [InlineData("2RD")]
    public void S11_light_contact_seals_are_in_the_non_contact_class(string token) =>
        Assert.Equal(["MUHUR-2-TEMASSIZ"], Assert.Single(Affixes, r => r.Token == token).Classes);

    [Fact]
    public void S12_fag_c_is_neutral_on_deep_groove_and_fifteen_degrees_on_angular_contact()
    {
        var deepGroove = Row("Rulman/Sabit Bilyalı", "C", AffixPosition.Suffix);
        var angular = Row("Rulman/Eğik Bilyalı", "C", AffixPosition.Suffix);

        Assert.Equal(AffixEffect.Neutral, deepGroove.Effect);
        Assert.Equal(["FAG"], deepGroove.Brands);
        Assert.Equal(["FAG", "NSK", "NTN", "Koyo", "Nachi"], angular.Brands);
        Assert.Equal(["TEMAS-15"], angular.Classes);
        Assert.Equal("7206|TEMAS-15", Parse("7206-C", EgikBilyali, FAG).Key);
    }

    [Fact]
    public void S13_fag_2brs_is_non_contact_and_2hrs_2rsr_are_contact()
    {
        var brs = Assert.Single(Affixes, r => r.Token == "2BRS");

        Assert.Equal(["FAG"], brs.Brands);
        Assert.Equal(["MUHUR-2-TEMASSIZ"], brs.Classes);
        Assert.Equal(["MUHUR-2"], Assert.Single(Affixes, r => r.Token == "2HRS").Classes);
        Assert.Equal(["MUHUR-2"], Assert.Single(Affixes, r => r.Token == "2RSR").Classes);
    }

    [Fact]
    public void S14_3206_and_5206_are_conditional_aliases_only()
    {
        var alias = Assert.Single(Relations, r => r.From == "3206");

        Assert.Equal((DefaultRelationKind.ConditionalAlias, "5206"), (alias.Kind, alias.To));
        Assert.Equal("3206|", Parse("3206", EgikBilyali, SKF).Key);
        Assert.Contains(ConditionalKeys.For("3206|", Seeded.ClassRelations, Seeded.ConditionalAliasesUnder(Rulman)), k => k.Key == "5206|");
    }

    [Fact]
    public void S15_rulman_has_nine_subcategories_and_accessories_and_linear_are_their_own_roots()
    {
        var categories = EquivalenceDefaultFiles.Categories();

        Assert.Equal(
            ["Sabit Bilyalı", "Eğik Bilyalı", "Oynak Bilyalı", "Silindirik Makaralı", "Konik Makaralı", "Oynak Makaralı", "İğneli", "Eksenel", "Yataklı Rulman"],
            categories.Where(c => c.Group == "Rulman" && !c.IsRoot).Select(c => c.Name));
        Assert.Equal(["Rulman", "RulmanAksesuar", "Lineer", "Kayis"], categories.Where(c => c.IsRoot).Select(c => c.Key));
        Assert.Equal(CodeScheme.Belt, Assert.Single(categories, c => c.Key == "Kayis").Scheme);
    }

    [Fact]
    public void S16_insert_bearings_and_units_are_bearing_series_and_only_the_housings_are_accessories()
    {
        Assert.All(new[] { "UC", "YAR", "UCP", "SY" }, t => Assert.Equal("Rulman", Assert.Single(Affixes, r => r.Token == t).Group));
        Assert.All(new[] { "SN", "SNL" }, t => Assert.Equal("RulmanAksesuar", Assert.Single(Affixes, r => r.Token == t).Group));
        Assert.Contains(ConditionalKeys.For(Parse("UCP 205", YatakliRulman, SKF).Key!, [], Seeded.ConditionalAliasesUnder(Rulman)), k => k.Key == "SY25|");
    }

    [Fact]
    public void A_non_contact_seal_is_conditionally_equivalent_to_the_contact_seal()
    {
        var contact = Parse("6004 2RS", SabitBilyali, SKF).Key!;

        Assert.Contains(ConditionalKeys.For(contact, Seeded.ClassRelations, []), k => k.Key == Parse("6004 2RSL", SabitBilyali, SKF).Key);
    }

    private static DefaultAffixRow Row(string group, string token, AffixPosition position) =>
        Assert.Single(Affixes, r => r.Group == group && r.Token == token && r.Position == position);

    private static DesignationParse Parse(string designation, Guid category, Guid brand) => DesignationParser.Parse(designation, category, brand, Seeded);

    /// <summary>The dictionary as load-defaults writes it, on the test tree; a brand the test list does not have (INA) is skipped.</summary>
    private static EquivalenceDictionary Build()
    {
        var brands = Brands.ToDictionary(b => b.Value, b => b.Key);
        var affixes = new List<AffixEntry>();
        foreach (var row in Affixes)
        {
            foreach (var brand in row.Brands.Count == 0 ? [null] : row.Brands.Select(b => brands.TryGetValue(b, out var id) ? id : (Guid?)Guid.Empty))
            {
                if (brand != Guid.Empty)
                {
                    affixes.Add(new AffixEntry(Guid.NewGuid(), row.Token, row.Position, CategoryKeys[row.Group], brand, row.Classes, row.Effect));
                }
            }
        }

        var categories = Categories.Concat(
        [
            new CategoryNode(OynakBilyali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
            new CategoryNode(Igneli, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
            new CategoryNode(YatakliRulman, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
            new CategoryNode(Aksesuar, null, EquivalenceMode.Automatic, CodeScheme.Standard),
        ]);
        var aliases = Relations.Where(r => r.Kind is DefaultRelationKind.Alias or DefaultRelationKind.ConditionalAlias)
            .Select(r => new AliasEntry(CategoryKeys[r.Group!], r.From, r.To, r.Kind == DefaultRelationKind.Alias ? BaseCodeAliasKind.Full : BaseCodeAliasKind.Conditional));
        var rules = Relations.Where(r => r.Kind == DefaultRelationKind.Rule).Select(r => new RuleEntry(CategoryKeys[r.Group!], r.From, r.To));
        var relations = Relations.Where(r => r.Kind == DefaultRelationKind.ClassRelation).Select(r => new ClassRelation(r.From, r.To));
        return new EquivalenceDictionary(1, categories, affixes, aliases, rules, relations, Brands, BeltTestProfiles.All);
    }
}
