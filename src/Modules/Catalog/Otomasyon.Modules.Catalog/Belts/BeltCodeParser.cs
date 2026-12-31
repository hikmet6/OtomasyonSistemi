using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Catalog.Belts;

/// <summary>
/// Reads a belt text as written, before <see cref="CodeNormalizer"/> (which would drop the blanks, hyphens and dots
/// that separate <c>1200-8M-30</c>). Pure: it never touches the database, the profile table comes in as a list.
/// <list type="bullet">
/// <item>V belts: profile, length, optional length type (<c>SPC 5300 Lw</c>, <c>SPC5300</c>, <c>B 1350 Li</c>; Ld and Lp read as Lw).
/// Without a type the profile default is used; another type is converted with the profile's offsets.</item>
/// <item>Poly-V: rib count, profile, length (<c>6PK1200</c>).</item>
/// <item>Timing: length, profile, width (<c>1200-8M-30</c>), or profile first when separated (<c>8M-1200-30</c>); an <c>HTD</c> prefix is ignored.</item>
/// <item>Width × length (<c>17x1350</c>, <c>17*1350</c>, <c>17×1350</c>, <c>16,3x1350</c>) is a size query, not a code.</item>
/// <item>A classic profile with a number under 250 and no type (<c>B53</c>) is an inch designation; a narrow one is out of range.</item>
/// </list>
/// Profiles are tried longest code first, so <c>BX</c> wins over <c>B</c> and <c>XPB</c> over <c>PB</c>.
/// </summary>
internal static partial class BeltCodeParser
{
    public const int MinVLength = 250;
    public const int MinOtherLength = 50;
    public const int MaxLength = 30_000;
    public const int MaxRibs = 100;
    public const int MaxWidth = 1_000;

    /// <summary>The longest digit run read as a number; anything longer is out of every range anyway.</summary>
    private const int MaxDigits = 6;

    private const string Examples = "Örnek yazımlar: SPC 5300 Lw, B 1350 Li, 6PK1200, 1200-8M-30.";

    [GeneratedRegex(@"^\s*(\d{1,4}(?:[.,]\d{1,2})?)\s*[xX*×]\s*(\d{1,7})\s*$", RegexOptions.CultureInvariant)]
    private static partial Regex SizePattern();

    [GeneratedRegex(@"^(\d*)([A-Z]*)$", RegexOptions.CultureInvariant)]
    private static partial Regex LengthAndType();

