using System.Globalization;
using Otomasyon.SharedKernel;

namespace Otomasyon.Infrastructure.Excel;

/// <summary>
/// Turns cell text into values (issue 13 defaults). Each <c>Try</c> method answers false with a Turkish reason the row
/// report can show as is. A blank cell is not a value: callers check <see cref="ExcelRow.Has"/> first.
/// </summary>
public static class ExcelValue
{
    /// <summary>
    /// The cell under <paramref name="header"/> as a decimal (<see cref="TryDecimal(string, out decimal, out string, bool)"/>),
    /// knowing whether it was a number cell: only a text cell can be ambiguous.
    /// </summary>
    public static bool TryDecimal(ExcelRow row, string header, out decimal value, out string error) =>
        TryDecimal(row[header], out value, out error, textCell: !row.IsNumber(header));

    /// <summary>
    /// A decimal written <c>1,5</c> or <c>1.5</c> (or read from a number cell). A single dot or comma is the decimal
    /// separator; thousands separators are not taken (<c>1.234,5</c> or <c>1.234.567</c> is refused, never guessed).
    /// In a text cell (<paramref name="textCell"/>) one dot followed by exactly three digits (<c>1.500</c>) is refused as
    /// ambiguous: a Turkish user writes fifteen hundred that way. A number cell's text (<c>1.234</c> for 1,234) is taken.
    /// </summary>
    public static bool TryDecimal(string text, out decimal value, out string error, bool textCell = true)
    {
        value = 0;
        error = $"Sayı değil: '{text}'. Ondalık için virgül ya da nokta kullanın, binlik ayracı yazmayın (ör. 1234,5).";
        var trimmed = text.Trim();
        if (trimmed.Length == 0)
        {
            return false;
        }

        if (textCell && IsAmbiguousThousands(trimmed))
        {
            error = $"Belirsiz sayı: '{trimmed}'. Bin beş yüz için 1500, bir buçuk için 1,5 yazın.";
            return false;
        }

        var separators = trimmed.Count(c => c is '.' or ',');
        if (separators > 1)
        {
            return false;
        }

        var normalized = trimmed.Replace(',', '.');
        if (normalized.Any(c => !(char.IsAsciiDigit(c) || c is '.' or '-' or '+' or 'E' or 'e')))
        {
            return false;
        }

        if (!decimal.TryParse(normalized, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint | NumberStyles.AllowExponent,
                CultureInfo.InvariantCulture, out value))
        {
            return false;
        }

        error = string.Empty;
        return true;
    }

    /// <summary>Digits, one dot, then exactly three digits (<c>1.500</c>, <c>-12.000</c>): a thousands separator or three decimals.</summary>
    private static bool IsAmbiguousThousands(string text)
    {
        var digits = text.AsSpan().TrimStart("+-");
        var dot = digits.IndexOf('.');
        return dot > 0 && digits.Length - dot - 1 == 3 && digits.Count('.') == 1 && !digits.Contains(',')
            && !digits[..dot].ContainsAnyExceptInRange('0', '9') && !digits[(dot + 1)..].ContainsAnyExceptInRange('0', '9');
    }

    /// <summary>A whole number (<c>12</c>, or a number cell <c>12</c>); <c>12,5</c> is refused.</summary>
    public static bool TryInteger(string text, out int value, out string error)
    {
        value = 0;
        if (TryDecimal(text, out var number, out _) && number == decimal.Truncate(number) && number is >= int.MinValue and <= int.MaxValue)
        {
            value = (int)number;
            error = string.Empty;
            return true;
        }

        error = $"Tam sayı değil: '{text}'.";
        return false;
    }

    /// <summary>Yes or no: <c>Evet/Hayır</c>, <c>E/H</c>, <c>1/0</c>, <c>Aktif/Pasif</c> (case and Turkish letters do not matter).</summary>
    public static bool TryBoolean(string text, out bool value, out string error)
    {
        error = string.Empty;
        switch (SearchText.Fold(text))
        {
            case "EVET" or "E" or "1" or "AKTIF" or "TRUE" or "DOGRU":
                value = true;
                return true;
            case "HAYIR" or "H" or "0" or "PASIF" or "FALSE" or "YANLIS":
                value = false;
                return true;
            default:
                value = false;
                error = $"Evet ya da Hayır yazın: '{text}'.";
                return false;
        }
    }

    /// <summary>A date written <c>dd.MM.yyyy</c> or <c>yyyy-MM-dd</c>, or an Excel date (a date cell, or its serial number).</summary>
    public static bool TryDate(string text, out DateOnly value, out string error)
    {
        error = string.Empty;
        var trimmed = text.Trim();
        string[] formats = ["dd.MM.yyyy", "d.M.yyyy", "yyyy-MM-dd", "yyyy-MM-dd HH:mm"];
        if (DateTime.TryParseExact(trimmed, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
        {
            value = DateOnly.FromDateTime(parsed);
            return true;
        }

        if (double.TryParse(trimmed, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var serial) && serial is >= 1 and < 2958466)
        {
            value = DateOnly.FromDateTime(DateTime.FromOADate(serial));
            return true;
        }

        value = default;
        error = $"Tarih değil: '{text}'. gg.aa.yyyy biçiminde yazın (ör. 09.12.2026).";
        return false;
    }

    /// <summary>A list cell: items separated by <c>;</c>, each trimmed; empty items drop out.</summary>
    public static IReadOnlyList<string> List(string text) =>
        [.. text.Split(';', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)];

    /// <summary>
    /// A code in upper case with the invariant culture (a Turkish culture would make <c>i</c> an <c>İ</c>); <c>ı</c> and
    /// <c>İ</c> become a plain <c>I</c>, as the catalog's code normalizer does.
    /// </summary>
    public static string Upper(string text) =>
        string.Concat(text.Trim().Select(c => c is 'İ' or 'ı' ? 'I' : char.ToUpperInvariant(c)));
}
