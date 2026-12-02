using System.Globalization;
using System.Text;

namespace Otomasyon.SharedKernel;

/// <summary>
/// Turns a name or title into its search key: the form that name searches and name uniqueness compare, so
/// "istanbul" finds "İSTANBUL RULMAN" and "timken" typed on a Turkish keyboard (dotted i) still finds "TIMKEN".
/// The database collation is left alone: a Turkish collation would miss the second case, a Latin one the first.
/// </summary>
public static class SearchText
{
    /// <summary>
    /// Trims and collapses whitespace to single blanks, makes every i (<c>i</c>, <c>İ</c>, <c>ı</c>, <c>I</c>) a plain
    /// <c>I</c>, drops diacritics (Ç→C, Ş→S, Ğ→G, Ü→U, Ö→O, Â→A, é→E …) and upper-cases with the invariant culture.
    /// Null folds to an empty text. The key is never longer than the trimmed text, so it fits a column of the same length.
    /// </summary>
    public static string Fold(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        // Canonical decomposition splits a letter from its marks (Ş = S + cedilla, İ = I + dot above), so the marks can go.
        var decomposed = text.Normalize(NormalizationForm.FormD);
        var folded = new StringBuilder(decomposed.Length);
        var pendingBlank = false;
        foreach (var c in decomposed)
        {
            if (char.IsWhiteSpace(c))
            {
                pendingBlank = folded.Length > 0;
                continue;
            }

            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
            {
                continue;
            }

            if (pendingBlank)
            {
                folded.Append(' ');
                pendingBlank = false;
            }

            // The dotless ı has no decomposition; the invariant culture keeps an i an I (Turkish casing would make it İ).
            folded.Append(c == 'ı' ? 'I' : char.ToUpperInvariant(c));
        }

        // Recomposing puts back what decomposed into several letters (Hangul syllables), so the key never grows.
        return folded.ToString().Normalize(NormalizationForm.FormC);
    }
}
