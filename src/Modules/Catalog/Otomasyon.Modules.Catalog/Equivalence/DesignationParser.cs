using System.Text;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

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
    string? Reason,
    IReadOnlyList<DesignationReading>? Readings = null);

/// <summary>
/// One reading of a code whose base code can be cut in more than one place (<c>6082RS</c>: <c>608 · 2RS</c> and
/// <c>6082 · RS</c>). <see cref="Label"/> is the base code and the suffix tokens; <see cref="Affixes"/> are the suffixes of
/// this cut; <see cref="Key"/> is set when <see cref="Status"/> is <see cref="ParseStatus.Parsed"/>.
/// </summary>
internal sealed record DesignationReading(
    string Label,
    string BaseCode,
    string? CanonicalBase,
    string? Key,
    IReadOnlyList<ParsedAffix> Affixes,
    ParseStatus Status);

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

    public static DesignationParse Parse(string? designation, Guid categoryId, Guid? brandId, EquivalenceDictionary dictionary) =>
        Read(designation, categoryId, brandId, dictionary, withReadings: false);

    /// <summary>
    /// As <see cref="Parse"/>, and when the base code can be cut in more than one place with clean affixes either way
    /// (the parse is then Belirsiz) every such cut as a <see cref="DesignationReading"/>, the shortest base code first
    /// (owner ruling 2026-12-06: the search shows both readings). <see cref="DesignationParse.Readings"/> is null otherwise.
    /// </summary>
    public static DesignationParse ParseReadings(
        string? designation, Guid categoryId, Guid? brandId, EquivalenceDictionary dictionary) =>
        Read(designation, categoryId, brandId, dictionary, withReadings: true);

    private static DesignationParse Read(
        string? designation, Guid categoryId, Guid? brandId, EquivalenceDictionary dictionary, bool withReadings)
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
            : Standard(designation, categoryId, brandId, root, table, dictionary, withReadings);
    }

    private static DesignationParse Standard(
        string designation, Guid categoryId, Guid? brandId, Guid? root, AffixTable table, EquivalenceDictionary dictionary,
        bool withReadings)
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
        var ends = BaseEnds(text, start);
        var end = ends[0];
        if (ends.Count > 1)
        {
            // Written together, the digits could end in more than one place (6082RS: 608 + 2RS or 6082 + RS). Of the cuts
            // that leave affixes the dictionary reads, the one needing the fewest is taken (6812ZZ: 6812 + ZZ, not
            // 681 + 2Z + Z); a tie is Belirsiz (review 07 I2, fix-round N2).
            var readable = ends.Select(e => (End: e, Tokens: CleanTokens(text, e, table))).Where(c => c.Tokens is not null).ToList();
            var fewest = readable.Count == 0 ? 0 : readable.Min(c => c.Tokens!.Value);
            var clean = readable.Where(c => c.Tokens == fewest).Select(c => c.End).ToList();
            if (clean.Count > 1)
            {
                var options = clean.Select(e => $"{series}{text.Code[start..e]} + {text.Code[e..FirstBoundary(text, e)]}");
                // The first reading is kept but not derivable: the card stays Belirsiz even with a chosen base code, and no
                // base code is opened (fix-round N3).
                return new DesignationParse(
                    ParseStatus.Ambiguous, series + text.Code[start..clean[0]], false, null, null, null, null, root, affixes,
                    $"Ana kod birden çok biçimde okunabiliyor ({string.Join(" ya da ", options)}); ana kodu ekten ayraçla ayırın (ör. 608 2RS).",
                    withReadings ? [.. clean.Order().Select(e => Reading(text, series, start, e, affixes, categoryId, table, dictionary))] : null);
            }

            end = clean.Count == 1 ? clean[0] : end;
        }

        var baseCode = series + text.Code[start..end];
        var suffixes = Suffixes(text, end, table, out var ambiguousAt);
        affixes.AddRange(suffixes);

        var unknown = affixes.Where(a => a.Entry is null).Select(a => a.Token).ToList();
        string? reason = null;
        if (ambiguousAt is { } part)
        {
            reason = $"\"{part}\" eki birden çok biçimde ayrılabiliyor; sözlükte bu yazımı tek ek olarak tanımlayın.";
        }
        else if (unknown.Count > 0)
        {
            reason = $"Ek kod sözlüğünde olmayan ek: {string.Join(", ", unknown)}.";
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

    /// <summary>The code read with its base code ending at <paramref name="end"/>, after the head already read.</summary>
    private static DesignationReading Reading(
        Text text, string series, int start, int end, IReadOnlyList<ParsedAffix> head, Guid categoryId, AffixTable table,
        EquivalenceDictionary dictionary)
    {
        var baseCode = series + text.Code[start..end];
        var suffixes = Suffixes(text, end, table, out var ambiguousAt);
        var label = suffixes.Count == 0 ? baseCode : $"{baseCode} · {string.Join(' ', suffixes.Select(s => s.Token))}";
        var canonical = BaseCodeResolver.Resolve(baseCode, dictionary.Chain(categoryId), dictionary);
        var all = head.Concat(suffixes).ToList();
        if (ambiguousAt is not null || all.Any(a => a.Entry is null))
        {
            return new DesignationReading(label, baseCode, canonical, null, suffixes, ParseStatus.Ambiguous);
        }

        var key = EquivalenceKeyBuilder.Build(canonical, all.SelectMany(a => a.Entry!.KeyClasses));
        return key.Length > EquivalenceRules.KeyLength
            ? new DesignationReading(label, baseCode, canonical, null, suffixes, ParseStatus.Ambiguous)
            : new DesignationReading(label, baseCode, canonical, key, suffixes, ParseStatus.Parsed);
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
    /// The best reading from each position on is worked out once, from the digits back (as <see cref="AffixSegmenter"/>
    /// does): trying every cut made a run like <c>SSSS…</c> (S and SS both prefixes) grow as Fibonacci (review 08 I1).
    /// </summary>
    private static List<ParsedAffix>? KnownHead(string code, int start, AffixTable table)
    {
        if (start == 0)
        {
            return [];
        }

        // best[i]: the best reading of code[i..start] as a list built from its end, null when there is none.
        var best = new Node?[start + 1];
        best[start] = Node.End;
        for (var at = start - 1; at >= 0; at--)
        {
            foreach (var match in table.MatchesAt(code, at, start, Heads))
            {
                var position = match.Entry.Position;
                var next = at + match.Length;
                if ((position == AffixPosition.Series && next != start) || best[next] is not { } rest)
                {
                    continue;
                }

                // Of equal counts, a later reading that ends in a series replaces an earlier one, even one that ends in a series
                // too: the search that tried every cut kept the last such reading it found (review 08 fix round R6).
                var candidate = new Node(new ParsedAffix(code.Substring(at, match.Length), position, match.Entry), rest);
                if (best[at] is not { } current || candidate.Count < current.Count
                    || (candidate.Count == current.Count && candidate.EndsInSeries))
                {
                    best[at] = candidate;
                }
            }
        }

        return best[0]?.ToList();
    }

    /// <summary>A reading of a head from some position to the digits: a token and the reading after it.</summary>
    private sealed class Node
    {
        public static readonly Node End = new(null, null);

        public Node(ParsedAffix? token, Node? rest)
        {
            Token = token;
            Rest = rest;
            Count = rest is null ? 0 : rest.Count + 1;
            EndsInSeries = rest is null ? false : rest.Rest is null ? token!.Position == AffixPosition.Series : rest.EndsInSeries;
        }

        public ParsedAffix? Token { get; }

        public Node? Rest { get; }

        public int Count { get; }

        /// <summary>Whether the token right before the digits is a series.</summary>
        public bool EndsInSeries { get; }

        public List<ParsedAffix> ToList()
        {
            var list = new List<ParsedAffix>(Count);
            for (var node = this; node.Token is not null; node = node.Rest!)
            {
                list.Add(node.Token);
            }

            return list;
        }
    }

    /// <summary>
    /// Where the base code's digits may end, the usual reading first: a slash joins a second digit run, a long run is cut
    /// to four or five (<see cref="BaseCodeReader"/>). When letters follow the digits with no separator, the other cuts a
    /// base code can have are offered too: three to five digits, and two or three after a slash.
    /// </summary>
    private static List<int> BaseEnds(Text text, int start)
    {
        var code = text.Code;
        var end = DigitsEnd(text, start);
        if (end < code.Length && code[end] == '/')
        {
            var second = end + 1;
            var secondEnd = DigitsEnd(text, second);
            List<int> slashed = [secondEnd];
            if (WrittenTogether(text, secondEnd))
            {
                slashed.AddRange(new[] { 2, 3 }.Select(n => second + n).Where(e => e < secondEnd));
            }

            return slashed;
        }

        List<int> ends = [start + BaseCodeReader.BaseLength(code[start..end])];
        if (WrittenTogether(text, end))
        {
            ends.AddRange(BaseCodeReader.CutLengths(code[start..end]).Select(n => start + n).Where(e => !ends.Contains(e)));
        }

        return ends;
    }

    /// <summary>Whether a letter follows <paramref name="at"/> with no separator between.</summary>
    private static bool WrittenTogether(Text text, int at) =>
        at < text.Code.Length && !text.Boundaries.Contains(at) && char.IsAsciiLetter(text.Code[at]);

    /// <summary>
    /// How many dictionary affixes the part that follows a cut (up to the next separator) reads into, or null when it
    /// does not read into dictionary affixes only.
    /// </summary>
    private static int? CleanTokens(Text text, int end, AffixTable table)
    {
        var part = text.Code[end..FirstBoundary(text, end)].Replace("/", string.Empty, StringComparison.Ordinal);
        if (part.Length == 0)
        {
            return 0;
        }

        var split = AffixSegmenter.Segment(part, table);
        return !split.Ambiguous && split.Tokens.All(t => t.Entry is not null) ? split.Tokens.Count : null;
    }

    private static int FirstBoundary(Text text, int from) =>
        text.Boundaries.Where(b => b > from && b < text.Code.Length).DefaultIfEmpty(text.Code.Length).Min();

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
                // The whole part goes to the Tanımsız Ekler queue: defining it as one affix settles it (review 07 I1).
                ambiguousPart ??= part;
                result.Add(new ParsedAffix(part, AffixPosition.Suffix, null));
            }
            else
            {
                result.AddRange(split.Tokens.Select(t => new ParsedAffix(t.Text, AffixPosition.Suffix, t.Entry)));
            }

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
