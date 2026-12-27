using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>A sale price with the number of corrections behind it (0: the one the lines were written with).</summary>
internal sealed record SalePrice(decimal? UnitPrice, string? Currency, decimal? Rate, int Sequence);

/// <summary>The price a ledger line was written with, per entered unit, and how many base units that unit is.</summary>
internal sealed record SaleLinePrice(decimal? UnitPrice, string? Currency, decimal? Rate, decimal Factor);

/// <summary>
/// The sale price of an order line and of a written sale (T2-04, K16, K25, K26, owner answer S29). Pure: who may write it,
/// which one stands, and how it reads per base unit. The ledger never changes; a correction is per movement and product.
/// </summary>
internal static class SalePriceRules
{
    public const string RequiredMessage = "Satış fiyatını yazın; fiyat boş bırakılamaz.";

    public const string ChangeForbiddenMessage = "Yazılmış satış fiyatını değiştirme yetkiniz yok.";

    public const string StaleMessage = "Satış fiyatı bu arada değişti; yeniden açıp tekrar deneyin.";

    public const string NoAccessMessage = "Bu satışın lokasyonunda işlem yetkiniz yok.";

    public const string NotFoundMessage = "Satış bulunamadı.";

    public const string ReversedMessage = "Geri alınmış satışın fiyatı değiştirilemez.";

    public const string NotASaleMessage = "Yalnız satışın ve teslimin fiyatı düzeltilir.";

    public const int NoteLength = 200;

    /// <summary>The movements whose price may be corrected: the goods left for a customer. An internal use is none.</summary>
    public static bool Corrects(MovementKind kind) => kind is MovementKind.Sale or MovementKind.Deliver;

    /// <summary>
    /// Whether the caller may write (K26): prices are only written by who sees them; an empty one is filled with that alone,
    /// one already written is changed or removed with the change permission.
    /// </summary>
    public static bool MayWrite(bool hasPrice, bool mayView, bool mayChange) => mayView && (!hasPrice || mayChange);

    /// <summary>A price per entered unit as a price per base unit: four decimals, half away from zero (ADR 0015).</summary>
    public static decimal ToBase(decimal unitPrice, decimal factor) => Math.Round(unitPrice / factor, 4, MidpointRounding.AwayFromZero);

    /// <summary>The price that stands, per base unit: the latest correction, else the one the lines agree on (empty when they do not).</summary>
    public static SalePrice Current(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SalePrice> corrections)
    {
        if (corrections.Count > 0)
        {
            return corrections.MaxBy(c => c.Sequence)!;
        }

        var prices = lines.Select(l => new SalePrice(l.UnitPrice is { } price ? ToBase(price, l.Factor) : null, l.Currency, l.Rate, 0)).Distinct().ToList();
        return prices is [{ UnitPrice: not null } only] ? only : new SalePrice(null, null, null, 0);
    }

    /// <summary>Whether a price was written at all, the same on every line or not; 0 is a price.</summary>
    public static bool HasPrice(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SalePrice> corrections) =>
        corrections.Count > 0 || lines.Any(l => l.UnitPrice is not null);

    /// <summary>Whether writing <paramref name="wanted"/> changes or removes a price that is there.</summary>
    public static bool Overwrites(SalePrice current, SalePrice wanted) =>
        current.UnitPrice is not null
        && (current.UnitPrice != wanted.UnitPrice || current.Currency != wanted.Currency || current.Rate != wanted.Rate);
}
