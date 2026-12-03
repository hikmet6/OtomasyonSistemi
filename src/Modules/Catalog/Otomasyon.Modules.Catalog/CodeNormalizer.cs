using System.Text;

namespace Otomasyon.Modules.Catalog;

/// <summary>
/// Turns a product code into the form the catalog compares and searches by: upper case that does not depend
/// on the culture, with blanks, hyphens and dots removed. A slash between two digits (<c>62/22</c>, an inch
/// fraction like <c>3/8</c>) and the inch mark (<c>"</c>) are part of the code and stay; any other slash is
/// dropped like the blanks around it (<c>6004-ZZ/C3</c> reads as <c>6004ZZC3</c>).
/// </summary>
internal static class CodeNormalizer
{
    public static string Normalize(string? code)
    {
        if (string.IsNullOrEmpty(code))
        {
            return string.Empty;
        }

        // Blanks, hyphens and dots go first, so "62 / 22" and "1-1/4" are judged by their digits alone.
        var kept = new StringBuilder(code.Length);
        foreach (var c in code)
        {
            if (!char.IsWhiteSpace(c) && c is not ('-' or '.'))
            {
                kept.Append(Upper(c));
            }
        }

        var text = kept.ToString();
        var result = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '/' && !(i > 0 && i < text.Length - 1 && char.IsAsciiDigit(text[i - 1]) && char.IsAsciiDigit(text[i + 1])))
            {
                continue;
            }

            result.Append(text[i]);
        }

        return result.ToString();
    }

    /// <summary>The invariant culture keeps an i an I; the Turkish dotted İ and dotless ı are the plain capital I too.</summary>
    internal static char Upper(char c) => c is 'İ' or 'ı' ? 'I' : char.ToUpperInvariant(c);
}
