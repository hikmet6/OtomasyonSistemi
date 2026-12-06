using System.Text.RegularExpressions;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// The rules of a shelf bin code, shared by the API and the screens. The owner codes bins freely (no aisle/slot
/// pattern is read), but only with A-Z, digits, <c>-</c> and <c>.</c>: no blank, no Turkish letter and above all no
/// <c>:</c>, the label separator. That keeps <c>B:&lt;location&gt;:&lt;bin&gt;</c> in the QR alphanumeric set, so even
/// a small label reads well.
/// </summary>
public static partial class BinCodeRules
{
    public const int MaxLength = 20;

    public const string FormatMessage =
        "Raf kodu yalnızca A-Z harfleri, rakam, tire ve nokta içerebilir (Türkçe harf ve boşluk olmadan, ör. AB01, PALET-1).";

    /// <summary>The special areas' codes; no shelf may take one.</summary>
    public static readonly IReadOnlySet<string> ReservedCodes = new HashSet<string>(
        [BinAreas.IncomingCode, BinAreas.OutgoingCode, BinAreas.ReservedCode, BinAreas.DamagedCode, BinAreas.InTransitCode],
        StringComparer.Ordinal);

    /// <summary>
    /// Trims and capitalises the code (invariant culture: the Turkish one would make an i an İ) and checks it.
    /// On success <paramref name="code"/> is the code to store; otherwise <paramref name="message"/> says why, in Turkish.
    /// </summary>
    public static bool TryNormalize(string? input, out string code, out string? message)
    {
        code = (input ?? string.Empty).Trim().ToUpperInvariant();
        message = Check(code);
        return message is null;
    }

    /// <summary>Why an already capitalised code is not acceptable, or null when it is.</summary>
    public static string? Check(string code)
    {
        if (code.Length == 0)
        {
            return "Raf kodu gerekli.";
        }

        if (code.Length > MaxLength)
        {
            return $"Raf kodu en fazla {MaxLength} karakter olabilir.";
        }

        if (!AllowedCharacters().IsMatch(code))
        {
            return FormatMessage;
        }

        if (!char.IsAsciiLetterOrDigit(code[0]))
        {
            return "Raf kodu harf ya da rakamla başlamalı (ör. AB01).";
        }

        return ReservedCodes.Contains(code) ? $"{code} özel alan kodudur; raf bu kodla açılamaz." : null;
    }

    [GeneratedRegex(@"^[A-Z0-9.-]+$", RegexOptions.CultureInvariant)]
    private static partial Regex AllowedCharacters();
}
