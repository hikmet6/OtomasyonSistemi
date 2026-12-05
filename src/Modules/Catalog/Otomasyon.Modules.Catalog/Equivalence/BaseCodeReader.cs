namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Where the digits of a base code end when the code is written together with its affixes (<c>62042RS</c>): four
/// digits, or five for the families whose base codes have five (<c>22210</c>, <c>30206</c>, <c>61806</c>…).
/// </summary>
internal static class BaseCodeReader
{
    /// <summary>
    /// The starts of the five-digit families: the owner's table and the issue's list, with 161 (16100, 16101) and the
    /// self-aligning 112/113 with an extended inner ring (review 07 M2). Written together, a run of these is cut at five
    /// only where that alone leaves readable affixes (<see cref="CutLengths"/>).
    /// </summary>
    public static readonly IReadOnlySet<string> FiveDigitFamilies = new HashSet<string>(StringComparer.Ordinal)
    {
        "21", "22", "23", "24", "29", "30", "31", "32", "33", "51", "52", "53", "54", "81", "89",
        "618", "619", "160", "161", "622", "623", "630", "718", "719", "112", "113",
    };

    /// <summary>
    /// The families whose five-digit codes end in a small bore number. Written together, <c>63082RS</c> is 6308 with
    /// 2RS, not 63082 with RS: the five-digit reading counts only when the last two digits stay within the limit.
    /// </summary>
    private static readonly IReadOnlyDictionary<string, int> BoreLimits = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["622"] = 12, ["623"] = 12, ["630"] = 12, ["160"] = 40,
    };

    /// <summary>How many digits of a digit run written together belong to the base code.</summary>
    public static int BaseLength(string digits)
    {
        if (digits.Length <= 4)
        {
            return digits.Length;
        }

        if (FiveDigitFamilies.Contains(digits[..3]))
        {
            return BoreLimits.TryGetValue(digits[..3], out var limit) && int.Parse(digits[3..5], System.Globalization.CultureInfo.InvariantCulture) > limit ? 4 : 5;
        }

        return FiveDigitFamilies.Contains(digits[..2]) ? 5 : 4;
    }
    /// <summary>
    /// The miniature base codes of three digits (604–609, 623–629, 633–639, 681–689, 691–699): only these are offered
    /// as a three-digit cut of a longer run written together (<c>6082RS</c>), so <c>6202RS</c> stays 6202 with RS.
    /// </summary>
    private static bool IsThreeDigitBase(string digits) =>
        int.Parse(digits, System.Globalization.CultureInfo.InvariantCulture) is (>= 604 and <= 609) or (>= 623 and <= 629) or (>= 633 and <= 639)
            or (>= 681 and <= 689) or (>= 691 and <= 699);

    /// <summary>
    /// The lengths a digit run written together with letters could also end at (review 07 I2): a miniature's three, four,
    /// and five where a five-digit family allows it. The parser takes one only when it alone leaves readable affixes.
    /// </summary>
    public static IEnumerable<int> CutLengths(string digits)
    {
        if (digits.Length > 3 && IsThreeDigitBase(digits[..3]))
        {
            yield return 3;
        }

        if (digits.Length >= 4)
        {
            yield return 4;
        }

        if (digits.Length >= 5 && BaseLength(digits[..5]) == 5)
        {
            yield return 5;
        }
    }
}