    public static BeltParseResult Parse(string? text, IReadOnlyList<BeltProfileInfo> profiles)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return Fail("Kayış kodu boş.");
        }

        if (SizePattern().Match(text) is { Success: true } size)
        {
            return SizeQuery(size.Groups[1].Value, size.Groups[2].Value);
        }

        if (Tokens(text) is not { } tokens)
        {
            return Fail("Kayış kodunda tanınmayan karakter var; yalnızca harf, rakam, boşluk ve tire kullanın.");
        }

        var compact = string.Concat(tokens);
        var boundaries = new HashSet<int>();
        for (int i = 0, at = 0; i < tokens.Count - 1; i++)
        {
            at += tokens[i].Length;
            boundaries.Add(at);
        }

        var input = new Input(text.Trim(), compact, boundaries);
        UnrecognizedBeltCode? firstFailure = null;
        foreach (var profile in profiles.Where(p => p.CanonicalCode.Length > 0)
            .OrderByDescending(p => p.CanonicalCode.Length).ThenBy(p => p.CanonicalCode, StringComparer.Ordinal))
        {
            for (var at = compact.IndexOf(profile.CanonicalCode, StringComparison.Ordinal);
                at >= 0;
                at = compact.IndexOf(profile.CanonicalCode, at + 1, StringComparison.Ordinal))
            {
                var result = profile.Kind switch
                {
                    BeltKind.Timing => Timing(profile, at, input),
                    BeltKind.PolyV => PolyV(profile, at, input),
                    _ => VBelt(profile, at, input),
                };

                switch (result)
                {
                    case UnrecognizedBeltCode failure:
                        firstFailure ??= failure;
                        break;
                    case not null:
                        return result;
                }
            }
        }

        return firstFailure ?? Fail($"Kayış profili tanınmadı. {Examples}");
    }

    /// <summary>The text as upper-case tokens between separators, without HTD prefixes; null when it holds a character that is no letter, digit or separator.</summary>
    private static List<string>? Tokens(string text)
    {
        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || c is '-' or '.' or '/' or '_')
            {
                Flush();
                continue;
            }

            var upper = CodeNormalizer.Upper(c);
            if (!char.IsAsciiLetterUpper(upper) && !char.IsAsciiDigit(upper))
            {
                return null;
            }

            current.Append(upper);
        }

        Flush();
        return tokens;

        void Flush()
        {
            var token = current.ToString();
            current.Clear();

            // HTD names the tooth form of the M profiles; 1200-HTD8M-30 is 1200-8M-30.
            if (token.StartsWith("HTD", StringComparison.Ordinal) && (token.Length == 3 || char.IsAsciiDigit(token[3])))
            {
                token = token[3..];
            }

            if (token.Length > 0)
            {
                tokens.Add(token);
            }
        }
    }

    private static BeltParseResult SizeQuery(string widthText, string lengthText)
    {
        var width = decimal.Parse(widthText.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture);
        if (width <= 0)
        {
            return Fail("Ölçü sorgusunda üst genişlik sıfırdan büyük olmalı.");
        }

        return Number(lengthText) is { } length && length is >= MinVLength and <= MaxLength
            ? new BeltSizeQuery(width, length)
            : Fail($"Ölçü sorgusunda uzunluk {MinVLength}–{MaxLength} mm arasında olmalı.");
    }

    private static BeltParseResult? VBelt(BeltProfileInfo profile, int at, Input input)
    {
        if (at != 0)
        {
            return null;
        }

        var end = profile.CanonicalCode.Length;
        var match = LengthAndType().Match(input.Compact[end..]);
        if (!match.Success)
        {
            return null;
        }

        var digits = match.Groups[1].Value;
        var typeText = match.Groups[2].Value;
        if (!input.SeparatedOnlyAt(end, end + digits.Length))
        {
            return null;
        }

        if (digits.Length == 0)
        {
            return Fail($"Kayış uzunluğu eksik (ör. {profile.Code} 1350).");
        }

        BeltLengthType? written = null;
        if (typeText.Length > 0)
        {
            written = LengthType(typeText);
            if (written is null)
            {
                return Fail($"Bilinmeyen uzunluk tipi \"{typeText}\"; Li, Lw (Ld) ya da La yazın.");
            }
        }

        var length = Number(digits);
        if (written is null && length < MinVLength && profile.Kind == BeltKind.Classic)
        {
            return new InchDesignation(profile, input.Text);
        }

        if (length is not (>= MinVLength and <= MaxLength))
        {
            return Fail($"Kayış uzunluğu {MinVLength}–{MaxLength} mm arasında olmalı.");
        }

        var type = written ?? profile.DefaultLengthType;
        int reference;
        if (profile.DefaultLengthType is null)
        {
            if (written is not null)
            {
                return Fail($"{profile.Code} profilinin varsayılan uzunluk tipi yok; uzunluk tipi yazmayın.");
            }

            reference = length.Value;
        }
        else if (BeltLength.ToReference(length.Value, type!.Value, profile) is { } converted)
        {
            reference = converted;
        }
        else
        {
            return Fail($"{profile.Code} profili için Li↔Lw↔La farkı girilmemiş; {type} uzunluğu {profile.DefaultLengthType} tipine çevrilemiyor.");
        }

        return new ParsedBeltCode(
            profile, length.Value, type, written is not null, reference, null, null, BeltCodeFormatter.Format(profile, reference));
    }

    private static BeltParseResult? PolyV(BeltProfileInfo profile, int at, Input input)
    {
        var end = at + profile.CanonicalCode.Length;
        var ribsText = input.Compact[..at];
        var lengthText = input.Compact[end..];
        if (!AllDigits(ribsText) || !AllDigits(lengthText) || !input.SeparatedOnlyAt(at, end))
        {
            return null;
        }

        if (ribsText.Length == 0)
        {
            return Fail($"Poly-V kayışta kanal sayısı eksik (ör. 6{profile.Code}1200).");
        }

        if (lengthText.Length == 0)
        {
            return Fail($"Kayış uzunluğu eksik (ör. 6{profile.Code}1200).");
        }

        if (Number(ribsText) is not { } ribs || ribs is < 1 or > MaxRibs)
        {
            return Fail($"Kanal sayısı 1–{MaxRibs} arasında olmalı.");
        }

        if (Number(lengthText) is not { } length || length is < MinOtherLength or > MaxLength)
        {
            return Fail($"Kayış uzunluğu {MinOtherLength}–{MaxLength} mm arasında olmalı.");
        }

        return new ParsedBeltCode(profile, length, null, false, length, ribs, null, BeltCodeFormatter.Format(profile, length, ribCount: ribs));
    }

    private static BeltParseResult? Timing(BeltProfileInfo profile, int at, Input input)
    {
        var end = at + profile.CanonicalCode.Length;
        var before = input.Compact[..at];
        var after = input.Compact[end..];
        if (!AllDigits(before) || !AllDigits(after))
        {
            return null;
        }

        string lengthText;
        string widthText;
        if (before.Length > 0)
        {
            // Length, profile, width: 1200-8M-30.
            if (!input.SeparatedOnlyAt(at, end))
            {
                return null;
            }

            (lengthText, widthText) = (before, after);
        }
        else
        {
            // Profile, length, width: 8M-1200-30; the separator between the two numbers is what tells them apart.
            var split = input.Boundaries.Where(b => b > end).ToList();
            if (split.Count > 1 || !input.SeparatedOnlyAt([end, .. split]))
            {
                return null;
            }

            if (after.Length == 0)
            {
                return Fail($"Kayış uzunluğu eksik (ör. 1200-{profile.Code}-30).");
            }

            if (split.Count == 0)
            {
                return Fail($"Triger kayışta genişlik eksik (ör. 1200-{profile.Code}-30).");
            }

            (lengthText, widthText) = (input.Compact[end..split[0]], input.Compact[split[0]..]);
        }

        if (widthText.Length == 0)
        {
            return Fail($"Triger kayışta genişlik eksik (ör. 1200-{profile.Code}-30).");
        }

        if (Number(lengthText) is not { } length || length is < MinOtherLength or > MaxLength)
        {
            return Fail($"Kayış uzunluğu {MinOtherLength}–{MaxLength} mm arasında olmalı.");
        }

        if (Number(widthText) is not { } width || width is < 1 or > MaxWidth)
        {
            return Fail($"Triger kayış genişliği 1–{MaxWidth} mm arasında olmalı.");
        }

        return new ParsedBeltCode(profile, length, null, false, length, null, width, BeltCodeFormatter.Format(profile, length, widthMm: width));
    }

    private static BeltLengthType? LengthType(string text) => text switch
    {
        "LI" => BeltLengthType.Li,
        "LW" or "LD" or "LP" => BeltLengthType.Lw,
        "LA" => BeltLengthType.La,
        _ => null,
    };

    private static bool AllDigits(string text) => text.All(char.IsAsciiDigit);

    /// <summary>The number the digits spell, or null when there are too many digits for any range.</summary>
    private static int? Number(string digits) =>
        digits.Length is > 0 and <= MaxDigits ? int.Parse(digits, NumberStyles.None, CultureInfo.InvariantCulture) : null;

    private static UnrecognizedBeltCode Fail(string reason) => new(reason);

    /// <summary>The text as written, its upper-case letters and digits, and the positions in them where a separator stood.</summary>
    private sealed record Input(string Text, string Compact, HashSet<int> Boundaries)
    {
        /// <summary>Whether every separator stands at one of the allowed positions (a separator inside a profile code or number does not fit).</summary>
        public bool SeparatedOnlyAt(params int[] allowed) => Boundaries.All(allowed.Contains);
    }
}
