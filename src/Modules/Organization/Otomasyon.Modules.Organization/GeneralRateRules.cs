using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Organization;

/// <summary>What a general rate may be: the limits of the rate of a price (Inventory's <c>MovementRules.IsRate</c>), so every suggestion can be saved.</summary>
internal static class GeneralRateRules
{
    public const int KeyLength = 64;
    public const decimal MaxRate = 999_999m;

    /// <summary>The field and message of a wrong entry; null when it is fine. The currency is given as it is stored.</summary>
    public static (string Field, string Message)? Check(string? key, string currency, decimal? rate) =>
        string.IsNullOrWhiteSpace(key) ? ("idempotencyKey", "İşlem anahtarı gerekli.")
        : key.Length > KeyLength ? ("idempotencyKey", $"İşlem anahtarı en çok {KeyLength} karakter olabilir.")
        : currency == "TRY" ? ("currency", "TL için kur yazılmaz.")
        : !GeneralRateCurrencies.All.Contains(currency) ? ("currency", $"Para birimi {string.Join(", ", GeneralRateCurrencies.All)} olmalı.")
        : rate is not { } value || value is <= 0 or > MaxRate || decimal.Round(value, 6) != value
            ? ("rate", "Kur sıfırdan büyük, en çok altı ondalıklı bir sayı olmalı.")
        : null;

    public static string Normalize(string? currency) => (currency ?? string.Empty).Trim().ToUpperInvariant();
}
