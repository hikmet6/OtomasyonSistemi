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
    /// <c>I</c>, drops diacritics (Ç→C, Ş→S, Ğ→G, Ü→U, Ö→O, Â→A, é→E …) and format characters (zero-width space, soft
    /// hyphen …) and upper-cases with the invariant culture. Null, and a text made only of marks, fold to an empty text.
    /// A few symbols decompose into more characters (U+1D15E becomes four UTF-16 units), so the key can be longer than
    /// the text: a key stored in a column goes through <see cref="Fold(string?, int)"/>.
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

            if (CharUnicodeInfo.GetUnicodeCategory(c) is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format)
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

        // Recomposing puts back what decomposed into several letters, like Hangul syllables.
        return folded.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>
    /// <see cref="Fold(string?)"/> cut to at most <paramref name="maxLength"/> UTF-16 units, so the key always fits its
    /// column; the cut never splits a surrogate pair and leaves no trailing blank.
    /// </summary>
    public static string Fold(string? text, int maxLength)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maxLength);
        var folded = Fold(text);
        if (folded.Length <= maxLength)
        {
            return folded;
        }

        var length = maxLength > 0 && char.IsHighSurrogate(folded[maxLength - 1]) ? maxLength - 1 : maxLength;
        return folded[..length].TrimEnd();
    }
}
