using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// A line price's currency and rate (issue 11, Seçilen varsayılan 5): TRY by default, USD or EUR (the catalog's list), a
/// rate only for a foreign currency and never required. The list is a code constant.
/// </summary>
internal static class CurrencyRules
{
    public const string Default = "TRY";

    public const decimal MaxRate = 999_999m;

    public static IReadOnlyList<string> All => Currencies.All;

    public static string Normalize(string? currency) => string.IsNullOrWhiteSpace(currency) ? Default : currency.Trim().ToUpperInvariant();

    /// <summary>The field (<c>unitPrice</c>, <c>currency</c>, <c>rate</c>) and message of a wrong price; null when it is fine.</summary>
    public static (string Field, string Message)? Check(decimal unitPrice, string? currency, decimal? rate)
    {
        if (unitPrice is < 0 or > MovementRules.MaxPrice || decimal.Round(unitPrice, 4) != unitPrice)
        {
            return ("unitPrice", "Fiyat sıfır ya da daha büyük, en çok dört ondalıklı bir sayı olmalı.");
        }

        var code = Normalize(currency);
        if (!All.Contains(code))
        {
            return ("currency", $"Para birimi {string.Join(", ", All)} olmalı.");
        }

        if (rate is null)
        {
            return null;
        }

        if (code == Default)
        {
            return ("rate", "TL fiyatına kur yazılmaz.");
        }

        var value = rate.Value;
        return value <= 0m || value > MaxRate || decimal.Round(value, 6) != value
            ? ("rate", "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.")
            : null;
    }
}
