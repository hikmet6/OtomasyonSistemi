using System.Text;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;

namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>One affix of a full code as read: the text, where it stood, and its dictionary entry (null: unclassified).</summary>
internal sealed record ParsedAffix(string Token, AffixPosition Position, AffixEntry? Entry);

/// <summary>
/// A full code read by the engine. <see cref="BaseCode"/> is the base code as the catalog writes it (normalized; null
/// when none could be read); <see cref="BaseCodeDerivable"/> says whether the card's base code may be taken from it
/// (false when an unknown text stands in front of it). <see cref="Key"/> is set only when <see cref="Status"/> is
/// <see cref="ParseStatus.Parsed"/>; otherwise <see cref="Reason"/> says why in Turkish.
/// </summary>
internal sealed record DesignationParse(
    ParseStatus Status,
    string? BaseCode,
    bool BaseCodeDerivable,
    string? BeltCode,
    ParsedBeltCode? Belt,
    string? CanonicalBase,
    string? Key,
    Guid? RootCategoryId,
    IReadOnlyList<ParsedAffix> Affixes,
    string? Reason);

/// <summary>
/// Reads a full code (Tam Kod) into its base code, affixes and equivalence key, for a card of one category and brand.
/// Separators are hints, not rules: <c>6204ZZC3</c>, <c>6204 ZZ C3</c> and <c>6204-2Z/C3</c> read alike. Pure.
/// <list type="number">
/// <item>The card's brand name written in front (<c>ORS 211</c>) is dropped.</item>
/// <item>Prefixes (Önek) and a series (Seri Öneki, part of the base code: <c>NU 206</c>) are read up to the base code's
/// digits; a prefix may start with a digit (<c>4T-30206</c>). An unknown text there leaves the card Belirsiz.</item>
/// <item>The base code is the digit run, cut to four digits unless it starts a five-digit family
/// (<see cref="BaseCodeReader"/>); a slash joins two digit runs (<c>62/22</c>, <c>618/500</c>) unless it separates an
/// affix (<c>6205/2RS</c>).</item>
/// <item>The rest is split into suffixes (Sonek) per separated part (<see cref="AffixSegmenter"/>).</item>
/// </list>
/// In a belt category the trailing whole words that are suffixes come off and the rest is read as a belt code.
/// A category kept by hand (Elle), or under one, is not read.
/// </summary>
internal static class DesignationParser
{
    private static readonly AffixPosition[] Heads = [AffixPosition.Prefix, AffixPosition.Series];

    /// <summary>The key would not fit its column (review 07 I4): the card stays Belirsiz instead of failing the save.</summary>
    private static readonly string KeyTooLong =
        $"Eşdeğerlik anahtarı çok uzun (en fazla {EquivalenceRules.KeyLength} karakter); eklerin sınıf adlarını kısaltın.";

    public static DesignationParse Parse(string? designation, Guid categoryId, Guid? brandId, EquivalenceDictionary dictionary)
    {
        if (dictionary.Category(categoryId) is not { } category)
        {
            return Fail(null, [], "Kartın kategorisi bulunamadı.");
        }

        var root = dictionary.Root(categoryId);
        if (dictionary.IsManual(categoryId))
        {
            return new DesignationParse(ParseStatus.Manual, null, false, null, null, null, null, root, [], null);
        }

        if (string.IsNullOrWhiteSpace(designation))
        {
            return Fail(root, [], "Tam kod boş.");
        }

        var table = dictionary.TableFor(categoryId, brandId);
        return category.Scheme == CodeScheme.Belt
            ? Belt(designation, root, table, dictionary)
            : Standard(designation, categoryId, brandId, root, table, dictionary);
    }

    private static DesignationParse Standard(
        string designation, Guid categoryId, Guid? brandId, Guid? root, AffixTable table, EquivalenceDictionary dictionary)
    {
        var text = Compact(designation);
        text = WithoutBrand(text, brandId, dictionary);
        var affixes = new List<ParsedAffix>();

        var start = BaseStart(text, table, affixes, out var series);
        if (start < 0)
        {
            affixes.AddRange(Suffixes(text, 0, table, out _));
            return Fail(root, affixes, "Tam kodda ana kodun rakamları yok.");
        }

        var headKnown = affixes.All(a => a.Entry is not null);
        var end = BaseEnd(text, start);
        var baseCode = series + text.Code[start..end];
        var suffixes = Suffixes(text, end, table, out var ambiguousAt);
        affixes.AddRange(suffixes);

        var unknown = affixes.Where(a => a.Entry is null).Select(a => a.Token).ToList();
        string? reason = null;
        if (unknown.Count > 0)
        {
            reason = $"Ek kod sözlüğünde olmayan ek: {string.Join(", ", unknown)}.";
        }
        else if (ambiguousAt is { } part)
        {
            reason = $"\"{part}\" eki birden çok biçimde ayrılabiliyor; sözlükte bir yazımı netleştirin.";
        }

        var canonical = BaseCodeResolver.Resolve(baseCode, dictionary.Chain(categoryId), dictionary);
        if (reason is not null)
        {
            return new DesignationParse(ParseStatus.Ambiguous, baseCode, headKnown, null, null, canonical, null, root, affixes, reason);
        }

        var key = EquivalenceKeyBuilder.Build(canonical, affixes.SelectMany(a => a.Entry!.KeyClasses));
        if (key.Length > EquivalenceRules.KeyLength)
        {
            return new DesignationParse(ParseStatus.Ambiguous, baseCode, true, null, null, canonical, null, root, affixes, KeyTooLong);
        }

        return new DesignationParse(ParseStatus.Parsed, baseCode, true, null, null, canonical, key, root, affixes, null);
    }

