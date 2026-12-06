using System.Globalization;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Expands a numbered range into bin codes, the way the owner codes the slots of a shelf: prefix <c>AA</c>, slots 1–20,
/// two digits → <c>AA01</c> … <c>AA20</c>. Pure, so the screen expands it before asking the API to check the list.
/// </summary>
public static class BinCodeSeries
{
    public const int MaxCodes = 500;
    public const int MaxWidth = 6;

    public static bool TryExpand(string? prefix, int from, int to, int width, out IReadOnlyList<string> codes, out string? message)
    {
        codes = [];
        message = Problem(from, to, width);
        if (message is not null)
        {
            return false;
        }

        var head = (prefix ?? string.Empty).Trim().ToUpperInvariant();
        var expanded = new List<string>(to - from + 1);
        for (var number = from; number <= to; number++)
        {
            var code = head + number.ToString(CultureInfo.InvariantCulture).PadLeft(width, '0');
            if (BinCodeRules.Check(code) is { } problem)
            {
                message = $"{code}: {problem}";
                return false;
            }

            expanded.Add(code);
        }

        codes = expanded;
        return true;
    }

    private static string? Problem(int from, int to, int width)
    {
        if (from < 0)
        {
            return "Başlangıç 0 ya da daha büyük olmalı.";
        }

        if (to < from)
        {
            return "Bitiş başlangıçtan küçük olamaz.";
        }

        if (width is < 1 or > MaxWidth)
        {
            return $"Hane sayısı 1-{MaxWidth} arasında olmalı.";
        }

        return (long)to - from + 1 > MaxCodes ? $"Bir aralık en fazla {MaxCodes} raf üretebilir." : null;
    }
}
