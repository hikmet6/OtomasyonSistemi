using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// One way the search text reads (Okuma): a base code in one category tree and the keys its cards are found by.
/// <see cref="Keys"/> holds one key for a plain reading, several when a token being typed was completed, and none for a
/// reading of the base code only (an affix the dictionary does not know: layers 1 and 2 stay empty). <see cref="Label"/>
/// is set when the code is cut two ways (<c>608 · 2RS</c>). <see cref="CategoryId"/> is the context it was read in.
/// </summary>
internal sealed record QueryReading(
    string? Label,
    Guid RootCategoryId,
    Guid CategoryId,
    string BaseCode,
    string CanonicalBase,
    IReadOnlyList<string> Keys,
    ParseStatus Status,
    IReadOnlyList<ParsedAffix> Affixes,
    ParsedBeltCode? Belt);

/// <summary>
/// The search text as read: the brand written in front (<see cref="BrandId"/>, a preference), the text left, its
/// readings in the engine's order, and notices for the user. <see cref="BrandOnly"/> is set when the text is only a
/// brand name (<c>skf</c>): a brand and text search, no reading.
/// </summary>
internal sealed record QueryRead(
    Guid? BrandId, Guid? BrandOnly, string Text, IReadOnlyList<QueryReading> Readings, IReadOnlyList<string> Notices);

/// <summary>
/// Reads a search text that names no category (issue 08). The text is parsed in every context (the automatic
/// categories that have cards, and the belt categories) and the readings are told apart by category tree, canonical base
/// code and key. In a tree where some context reads the text cleanly (Ayrıştı), the contexts that do not are dropped
/// (<c>7206 B</c>: B is only known in Eğik Bilyalı). In a tree where none does, in this order:
/// <list type="number">
/// <item>a brand's own affix read with that brand (<c>6204 VV</c>: NSK), the keys of every brand merged;</item>
/// <item>the last token, still being typed, completed to the dictionary's tokens (<c>6004 2R</c> → 2RS, 2RSH, 2RSL…),
/// the keys merged into one reading; at most <see cref="MaxCompletedKeys"/> keys, a token of at least two characters,
/// no trailing separator (a blank ends the token too); one character after affixes already read keeps those;</item>
/// <item>otherwise the base code alone, with a notice naming the unknown affix.</item>
/// </list>
/// Pure.
/// </summary>
internal static class QueryReader
{
    /// <summary>More keys than this from completing a token read as the base code alone.</summary>
    public const int MaxCompletedKeys = 12;

    /// <summary>The token being typed is completed only from this many characters on.</summary>
    public const int MinCompletionLength = 2;

    public const string TooManyCompletions = "Çok sayıda olası ek; yazmaya devam edin.";

    public static QueryRead Read(
        string? query,
        IReadOnlyList<Guid> contexts,
        EquivalenceDictionary dictionary,
        Func<Guid, string, bool>? ownsBase = null)
    {
        var text = query ?? string.Empty;
        var (brandId, rest) = StripBrand(text, dictionary);
        if (string.IsNullOrWhiteSpace(rest))
        {
            return new QueryRead(null, brandId, text.Trim(), [], []);
        }

        var readings = new List<QueryReading>();
        var notices = new List<string>();
        foreach (var tree in contexts.Distinct().GroupBy(c => dictionary.Root(c)).Where(g => g.Key is not null))
        {
            ReadTree(rest, tree.Key!.Value, [.. tree], brandId, dictionary, ownsBase, readings, notices);
        }

        return new QueryRead(brandId, null, rest.Trim(), readings, [.. notices.Distinct()]);
    }