    private static DesignationParse Belt(string designation, Guid? root, AffixTable table, EquivalenceDictionary dictionary)
    {
        // Whole words only: "SPC 5300 Lw" keeps Lw as its length type even though L alone is an option.
        var words = Words(designation);
        var options = new List<ParsedAffix>();
        while (words.Count > 1 && table.Find(AffixTable.Upper(designation[words[^1].Start..words[^1].End]), AffixPosition.Suffix) is { } entry)
        {
            options.Insert(0, new ParsedAffix(AffixTable.Upper(designation[words[^1].Start..words[^1].End]), AffixPosition.Suffix, entry));
            words.RemoveAt(words.Count - 1);
        }

        var beltCode = designation[words[0].Start..words[^1].End];
        return BeltCodeParser.Parse(beltCode, dictionary.BeltProfiles) switch
        {
            ParsedBeltCode belt when EquivalenceKeyBuilder.Build(belt.CanonicalCode, options.SelectMany(o => o.Entry!.KeyClasses)) is var key =>
                key.Length > EquivalenceRules.KeyLength
                    ? new DesignationParse(ParseStatus.Ambiguous, belt.CanonicalCode, true, beltCode, belt, belt.CanonicalCode, null, root, options, KeyTooLong)
                    : new DesignationParse(ParseStatus.Parsed, belt.CanonicalCode, true, beltCode, belt, belt.CanonicalCode, key, root, options, null),
            UnrecognizedBeltCode failure => Fail(root, options, failure.Reason),
            InchDesignation => Fail(root, options, "İnç yazımı (ör. B53) ana kod olarak okunmaz; uzunluğu mm ile yazın."),
            _ => Fail(root, options, "Bu bir ölçü sorgusu, kayış kodu değil."),
        };
    }

    private static DesignationParse Fail(Guid? root, IReadOnlyList<ParsedAffix> affixes, string reason) =>
        new(ParseStatus.Ambiguous, null, false, null, null, null, null, root, affixes, reason);

    /// <summary>
    /// The position in <paramref name="text"/> where the base code's digits start, after the prefixes and series in
    /// front of them (added to <paramref name="affixes"/>); −1 when the text has no digits. Of the ways to read the head,
    /// one made only of dictionary tokens wins, the one that reads the most text, then the one with the fewest tokens.
    /// </summary>
    private static int BaseStart(Text text, AffixTable table, List<ParsedAffix> affixes, out string series)
    {
        series = string.Empty;
        var code = text.Code;
        // A digit run starts after a letter or a separator: in "E2.6204" the base code starts after the dot.
        var starts = Enumerable.Range(0, code.Length)
            .Where(i => char.IsAsciiDigit(code[i]) && (i == 0 || !char.IsAsciiDigit(code[i - 1]) || text.Boundaries.Contains(i)))
            .ToList();
        if (starts.Count == 0)
        {
            return -1;
        }

        List<ParsedAffix>? bestHead = null;
        var bestStart = -1;
        foreach (var start in starts)
        {
            if (KnownHead(code, start, table) is { } head
                && (bestHead is null || start > bestStart || (start == bestStart && head.Count < bestHead.Count)))
            {
                (bestHead, bestStart) = (head, start);
            }
        }

        if (bestHead is null)
        {
            // Nothing the dictionary knows reaches the digits: the letters in front are one unknown prefix.
            bestStart = starts[0];
            bestHead = [new ParsedAffix(code[..bestStart], AffixPosition.Prefix, null)];
        }

        affixes.AddRange(bestHead);
        if (bestHead is [.., { Position: AffixPosition.Series, Entry: not null } last])
        {
            series = last.Token;
        }

        return bestStart;
    }

    /// <summary>
    /// The text before <paramref name="start"/> read as prefixes and at most one series right before the digits, using
    /// dictionary tokens only; null when it cannot be read so. Of several readings, the fewest tokens, then a series.
    /// </summary>
    private static List<ParsedAffix>? KnownHead(string code, int start, AffixTable table)
    {
        if (start == 0)
        {
            return [];
        }

        List<ParsedAffix>? best = null;
        Search(0, []);
        return best;

        void Search(int at, List<ParsedAffix> path)
        {
            foreach (var match in table.MatchesAt(code, at, start, Heads))
            {
                var position = match.Entry.Position;
                var next = at + match.Length;
                if (position == AffixPosition.Series && next != start)
                {
                    continue;
                }

                var token = new ParsedAffix(code.Substring(at, match.Length), position, match.Entry);
                if (next == start)
                {
                    List<ParsedAffix> head = [.. path, token];
                    if (best is null || head.Count < best.Count || (head.Count == best.Count && position == AffixPosition.Series))
                    {
                        best = head;
                    }
                }
                else
                {
                    Search(next, [.. path, token]);
                }
            }
        }
    }

