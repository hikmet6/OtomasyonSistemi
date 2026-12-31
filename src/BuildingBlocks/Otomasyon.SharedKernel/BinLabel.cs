namespace Otomasyon.SharedKernel;

/// <summary>
/// The text a bin label's QR code carries (GLOSSARY: Raf Etiketi): <c>B:&lt;location code&gt;:&lt;bin code&gt;</c>, e.g.
/// <c>B:MAGAZA:AB01</c>. It only writes and reads the shape; whether the codes are valid is the bin rules' business.
/// Location and bin codes never hold a <c>:</c>, so the three parts always split cleanly.
/// </summary>
public static class BinLabel
{
    public const string Prefix = "B:";

    private const char Separator = ':';

    /// <summary>The label text for a bin; the codes go in as given (callers pass them in capitals).</summary>
    /// <exception cref="ArgumentException">A code is empty or holds the separator.</exception>
    public static string Format(string branchCode, string binCode)
    {
        Check(branchCode, nameof(branchCode));
        Check(binCode, nameof(binCode));
        return $"{Prefix}{branchCode}{Separator}{binCode}";
    }

    /// <summary>
    /// Reads a label: surrounding blanks are ignored, the <c>B:</c> prefix may be in either case, and there must be
    /// exactly three non-empty parts. The codes come back in capitals (an i stays an I, however it was typed: i, ı or İ).
    /// </summary>
    public static bool TryParse(string? text, out string branchCode, out string binCode)
    {
        branchCode = string.Empty;
        binCode = string.Empty;
        var trimmed = text?.Trim();
        if (string.IsNullOrEmpty(trimmed) || !trimmed.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var parts = trimmed.Split(Separator);
        if (parts.Length != 3 || string.IsNullOrWhiteSpace(parts[1]) || string.IsNullOrWhiteSpace(parts[2]))
        {
            return false;
        }

        branchCode = Upper(parts[1]);
        binCode = Upper(parts[2]);
        return true;
    }

    private static string Upper(string code) => string.Concat(code.Select(CodeNormalizer.Upper));

    private static void Check(string code, string name)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Contains(Separator, StringComparison.Ordinal))
        {
            throw new ArgumentException($"A label code must not be empty or hold '{Separator}'.", name);
        }
    }
}
