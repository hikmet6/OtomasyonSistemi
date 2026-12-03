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

    public EquivalenceDictionary Build(long version = 1) =>
        new(version, Categories, affixes, aliases, rules, relations, Brands, BeltTestProfiles.All);

    /// <summary>
    /// The entries the golden examples of the owner's table need, as the seed loads them (owner rulings of
    /// 2026-12-04, S1–S16: W only SKF and S only FAG, VV only NSK and non-contact, no Koyo LL, FAG C neutral on deep
    /// groove and 15° on angular contact, 3206 ≈ 5206 conditional).
    /// </summary>
    public static TestDictionary Bearings()
    {
        var d = new TestDictionary();
        foreach (var token in new[] { "2RS", "2RS1", "2RSH", "2RSR", "DDU", "LLU", "2NSE", "2HRS", "EE", "2RK" })
        {
            d.Suffix(token, "MUHUR-2");
        }

        foreach (var token in new[] { "RS", "RS1", "RSH", "DU", "LU", "NSE", "HRS", "RSR" })
        {
            d.Suffix(token, "MUHUR-1");
        }

        foreach (var token in new[] { "2RSL", "2RZ", "LLB", "LLH", "2RU", "2RD", "2NKE" })
        {
            d.Suffix(token, "MUHUR-2-TEMASSIZ");
        }

        d.Suffix("RSL", "MUHUR-1-TEMASSIZ").Suffix("RZ", "MUHUR-1-TEMASSIZ");
        foreach (var token in new[] { "ZZ", "2Z", "2ZR", "ZZE" })
        {
            d.Suffix(token, "KAPAK-2");
        }

        d.Suffix("Z", "KAPAK-1").Suffix("ZR", "KAPAK-1").Suffix("ZE", "KAPAK-1");
        d.Suffix("2ZNR", "KAPAK-2", "SEGMAN").Suffix("ZNR", "KAPAK-1", "SEGMAN").Suffix("NR", "SEGMAN").Suffix("N", "SEGMAN-KANAL");
        d.Suffix("2RSZ", "MUHUR-1", "KAPAK-1").Suffix("RSZ", "MUHUR-1", "KAPAK-1");
        d.Suffix("C2", "C2").Suffix("C3", "C3").Suffix("C4", "C4").Suffix("C5", "C5").Neutral("CN");
        d.Suffix("K", "K12").Suffix("K30", "K30").Suffix("P6", "P6").Suffix("P5", "P5").Suffix("P4", "P4").Suffix("B20", "B20").Suffix("CL7C", "CL7C");
        foreach (var token in new[]
        {
            "M", "MA", "MB", "ML", "MP", "M1", "J", "JA", "JP", "J2", "P", "PH", "TN", "TN9", "TVH", "TVP", "TVP2", "TVPB", "Y", "T", "T2",
            "E", "E1", "EA", "EC", "ECP", "ECJ", "ECM", "EW", "ET", "ET2", "E4", "XL", "X", "A", "Q", "R", "RH", "RHR", "RR", "JR",
            "CA", "CB", "CC", "W33", "GJN", "MT33", "HT", "LT", "WT",
        })
        {
            d.Neutral(token);
        }

        d.Add("G#", AffixPosition.Suffix, Rulman, null);
        d.Add("W", AffixPosition.Suffix, Rulman, NSK);
        d.Add("W", AffixPosition.Prefix, SabitBilyali, SKF, "INOX");
        d.Add("S", AffixPosition.Prefix, SabitBilyali, FAG, "INOX");
        d.Add("VV", AffixPosition.Suffix, Rulman, NSK, "MUHUR-2-TEMASSIZ");
        d.Add("2BRS", AffixPosition.Suffix, Rulman, FAG, "MUHUR-2-TEMASSIZ");
        d.Add("C", AffixPosition.Suffix, SabitBilyali, FAG);
        d.Add("E2", AffixPosition.Prefix, Rulman, null, "E2");
        d.Add("HR", AffixPosition.Prefix, Rulman, NSK);
        d.Add("4T", AffixPosition.Prefix, Rulman, NTN);
        d.Add("E", AffixPosition.Prefix, Rulman, Nachi);
        d.Add("5S", AffixPosition.Prefix, Rulman, NTN, "HIBRIT");
        d.Add("3", AffixPosition.Suffix, Rulman, PRS, "KAPLAMA-PIRINC");
        foreach (var series in new[] { "NU", "NJ", "NUP", "N", "NF", "NN", "NNU", "UC", "UCP", "YAR", "SY", "SI", "QJ" })
        {
            d.Add(series, AffixPosition.Series, Rulman, null);
        }

        d.Add("B", AffixPosition.Suffix, EgikBilyali, null, "B40");
        d.Add("BE", AffixPosition.Suffix, EgikBilyali, null, "B40");
        d.Add("BW", AffixPosition.Suffix, EgikBilyali, null, "B40");
        d.Add("AC", AffixPosition.Suffix, EgikBilyali, null, "A25");
        d.Add("CD", AffixPosition.Suffix, EgikBilyali, null, "TEMAS-15");
        foreach (var brand in new[] { FAG, NSK, NTN, Koyo, Nachi })
        {
            d.Add("C", AffixPosition.Suffix, EgikBilyali, brand, "TEMAS-15");
        }

        d.Add("PU", AffixPosition.Suffix, Kayis, null, "PU");
        d.Add("PVC", AffixPosition.Suffix, Kayis, null, "PVC");
        d.Add("L", AffixPosition.Suffix, Kayis, null, "ACIK-UC");
        d.Rule("68##", "618##").Rule("69##", "619##").Alias("3206", "5206", BaseCodeAliasKind.Conditional);
        d.Alias("UC205", "YAR205", BaseCodeAliasKind.Conditional).Alias("UCP205", "SY25", BaseCodeAliasKind.Conditional);
        d.Relation("MUHUR-2", "MUHUR-2-TEMASSIZ").Relation("MUHUR-1", "MUHUR-1-TEMASSIZ");
        return d;
    }
}