    /// <summary>Where the base code's digits end: a slash joins a second digit run, a long run is cut to four or five.</summary>
    private static int BaseEnd(Text text, int start)
    {
        var code = text.Code;
        var end = DigitsEnd(text, start);
        if (end < code.Length && code[end] == '/')
        {
            return DigitsEnd(text, end + 1);
        }

        return start + BaseCodeReader.BaseLength(code[start..end]);
    }

    /// <summary>The end of the digit run at <paramref name="start"/>; a separator ends it (<c>6220 2RS</c>).</summary>
    private static int DigitsEnd(Text text, int start)
    {
        var end = start;
        while (end < text.Code.Length && char.IsAsciiDigit(text.Code[end]) && (end == start || !text.Boundaries.Contains(end)))
        {
            end++;
        }

        return end;
    }

    /// <summary>The text from <paramref name="from"/> on, split at the separators and each part into suffixes.</summary>
    private static List<ParsedAffix> Suffixes(Text text, int from, AffixTable table, out string? ambiguousPart)
    {
        ambiguousPart = null;
        var result = new List<ParsedAffix>();
        var cuts = text.Boundaries.Where(b => b > from && b < text.Code.Length).Order().Append(text.Code.Length);
        var at = from;
        foreach (var cut in cuts)
        {
            if (cut <= at)
            {
                continue;
            }

            var part = text.Code[at..cut].Replace("/", string.Empty, StringComparison.Ordinal);
            var split = AffixSegmenter.Segment(part, table);
            if (split.Ambiguous)
            {
                ambiguousPart ??= part;
            }

            result.AddRange(split.Tokens.Select(t => new ParsedAffix(t.Text, AffixPosition.Suffix, t.Entry)));
            at = cut;
        }

        return result;
    }

    /// <summary>The card's brand name written in front of the code (<c>ORS 211</c>) is not part of it.</summary>
    private static Text WithoutBrand(Text text, Guid? brandId, EquivalenceDictionary dictionary)
    {
        if (brandId is not { } id || !dictionary.BrandNames.TryGetValue(id, out var name))
        {
            return text;
        }

        var brand = CodeNormalizer.Normalize(name);
        var length = brand.Length;
        if (length == 0 || length >= text.Code.Length || !text.Code.StartsWith(brand, StringComparison.Ordinal)
            || !(text.Boundaries.Contains(length) || char.IsAsciiDigit(text.Code[length])))
        {
            return text;
        }

        return new Text(text.Code[length..], [.. text.Boundaries.Where(b => b > length).Select(b => b - length)]);
    }

    /// <summary>
    /// The code as upper-case letters and digits, and the positions where a separator stood. A slash between two digit
    /// runs stays when it joins a base code (<c>62/22</c>: at most three digits before it, or at least two after it).
    /// </summary>
    private static Text Compact(string designation)
    {
        var code = new StringBuilder(designation.Length);
        var boundaries = new HashSet<int>();
        for (var i = 0; i < designation.Length; i++)
        {
            var c = CodeNormalizer.Upper(designation[i]);
            if (char.IsAsciiLetterUpper(c) || char.IsAsciiDigit(c) || char.IsLetter(c))
            {
                code.Append(c);
            }
            else if (c == '/' && JoinsDigits(designation, i, code))
            {
                code.Append('/');
            }
            else if (code.Length > 0)
            {
                boundaries.Add(code.Length);
            }
        }

        return new Text(code.ToString(), boundaries);
    }

    private static bool JoinsDigits(string designation, int at, StringBuilder before)
    {
        var digitsBefore = 0;
        while (digitsBefore < before.Length && char.IsAsciiDigit(before[before.Length - 1 - digitsBefore]))
        {
            digitsBefore++;
        }

        var next = at + 1;
        while (next < designation.Length && char.IsWhiteSpace(designation[next]))
        {
            next++;
        }

        var digitsAfter = 0;
        while (next + digitsAfter < designation.Length && char.IsAsciiDigit(designation[next + digitsAfter]))
        {
            digitsAfter++;
        }

        return digitsBefore > 0 && digitsAfter > 0 && (digitsBefore <= 3 || digitsAfter >= 2);
    }

    private static List<(int Start, int End)> Words(string text)
    {
        var words = new List<(int Start, int End)>();
        var start = -1;
        for (var i = 0; i <= text.Length; i++)
        {
            var inWord = i < text.Length && !char.IsWhiteSpace(text[i]);
            if (inWord && start < 0)
            {
                start = i;
            }
            else if (!inWord && start >= 0)
            {
                words.Add((start, i));
                start = -1;
            }
        }

        return words;
    }

    private sealed record Text(string Code, HashSet<int> Boundaries);
}
