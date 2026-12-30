using System.Globalization;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// How a typed number is read, in every <see cref="NumberBox"/> (T2-06, P-16): the comma is the decimal separator, and so is a
/// dot that cannot separate thousands. "1.500" is fifteen hundred and "1.5" is one and a half; .NET's own Turkish reading drops
/// the dot and makes it 15.
/// </summary>
public static class TypedNumber
{
    /// <summary>What a box says of a text it cannot read.</summary>
    public const string NotANumberMessage = "Sayı anlaşılmadı; ondalık için virgül yazın (ör. 1,5).";

    /// <summary>The same of a box that takes whole numbers only.</summary>
    public const string NotAWholeNumberMessage = "Sayı anlaşılmadı; tam sayı yazın (ör. 30).";

    /// <summary>
    /// Reads a typed number; false for a text that is none. Dots separate thousands only where a figure is written that way: one
    /// to three digits that do not begin with a zero, then groups of exactly three (<c>1.234.567,5</c>). The sign of the lira
    /// before or after it is read away; that of another currency is not, because the currency is chosen beside the box.
    /// </summary>
    /// <param name="text">What was typed.</param>
    /// <param name="value">The number it says.</param>
    /// <param name="dotIsDecimal">For a rate or a size, which nobody writes in groups of thousands: a single dot is the decimal separator.</param>
    public static bool TryRead(string text, out decimal value, bool dotIsDecimal = false)
    {
        value = 0;
        text = WithoutLira(text.Trim());
        var comma = text.IndexOf(',');
        var whole = comma < 0 ? text : text[..comma];
        var unsigned = whole.TrimStart('-', '+');

        // While "1.500" is being typed it ends with the dot.
        if (comma < 0 && unsigned.EndsWith('.'))
        {
            unsigned = unsigned[..^1];
            whole = whole[..^1];
        }

        if (IsGrouped(unsigned) && !(dotIsDecimal && comma < 0 && unsigned.Count(c => c == '.') == 1))
        {
            text = whole.Replace(".", string.Empty, StringComparison.Ordinal) + (comma < 0 ? string.Empty : text[comma..]);
        }
        else if (comma < 0)
        {
            text = whole.Replace('.', ',');
        }

        return decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, OperationTexts.Turkish, out value);
    }

    private static string WithoutLira(string text) =>
        text.StartsWith('₺') ? text[1..].TrimStart()
        : text.EndsWith('₺') ? text[..^1].TrimEnd()
        : text.EndsWith("TL", StringComparison.OrdinalIgnoreCase) ? text[..^2].TrimEnd()
        : text;

    private static bool IsGrouped(string digits)
    {
        var groups = digits.Split('.');
        return groups.Length > 1 && groups[0].Length is >= 1 and <= 3 && groups[0][0] != '0' && groups.Skip(1).All(g => g.Length == 3)
            && groups.All(g => g.All(char.IsAsciiDigit));
    }
}
