using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using static Otomasyon.Modules.Catalog.Tests.Equivalence.TestDictionary;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// The shipped default dictionary (<c>Equivalence/Defaults/*.csv</c>) as load-defaults writes it, on the test category
/// tree with every brand the files name. The engine's rule tests run against it (review 07 M1), so they test the
/// behaviour that ships; <see cref="TestDictionary"/> stays for tests of one mechanism with entries of their own.
/// </summary>
internal static class SeedDictionary
{
    public static readonly Guid OynakBilyali = Guid.Parse("00000000-0000-0000-0000-000000000011");
    public static readonly Guid Igneli = Guid.Parse("00000000-0000-0000-0000-000000000012");
    public static readonly Guid YatakliRulman = Guid.Parse("00000000-0000-0000-0000-000000000013");
    public static readonly Guid Aksesuar = Guid.Parse("00000000-0000-0000-0000-000000000014");
    public static readonly Guid INA = Guid.Parse("00000000-0000-0000-0000-000000000109");
    public static readonly Guid Timken = Guid.Parse("00000000-0000-0000-0000-00000000010a");

    public static readonly IReadOnlyDictionary<string, Guid> CategoryKeys = new Dictionary<string, Guid>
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

    /// <summary>The test brands and the two more the files name.</summary>
    public static readonly IReadOnlyDictionary<Guid, string> AllBrands =
        Brands.Concat([new KeyValuePair<Guid, string>(INA, "INA"), new KeyValuePair<Guid, string>(Timken, "Timken")]).ToDictionary();

    public static readonly IReadOnlyList<DefaultAffixRow> Affixes = EquivalenceDefaultFiles.Affixes();

    public static readonly IReadOnlyList<DefaultRelationRow> Relations = EquivalenceDefaultFiles.Relations();

    public static readonly EquivalenceDictionary Seeded = Build();

    /// <summary>The dictionary as load-defaults writes it; a brand the list does not have would be skipped.</summary>
    private static EquivalenceDictionary Build()
    {
        var brands = AllBrands.ToDictionary(b => b.Value, b => b.Key);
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
        return new EquivalenceDictionary(1, categories, affixes, aliases, rules, relations, AllBrands, BeltTestProfiles.All);
    }
}
