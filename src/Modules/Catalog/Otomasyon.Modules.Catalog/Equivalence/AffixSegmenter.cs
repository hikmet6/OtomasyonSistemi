using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>One piece of a split: the text as read and its dictionary entry, or null when the dictionary does not know it.</summary>
internal sealed record AffixToken(string Text, AffixEntry? Entry);

/// <summary>
/// How a text was split into tokens. <see cref="Ambiguous"/> is true when two equally good splits put different
/// classes into the key (XY+Z against X+YZ): the engine then cannot choose and the card stays Belirsiz.
/// </summary>
internal sealed record AffixSplit(IReadOnlyList<AffixToken> Tokens, bool Ambiguous);

/// <summary>
/// Splits a text written together (<c>ZZC3</c>, <c>EAE4</c>) into dictionary tokens. The split that covers the most
/// characters with dictionary tokens wins, then the one with the fewest tokens; a run the dictionary does not know
/// becomes one unclassified token. Pure.
/// </summary>
internal static class AffixSegmenter
{
    private static readonly AffixPosition[] Suffixes = [AffixPosition.Suffix];

    public static AffixSplit Segment(string text, AffixTable table) => Segment(text, table, Suffixes);

    public static AffixSplit Segment(string text, AffixTable table, IReadOnlyList<AffixPosition> positions)
    {
        text = AffixTable.Upper(text);
        var n = text.Length;
        if (n == 0)
        {
            return new AffixSplit([], false);
        }

        // best[i]: the best split of text[i..], its score and the class sets of every split with that score.
        var best = new Best?[n + 1];
        best[n] = new Best(0, 0, [], [string.Empty]);
        for (var i = n - 1; i >= 0; i--)
        {
            Best? current = null;
            foreach (var match in table.MatchesAt(text, i, n, positions))
            {
                current = Combine(current, new AffixToken(text.Substring(i, match.Length), match.Entry), match.Length, best[i + match.Length]!);
            }

            for (var j = n; j > i; j--)
            {
                current = Combine(current, new AffixToken(text[i..j], null), 0, best[j]!);
            }

            best[i] = current;
        }

        return new AffixSplit(Widen(best[0]!.Tokens), best[0]!.ClassSets.Count > 1);
    }

    /// <summary>
    /// An unclassified run takes in the one-character neutral tokens next to it (review 07 I4): in <c>EAXY9</c> the
    /// queue shows <c>XY9</c>, not <c>9</c> with X and Y read as cage letters, so adding it to the dictionary adds the
    /// real affix. A determining token or a longer one stops it.
    /// </summary>
    private static List<AffixToken> Widen(IReadOnlyList<AffixToken> tokens)
    {
        var list = tokens.ToList();
        for (var i = 0; i < list.Count; i++)
        {
            if (list[i].Entry is not null)
            {
                continue;
            }

            var (first, last) = (i, i);
            while (first > 0 && Joins(list[first - 1]))
            {
                first--;
            }

            while (last < list.Count - 1 && Joins(list[last + 1]))
            {
                last++;
            }

            if (first == last)
            {
                continue;
            }

            var text = string.Concat(list.Skip(first).Take(last - first + 1).Select(t => t.Text));
            list.RemoveRange(first, last - first + 1);
            list.Insert(first, new AffixToken(text, null));
            i = first;
        }

        return list;
    }

    private static bool Joins(AffixToken token) => token.Entry is null || (token.Text.Length == 1 && token.Entry.Effect == AffixEffect.Neutral);

    private static Best Combine(Best? current, AffixToken token, int matched, Best rest)
    {
        var candidate = new Best(
            matched + rest.Matched,
            1 + rest.Count,
            [token, .. rest.Tokens],
            [.. rest.ClassSets.Select(set => Join(token, set))]);

        if (current is null || candidate.Matched > current.Matched || (candidate.Matched == current.Matched && candidate.Count < current.Count))
        {
            return candidate;
        }

        if (candidate.Matched == current.Matched && candidate.Count == current.Count)
        {
            return current with { ClassSets = [.. current.ClassSets.Union(candidate.ClassSets)] };
        }

        return current;
    }

    /// <summary>The classes a split puts into the key, as one comparable text; an unknown token counts as itself.</summary>
    private static string Join(AffixToken token, string rest)
    {
        var classes = token.Entry is { } entry ? entry.KeyClasses : [$"?{token.Text}"];
        return string.Join('+', classes.Concat(rest.Split('+', StringSplitOptions.RemoveEmptyEntries)).Distinct().Order(StringComparer.Ordinal));
    }

    private sealed record Best(int Matched, int Count, IReadOnlyList<AffixToken> Tokens, IReadOnlyList<string> ClassSets);
}
