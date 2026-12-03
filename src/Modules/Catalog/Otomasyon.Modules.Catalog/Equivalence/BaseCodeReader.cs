namespace Otomasyon.Modules.Catalog.Equivalence;

/// <summary>
/// Where the digits of a base code end when the code is written together with its affixes (<c>62042RS</c>): four
/// digits, or five for the families whose base codes have five (<c>22210</c>, <c>30206</c>, <c>61806</c>…).
/// </summary>
internal static class BaseCodeReader
{
    /// <summary>The starts of the five-digit families: the owner's table and the issue's list.</summary>
    public static readonly IReadOnlySet<string> FiveDigitFamilies = new HashSet<string>(StringComparer.Ordinal)
    {
        "21", "22", "23", "24", "29", "30", "31", "32", "33", "51", "52", "53", "54", "81", "89",
        "618", "619", "160", "622", "623", "630", "718", "719",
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
}
