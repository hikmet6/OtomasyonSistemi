using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;

namespace Otomasyon.Modules.Catalog.Tests.Equivalence;

/// <summary>
/// A small category tree, brand list and affix dictionary for the pure engine tests: Rulman with its subcategories,
/// a belt category and a category kept by hand. Tests add entries with the builder methods, then <see cref="Build"/>.
/// </summary>
internal sealed class TestDictionary
{
    public static readonly Guid Rulman = Guid.Parse("00000000-0000-0000-0000-000000000001");
    public static readonly Guid SabitBilyali = Guid.Parse("00000000-0000-0000-0000-000000000002");
    public static readonly Guid EgikBilyali = Guid.Parse("00000000-0000-0000-0000-000000000003");
    public static readonly Guid SilindirikMakarali = Guid.Parse("00000000-0000-0000-0000-000000000004");
    public static readonly Guid KonikMakarali = Guid.Parse("00000000-0000-0000-0000-000000000005");
    public static readonly Guid OynakMakarali = Guid.Parse("00000000-0000-0000-0000-000000000006");
    public static readonly Guid Eksenel = Guid.Parse("00000000-0000-0000-0000-000000000007");
    public static readonly Guid Kayis = Guid.Parse("00000000-0000-0000-0000-000000000008");
    public static readonly Guid Gres = Guid.Parse("00000000-0000-0000-0000-000000000009");

    /// <summary>A second root, so the same base code in two roots is two keys.</summary>
    public static readonly Guid Lineer = Guid.Parse("00000000-0000-0000-0000-00000000000a");

    public static readonly Guid SKF = Guid.Parse("00000000-0000-0000-0000-000000000101");
    public static readonly Guid FAG = Guid.Parse("00000000-0000-0000-0000-000000000102");
    public static readonly Guid NSK = Guid.Parse("00000000-0000-0000-0000-000000000103");
    public static readonly Guid NTN = Guid.Parse("00000000-0000-0000-0000-000000000104");
    public static readonly Guid Koyo = Guid.Parse("00000000-0000-0000-0000-000000000105");
    public static readonly Guid Nachi = Guid.Parse("00000000-0000-0000-0000-000000000106");
    public static readonly Guid ORS = Guid.Parse("00000000-0000-0000-0000-000000000107");
    public static readonly Guid PRS = Guid.Parse("00000000-0000-0000-0000-000000000108");

    public static readonly IReadOnlyDictionary<Guid, string> Brands = new Dictionary<Guid, string>
    {
        [SKF] = "SKF", [FAG] = "FAG", [NSK] = "NSK", [NTN] = "NTN", [Koyo] = "Koyo", [Nachi] = "Nachi", [ORS] = "ORS", [PRS] = "PRS",
    };

    private readonly List<AffixEntry> affixes = [];
    private readonly List<AliasEntry> aliases = [];
    private readonly List<RuleEntry> rules = [];
    private readonly List<ClassRelation> relations = [];
    private readonly Dictionary<Guid, string> brands = new(Brands);

    public static IReadOnlyList<CategoryNode> Categories { get; } =
    [
        new(Rulman, null, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(SabitBilyali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(EgikBilyali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(SilindirikMakarali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(KonikMakarali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(OynakMakarali, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(Eksenel, Rulman, EquivalenceMode.Automatic, CodeScheme.Standard),
        new(Kayis, null, EquivalenceMode.Automatic, CodeScheme.Belt),
        new(Gres, null, EquivalenceMode.Manual, CodeScheme.Standard),
        new(Lineer, null, EquivalenceMode.Automatic, CodeScheme.Standard),
    ];

    public TestDictionary Suffix(string token, params string[] classes) => Add(token, AffixPosition.Suffix, Rulman, null, classes);

    public TestDictionary Neutral(string token) => Add(token, AffixPosition.Suffix, Rulman, null, []);

    public TestDictionary Add(string token, AffixPosition position, Guid category, Guid? brand, params string[] classes)
    {
        affixes.Add(new AffixEntry(
            Guid.NewGuid(), token, position, category, brand, classes, classes.Length > 0 ? AffixEffect.Determining : AffixEffect.Neutral));
        return this;
    }

    public TestDictionary Alias(string from, string to, BaseCodeAliasKind kind = BaseCodeAliasKind.Full, Guid? category = null)
    {
        aliases.Add(new AliasEntry(category ?? Rulman, from, to, kind));
        return this;
    }

    public TestDictionary Rule(string from, string to, Guid? category = null)
    {
        rules.Add(new RuleEntry(category ?? Rulman, from, to));
        return this;
    }

    public TestDictionary Relation(string a, string b)
    {
        relations.Add(new ClassRelation(a, b));
        return this;
    }

    public TestDictionary Brand(Guid id, string name)
    {
        brands[id] = name;
        return this;
    }

    public EquivalenceDictionary Build(long version = 1) =>
        new(version, Categories, affixes, aliases, rules, relations, brands, BeltTestProfiles.All);
}