    private static void ReadTree(
        string text,
        Guid root,
        IReadOnlyList<Guid> contexts,
        Guid? brandId,
        EquivalenceDictionary dictionary,
        Func<Guid, string, bool>? ownsBase,
        List<QueryReading> readings,
        List<string> notices)
    {
        var parses = contexts
            .Select(c => (Context: c, Parse: DesignationParser.ParseReadings(text, c, brandId, dictionary)))
            .Where(p => p.Parse.Status != ParseStatus.Manual)
            .ToList();

        var clean = new List<Found>();
        foreach (var (context, parse) in parses)
        {
            if (parse.Readings is { } cuts)
            {
                clean.AddRange(cuts.Where(r => r.Status == ParseStatus.Parsed)
                    .Select(r => new Found(context, r.Label, r.BaseCode, r.CanonicalBase!, r.Key!, r.Affixes, null)));
            }
            else if (parse is { Status: ParseStatus.Parsed, CanonicalBase: not null, Key: not null })
            {
                clean.Add(new Found(context, null, parse.BaseCode!, parse.CanonicalBase, parse.Key, parse.Affixes, parse.Belt));
            }
        }

        if (clean.Count > 0)
        {
            // One reading per base code and key, a labelled one kept over the same reading found unlabelled in another
            // context; a label only while two or more readings stand in the tree (review 08 M9).
            var kept = Owned(clean, ownsBase)
                .GroupBy(f => (f.CanonicalBase, f.Key))
                .Select(g => g.FirstOrDefault(f => f.Label is not null) ?? g.First())
                .ToList();
            foreach (var found in kept)
            {
                readings.Add(new QueryReading(
                    kept.Count > 1 ? found.Label : null, root, found.Context, found.BaseCode, found.CanonicalBase, [found.Key], ParseStatus.Parsed, found.Affixes, found.Belt));
            }

            return;
        }

        var standard = parses.Where(p => dictionary.Category(p.Context)?.Scheme == CodeScheme.Standard).ToList();
        var best = standard
            .Where(p => p.Parse is { BaseCodeDerivable: true, BaseCode: not null, CanonicalBase: not null })
            .OrderBy(p => p.Parse.Affixes.Count(a => a.Entry is null))
            .Select(p => ((Guid Context, DesignationParse Parse)?)p)
            .FirstOrDefault();
        if (best is not { } fallback)
        {
            return;
        }

        if (brandId is null && Merged(BrandAffixes(text, standard, dictionary), ownsBase) is { Count: > 0 } branded)
        {
            Add(branded);
            return;
        }

        if (Completion(text, fallback.Parse) is { } partial)
        {
            if (partial.Length >= MinCompletionLength)
            {
                var completed = Completed(text, partial, standard, brandId, dictionary);
                var merged = Merged(completed, ownsBase);
                if (merged.Sum(m => m.Keys.Count) > MaxCompletedKeys)
                {
                    BaseOnly(TooManyCompletions);
                    return;
                }

                if (merged.Count > 0)
                {
                    Add(merged);
                    return;
                }
            }
            else
            {
                // One character after affixes already read (6204 2RS D): those affixes still read, and the notice says
                // to go on (review 08 M3); without any, the base code alone.
                var typed = Merged(Head(text[..^partial.Length], standard, brandId, dictionary), ownsBase);
                if (typed.Count > 0)
                {
                    Add(typed);
                    notices.Add(TooManyCompletions);
                }
                else
                {
                    BaseOnly(TooManyCompletions);
                }

                return;
            }
        }

        var unknown = fallback.Parse.Affixes.Where(a => a.Entry is null).Select(a => a.Token).ToList();
        BaseOnly(unknown.Count > 0 ? $"Ek kodu tanımlı değil: {string.Join(", ", unknown)}" : fallback.Parse.Reason);

        void Add(IReadOnlyList<QueryReading> merged)
        {
            readings.AddRange(merged.Select(m => m with { RootCategoryId = root }));
        }

        void BaseOnly(string? notice)
        {
            var parse = fallback.Parse;
            readings.Add(new QueryReading(
                null, root, fallback.Context, parse.BaseCode!, parse.CanonicalBase!, [], ParseStatus.Ambiguous, parse.Affixes, null));
            if (notice is not null)
            {
                notices.Add(notice);
            }
        }
    }

    /// <summary>
    /// When contexts read the same base code to different keys (an affix defined apart in a subcategory), those whose
    /// category has cards of that base code win; if none has, every reading stays.
    /// </summary>
    private static IEnumerable<Found> Owned(IReadOnlyList<Found> found, Func<Guid, string, bool>? ownsBase)
    {
        if (ownsBase is null)
        {
            return found;
        }

        return found.GroupBy(f => f.CanonicalBase).SelectMany(group =>
        {
            if (group.Select(f => f.Key).Distinct().Count() < 2)
            {
                return group;
            }

            var owners = group.Where(f => ownsBase(f.Context, f.CanonicalBase)).ToList();
            return owners.Count > 0 ? owners : (IEnumerable<Found>)group;
        });
    }

    /// <summary>The readings of each base code, their keys merged into one reading (root set by the caller).</summary>
    private static List<QueryReading> Merged(IReadOnlyList<Found> found, Func<Guid, string, bool>? ownsBase) =>
    [
        .. Owned(found, ownsBase)
            .GroupBy(f => f.CanonicalBase)
            .Select(g => new QueryReading(
                null, Guid.Empty, g.First().Context, g.First().BaseCode, g.Key,
                [.. g.Select(f => f.Key).Distinct(StringComparer.Ordinal)], ParseStatus.Parsed, g.First().Affixes, null)),
    ];

