using System.Collections.Concurrent;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// One active row of the affix dictionary (Ek Kod Sözlüğü) as the engine reads it. <paramref name="Token"/> is upper
/// case; it may end with one <c>#</c>, which stands for one to four digits (<c>G#</c> reads G10, G100…).
/// </summary>
internal sealed record AffixEntry(
    Guid Id, string Token, AffixPosition Position, Guid CategoryId, Guid? BrandId, IReadOnlyList<string> Classes, AffixEffect Effect)
{
    public bool IsPattern => Token.EndsWith('#');

    /// <summary>The classes that go into the key: those of a determining affix, none for a neutral one.</summary>
    public IReadOnlyList<string> KeyClasses => Effect == AffixEffect.Determining ? Classes : [];
}

/// <summary>A category as the engine reads it: its parent, whether its equivalents are kept by hand, and its code scheme.</summary>
internal sealed record CategoryNode(Guid Id, Guid? ParentId, EquivalenceMode Mode, CodeScheme Scheme);

/// <summary>A base code alias (Ana Kod Eşi) of a category tree; both codes normalized.</summary>
internal sealed record AliasEntry(Guid CategoryId, string FromCode, string ToCode, BaseCodeAliasKind Kind);

/// <summary>A base code rule of a category tree: <c>68##</c> → <c>618##</c>, each <c>#</c> one digit carried over in order.</summary>
internal sealed record RuleEntry(Guid CategoryId, string FromPattern, string ToPattern);

/// <summary>Two classes that are conditionally equivalent (MUHUR-2 ~ MUHUR-2-TEMASSIZ).</summary>
internal sealed record ClassRelation(string ClassA, string ClassB);

/// <summary>One dictionary match: the entry and how many characters of the text it covers.</summary>
internal readonly record struct AffixMatch(AffixEntry Entry, int Length);

/// <summary>
/// Everything the engine reads, as one immutable snapshot of one <see cref="Version"/>: the category tree, the active
/// affix dictionary, the base code aliases and rules, the class relations, the brand names and the belt profiles.
/// Pure: built from lists, never touches the database.
/// </summary>
internal sealed class EquivalenceDictionary
{
    private readonly Dictionary<Guid, CategoryNode> categories;
    private readonly ConcurrentDictionary<(Guid Category, Guid? Brand), AffixTable> tables = new();

    public EquivalenceDictionary(
        long version,
        IEnumerable<CategoryNode> categories,
        IEnumerable<AffixEntry> affixes,
        IEnumerable<AliasEntry> aliases,
        IEnumerable<RuleEntry> rules,
        IEnumerable<ClassRelation> relations,
        IReadOnlyDictionary<Guid, string> brandNames,
        IReadOnlyList<BeltProfileInfo> beltProfiles)
    {
        Version = version;
        this.categories = categories.ToDictionary(c => c.Id);
        Affixes = [.. affixes];
        Aliases = [.. aliases];
        Rules = [.. rules];
        ClassRelations = [.. relations];
        BrandNames = brandNames;
        BeltProfiles = beltProfiles;
    }

    public long Version { get; }

    public IReadOnlyList<AffixEntry> Affixes { get; }

    public IReadOnlyList<AliasEntry> Aliases { get; }

    public IReadOnlyList<RuleEntry> Rules { get; }

    public IReadOnlyList<ClassRelation> ClassRelations { get; }

    public IReadOnlyDictionary<Guid, string> BrandNames { get; }

    public IReadOnlyList<BeltProfileInfo> BeltProfiles { get; }

    public CategoryNode? Category(Guid id) => categories.GetValueOrDefault(id);

    /// <summary>The category and its ancestors, the category first and the root last; empty for an unknown category.</summary>
    public IReadOnlyList<Guid> Chain(Guid categoryId)
    {
        var chain = new List<Guid>();
        for (Guid? current = categoryId; current is { } id && categories.TryGetValue(id, out var node) && !chain.Contains(id); current = node.ParentId)
        {
            chain.Add(id);
        }

        return chain;
    }

    public Guid? Root(Guid categoryId) => Chain(categoryId) is { Count: > 0 } chain ? chain[^1] : null;

    /// <summary>Whether the category or one of its ancestors keeps its equivalents by hand (Elle).</summary>
    public bool IsManual(Guid categoryId) => Chain(categoryId).Any(id => categories[id].Mode == EquivalenceMode.Manual);

    /// <summary>The conditional base code aliases that apply inside the tree of <paramref name="rootId"/>.</summary>
    public IReadOnlyList<(string From, string To)> ConditionalAliasesUnder(Guid rootId) =>
        [.. Aliases.Where(a => a.Kind == BaseCodeAliasKind.Conditional && Root(a.CategoryId) == rootId).Select(a => (a.FromCode, a.ToCode))];

    /// <summary>The dictionary as it applies to the cards of one category and brand.</summary>
    public AffixTable TableFor(Guid categoryId, Guid? brandId) =>
        tables.GetOrAdd((categoryId, brandId), key => new AffixTable(Affixes, Chain(key.Category), key.Brand));
}

