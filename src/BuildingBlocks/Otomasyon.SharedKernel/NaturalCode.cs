using System.Text;

namespace Otomasyon.SharedKernel;

/// <summary>
/// Natural order for codes such as bin codes: <c>AA2</c> before <c>AA10</c>, <c>PALET-2</c> before <c>PALET-10</c>.
/// <see cref="SortKey"/> gives a text whose ordinal order is the natural one, so the database can sort by a stored key;
/// codes with the same key (<c>AB01</c> and <c>AB1</c>) are told apart by the code itself.
/// </summary>
public static class NaturalCode
{
    /// <summary>Orders codes like <see cref="Compare"/>.</summary>
    public static readonly IComparer<string> Comparer = Comparer<string>.Create(Compare);

    /// <summary>
    /// The sort key: every run of ASCII digits is written without its leading zeros behind its two-digit length
    /// (<c>AA2</c> → <c>AA012</c>, <c>AA10</c> → <c>AA0210</c>); everything else is kept, in invariant capitals. Digits
    /// therefore sort before letters, and <c>-</c> and <c>.</c> before both. Runs longer than 99 digits are not expected
    /// (codes are short) and would lose their order.
    /// </summary>
    public static string SortKey(string code)
    {
        ArgumentNullException.ThrowIfNull(code);
        var key = new StringBuilder(code.Length + 8);
        var i = 0;
        while (i < code.Length)
        {
            if (!char.IsAsciiDigit(code[i]))
            {
                key.Append(char.ToUpperInvariant(code[i]));
                i++;
                continue;
            }

            var start = i;
            while (i < code.Length && char.IsAsciiDigit(code[i]))
            {
                i++;
            }

            var digits = code.AsSpan(start, i - start).TrimStart('0');
            key.Append(Math.Min(digits.Length, 99).ToString("00", System.Globalization.CultureInfo.InvariantCulture));
            key.Append(digits);
        }

        return key.ToString();
    }

    /// <summary>The natural order in memory: by <see cref="SortKey"/>, then by the code (both ordinal).</summary>
    public static int Compare(string? x, string? y)
    {
        if (x is null || y is null)
        {
            return x is null ? (y is null ? 0 : -1) : 1;
        }

        var byKey = string.CompareOrdinal(SortKey(x), SortKey(y));
        return byKey != 0 ? byKey : string.CompareOrdinal(x, y);
    }
}