    /// <summary>The text read with each brand that has affixes of its own: <c>6204 VV</c> is NSK's.</summary>
    private static List<Found> BrandAffixes(
        string text, IReadOnlyList<(Guid Context, DesignationParse Parse)> contexts, EquivalenceDictionary dictionary)
    {
        var found = new List<Found>();
        foreach (var brand in dictionary.Affixes.Where(a => a.BrandId is not null).Select(a => a.BrandId!.Value).Distinct())
        {
            foreach (var (context, _) in contexts)
            {
                if (DesignationParser.Parse(text, context, brand, dictionary) is { Status: ParseStatus.Parsed, CanonicalBase: { } canonical, Key: { } key } parse)
                {
                    found.Add(new Found(context, null, parse.BaseCode!, canonical, key, parse.Affixes, null));
                }
            }
        }

        return found;
    }

    /// <summary>
    /// The token being typed: the last affix when the dictionary does not know it and the text ends with it, with no
    /// separator after it; null otherwise.
    /// </summary>
    private static string? Completion(string text, DesignationParse parse)
    {
        if (text.Length == 0 || !char.IsLetterOrDigit(text[^1])
            || parse.Affixes is not [.., { Position: AffixPosition.Suffix, Entry: null, Token: var token }]
            || token.Length > text.Length
            || AffixTable.Upper(text[^token.Length..]) != token)
        {
            return null;
        }

        return token;
    }

    /// <summary>Every completion of the token being typed that adds a class, read in every context.</summary>
    private static List<Found> Completed(
        string text,
        string partial,
        IReadOnlyList<(Guid Context, DesignationParse Parse)> contexts,
        Guid? brandId,
        EquivalenceDictionary dictionary)
    {
        var head = text[..^partial.Length];
        var found = new List<Found>();
        foreach (var (context, _) in contexts)
        {
            foreach (var entry in dictionary.TableFor(context, brandId).Completions(partial))
            {
                if (entry.KeyClasses.Count == 0)
                {
                    // A neutral token would read as the bare base code, which is not what is being typed.
                    continue;
                }

                if (DesignationParser.Parse(head + AffixTable.Upper(entry.Token), context, brandId, dictionary)
                    is { Status: ParseStatus.Parsed, CanonicalBase: { } canonical, Key: { } key } parse)
                {
                    found.Add(new Found(context, null, parse.BaseCode!, canonical, key, parse.Affixes, null));
                }
            }
        }

        return found;
    }

    /// <summary>The text read in every context without the token being typed, when what is left carries a class.</summary>
    private static List<Found> Head(
        string head, IReadOnlyList<(Guid Context, DesignationParse Parse)> contexts, Guid? brandId, EquivalenceDictionary dictionary)
    {
        var found = new List<Found>();
        foreach (var (context, _) in contexts)
        {
            if (DesignationParser.Parse(head, context, brandId, dictionary) is { Status: ParseStatus.Parsed, CanonicalBase: { } canonical, Key: { } key } parse
                && EquivalenceKeyBuilder.TryRead(key, out _, out var classes) && classes.Count > 0)
            {
                found.Add(new Found(context, null, parse.BaseCode!, canonical, key, parse.Affixes, null));
            }
        }

        return found;
    }

    /// <summary>
    /// A known brand name written in front (<c>SKF 6204-2RSH</c>, <c>Koyo Seiko 6204</c>), folded as names are: the
    /// longest name that matches whole words wins (review 08 N10).
    /// </summary>
    private static (Guid? BrandId, string Remainder) StripBrand(string text, EquivalenceDictionary dictionary)
    {
        var trimmed = text.TrimStart();
        var wordEnds = new List<int>();
        for (var at = 0; at < trimmed.Length; at++)
        {
            if (!char.IsWhiteSpace(trimmed[at]) && (at + 1 == trimmed.Length || char.IsWhiteSpace(trimmed[at + 1])))
            {
                wordEnds.Add(at + 1);
            }
        }

        var names = dictionary.BrandNames
            .Select(b => (Id: b.Key, Name: b.Value, Folded: SearchText.Fold(b.Value)))
            .Where(b => b.Folded.Length > 0)
            .OrderBy(b => b.Name, StringComparer.Ordinal)
            .ToList();
        var longest = names.Count == 0 ? 0 : names.Max(b => b.Folded.Count(c => c == ' ') + 1);
        for (var words = Math.Min(longest, wordEnds.Count); words >= 1; words--)
        {
            var end = wordEnds[words - 1];
            var written = SearchText.Fold(trimmed[..end]);
            foreach (var brand in names)
            {
                if (brand.Folded == written)
                {
                    return (brand.Id, trimmed[end..].TrimStart());
                }
            }
        }

        return (null, text);
    }

    private sealed record Found(
        Guid Context, string? Label, string BaseCode, string CanonicalBase, string Key, IReadOnlyList<ParsedAffix> Affixes, ParsedBeltCode? Belt);
}