/// <summary>
/// The affix dictionary as it applies to one category (its node and its ancestors) and one brand. For each token the
/// entry of the deepest category wins, then a brand's own entry over a general one; at the same place a literal token
/// wins over a pattern (<c>#</c>) when they are otherwise equal.
/// </summary>
internal sealed class AffixTable
{
    private const int MaxPatternDigits = 4;

    private readonly Dictionary<(AffixPosition Position, string Token), (AffixEntry Entry, int Rank)> literals = [];
    private readonly Dictionary<(AffixPosition Position, string Prefix), (AffixEntry Entry, int Rank)> patterns = [];
    private readonly int longestLiteral;

    public AffixTable(IEnumerable<AffixEntry> entries, IReadOnlyList<Guid> chain, Guid? brandId)
    {
        foreach (var entry in entries)
        {
            var depth = IndexOf(chain, entry.CategoryId);
            if (depth < 0 || (entry.BrandId is { } brand && brand != brandId))
            {
                continue;
            }

            // A smaller rank is better: the deeper category first, then the brand's own entry.
            var rank = (depth * 2) + (entry.BrandId is null ? 1 : 0);
            var token = Upper(entry.Token);
            if (entry.IsPattern)
            {
                Keep(patterns, (entry.Position, token[..^1]), entry, rank);
            }
            else
            {
                Keep(literals, (entry.Position, token), entry, rank);
                longestLiteral = Math.Max(longestLiteral, token.Length);
            }
        }
    }

    /// <summary>The most tokens <see cref="Completions"/> offers for one text.</summary>
    public const int MaxCompletions = 40;

    /// <summary>
    /// The literal tokens of <paramref name="position"/> that start with <paramref name="prefix"/> and are longer, the
    /// shortest first, at most <see cref="MaxCompletions"/>: what a token being typed in the search box may become.
    /// Patterns (<c>G#</c>) are not offered.
    /// </summary>
    public IReadOnlyList<AffixEntry> Completions(string prefix, AffixPosition position = AffixPosition.Suffix)
    {
        prefix = Upper(prefix);
        return
        [
            .. literals
                .Where(l => l.Key.Position == position && l.Key.Token.Length > prefix.Length && l.Key.Token.StartsWith(prefix, StringComparison.Ordinal))
                .OrderBy(l => l.Key.Token.Length)
                .ThenBy(l => l.Key.Token, StringComparer.Ordinal)
                .Take(MaxCompletions)
                .Select(l => l.Value.Entry),
        ];
    }

    /// <summary>The entry written exactly as <paramref name="token"/> (no pattern), or null.</summary>
    public AffixEntry? Find(string token, AffixPosition position) =>
        literals.TryGetValue((position, token), out var found) ? found.Entry : null;

    /// <summary>Every entry of the given positions that matches <paramref name="text"/> at <paramref name="at"/>, ending no later than <paramref name="end"/>.</summary>
    public IReadOnlyList<AffixMatch> MatchesAt(string text, int at, int end, IReadOnlyList<AffixPosition> positions)
    {
        var best = new Dictionary<int, (AffixEntry Entry, int Rank, bool Literal)>();
        foreach (var position in positions)
        {
            for (var length = 1; length <= longestLiteral && at + length <= end; length++)
            {
                if (literals.TryGetValue((position, text.Substring(at, length)), out var found))
                {
                    Better(best, length, (found.Entry, found.Rank, true));
                }
            }

            foreach (var ((patternPosition, prefix), found) in patterns)
            {
                if (patternPosition != position || at + prefix.Length >= end || string.CompareOrdinal(text, at, prefix, 0, prefix.Length) != 0)
                {
                    continue;
                }

                for (int digits = 1, i = at + prefix.Length; digits <= MaxPatternDigits && i < end && char.IsAsciiDigit(text[i]); digits++, i++)
                {
                    Better(best, prefix.Length + digits, (found.Entry, found.Rank, false));
                }
            }
        }

        return [.. best.OrderByDescending(b => b.Key).Select(b => new AffixMatch(b.Value.Entry, b.Key))];
    }

    internal static string Upper(string text) => string.Concat(text.Select(CodeNormalizer.Upper));

    private static void Better(Dictionary<int, (AffixEntry Entry, int Rank, bool Literal)> best, int length, (AffixEntry Entry, int Rank, bool Literal) candidate)
    {
        if (!best.TryGetValue(length, out var current)
            || candidate.Rank < current.Rank
            || (candidate.Rank == current.Rank && candidate.Literal && !current.Literal))
        {
            best[length] = candidate;
        }
    }

    private static void Keep<TKey>(Dictionary<TKey, (AffixEntry Entry, int Rank)> map, TKey key, AffixEntry entry, int rank)
        where TKey : notnull
    {
        if (!map.TryGetValue(key, out var current) || rank < current.Rank)
        {
            map[key] = (entry, rank);
        }
    }

    private static int IndexOf(IReadOnlyList<Guid> chain, Guid id)
    {
        for (var i = 0; i < chain.Count; i++)
        {
            if (chain[i] == id)
            {
                return i;
            }
        }

        return -1;
    }
}
