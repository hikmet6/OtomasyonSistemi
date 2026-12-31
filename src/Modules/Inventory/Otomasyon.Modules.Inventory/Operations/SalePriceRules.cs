using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>A sale price with the number of corrections behind it (0: the one the lines were written with).</summary>
internal sealed record SalePrice(decimal? UnitPrice, string? Currency, decimal? Rate, int Sequence);

/// <summary>The price a ledger line was written with, per entered unit, how many base units that unit is, and how many base units were sold.</summary>
internal sealed record SaleLinePrice(decimal? UnitPrice, string? Currency, decimal? Rate, decimal Factor, decimal Quantity);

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

    public const string RateRequiredMessage = "Kur yazın.";

    public const string NoRateLinesMessage = "Kur yazılacak ürün seçilmedi.";

    public const string RateTwiceMessage = "Bir ürün ya da para birimi iki kez yazılmış.";

    public const string RateUnusedMessage = "Seçilen ürünlerde bu para birimi yok.";

    public const string NotOnSlipMessage = "Bu ürün teslim fişinde yok.";

    public const string NoSinglePriceMessage = "Bu ürünün tek bir fiyatı yok; kuru \"Fiyatı düzelt\" ile yazılır.";

    public const string HasRateMessage = "Bu ürünün kuru yazılmış; değiştirmek için \"Yazılmış kurları da değiştir\"i seçin.";

    public const string AmountMovesMessage = "Kur yazılınca bu ürünün tutarı kuruş oynar; kuru \"Fiyatı düzelt\" ile yazın.";

    public const int NoteLength = 200;

    /// <summary>The movements whose price may be corrected: the goods left for a customer. An internal use is none.</summary>
    public static bool Corrects(MovementKind kind) => kind is MovementKind.Sale or MovementKind.Deliver;

    /// <summary>
    /// Whether the caller may write (K26): prices are only written by who sees them; an empty one is filled with that alone,
    /// one already written is changed or removed with the change permission.
    /// </summary>
    public static bool MayWrite(bool hasPrice, bool mayView, bool mayChange) => mayView && (!hasPrice || mayChange);

    /// <summary>
    /// What <paramref name="unitPrice"/>, sent for a unit of <paramref name="factor"/> base units, is per base unit. A window
    /// sends the price that <paramref name="stands"/> as it reads in that unit, which may be rounded: that is the same price.
    /// </summary>
    public static decimal ToBase(decimal unitPrice, decimal factor, decimal? stands = null) =>
        stands is { } same && unitPrice == BasePrice.InUnit(same, factor) ? same : BasePrice.Of(unitPrice, factor);

    /// <summary>
    /// The price that stands, per base unit: the latest correction, else the one the lines agree on (empty when they do not).
    /// Lines in different units agree when the largest unit's price is the other line's to the four decimals a price is typed
    /// with (a box of 12 at 100 and a piece at 8,3333); the largest unit then says the price most exactly. They do not when so
    /// much was sold that this price would change the other line's money by half a kuruş (100.000 pieces): the price that stands
    /// times the quantity is what the reports count.
    /// </summary>
    public static SalePrice Current(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SalePrice> corrections)
    {
        if (corrections.Count > 0)
        {
            return corrections.MaxBy(c => c.Sequence)!;
        }

        return lines.MaxBy(l => l.Factor) is { UnitPrice: { } price } largest && lines.All(l => Agree(largest, price, l))
            ? new SalePrice(ToBase(price, largest.Factor), largest.Currency, largest.Rate, 0)
            : new SalePrice(null, null, null, 0);
    }

    private static bool Agree(SaleLinePrice largest, decimal price, SaleLinePrice line) =>
        (line.Currency, line.Rate) == (largest.Currency, largest.Rate)
        && line.UnitPrice is { } own
        && (line.Factor == largest.Factor
            ? own == price
            : Typed(own) == Typed(price * line.Factor / largest.Factor)
                && Math.Abs((own / line.Factor - price / largest.Factor) * line.Quantity) < 0.005m);

    /// <summary>
    /// Whether the lines come to the same money, to the kuruş, once a correction with the price that stands is over them. The reports
    /// count a line as it was entered (boxes times the box price) until then, and from then on its base units times
    /// <paramref name="basePrice"/>, each to four decimals (ADR 0024). For a very large sale the two differ.
    /// </summary>
    public static bool KeepsAmount(IReadOnlyCollection<SaleLinePrice> lines, decimal basePrice)
    {
        try
        {
            return Kurus(lines.Sum(l => Typed(l.UnitPrice.GetValueOrDefault() * l.Quantity / l.Factor)))
                == Kurus(lines.Sum(l => Typed(basePrice * l.Quantity)));
        }
        catch (OverflowException)
        {
            return false; // an absurd price: nothing can be said of its amount
        }

        static decimal Kurus(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);
    }

    private static decimal Typed(decimal price) => Math.Round(price, 4, MidpointRounding.AwayFromZero);

    /// <summary>Whether a price was written at all, the same on every line or not; 0 is a price.</summary>
    public static bool HasPrice(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SalePrice> corrections) =>
        corrections.Count > 0 || lines.Any(l => l.UnitPrice is not null);

    /// <summary>Whether writing <paramref name="wanted"/> changes or removes a price that is there.</summary>
    public static bool Overwrites(SalePrice current, SalePrice wanted) =>
        current.UnitPrice is not null
        && (current.UnitPrice != wanted.UnitPrice || current.Currency != wanted.Currency || current.Rate != wanted.Rate);
}
