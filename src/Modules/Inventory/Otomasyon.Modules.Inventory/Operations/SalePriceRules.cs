using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>A sale price with the number of corrections behind it (0: the one the lines were written with).</summary>
internal sealed record SalePrice(decimal? UnitPrice, string? Currency, decimal? Rate, int Sequence);

/// <summary>The price a ledger line was written with, per entered unit, how many base units that unit is, and how many base units were sold.</summary>
internal sealed record SaleLinePrice(decimal? UnitPrice, string? Currency, decimal? Rate, decimal Factor, decimal Quantity);

/// <summary>One write of a sale price after the sale; without a price (<see cref="RateOnly"/>) it is the exchange rate of a currency.</summary>
internal sealed record SaleCorrection(int Sequence, decimal? UnitPrice, string Currency, decimal? Rate, bool RateOnly = false);

/// <summary>The exchange rates that stand for the lines a product was sold with in a foreign currency, each named once.</summary>
internal sealed record SaleRate(string Currency, IReadOnlyList<decimal?> Standing)
{
    /// <summary>The rate, when all of its lines have the same one.</summary>
    public decimal? Rate => Standing is [var only] ? only : null;

    /// <summary>The one rate that was written, for a cancelled sale: a line of it without a rate lacks nothing.</summary>
    public decimal? OnlyWritten => Standing.Where(r => r is not null).ToList() is [var only] ? only : null;

    public bool Lacks => Standing.Contains(null);

    public bool IsWritten => Standing.Any(r => r is not null);
}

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

    public const string LiraRateMessage = "TL fiyatına kur yazılmaz.";

    public const string CurrencyMissingMessage = "Bu sayfa eski; yenileyip yeniden deneyin.";

    public const string HasRateMessage = "Bu ürünün kuru yazılmış; değiştirmek için \"Yazılmış kurları da değiştir\"i seçin.";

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
    /// The price that stands, per base unit: the latest correction of the price, else the one the lines agree on (empty when they
    /// do not; another exchange rate is no other price).
    /// Lines in different units agree when the largest unit's price is the other line's to the four decimals a price is typed
    /// with (a box of 12 at 100 and a piece at 8,3333); the largest unit then says the price most exactly. They do not when so
    /// much was sold that this price would change the other line's money by half a kuruş (100.000 pieces): the price that stands
    /// times the quantity is what the reports count.
    /// </summary>
    public static SalePrice Current(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SaleCorrection> corrections)
    {
        var sequence = corrections.Select(c => c.Sequence).DefaultIfEmpty(0).Max();
        if (LastPrice(corrections) is { } written)
        {
            return new SalePrice(written.UnitPrice, written.Currency, RateOf(written.Currency), sequence);
        }

        return lines.MaxBy(l => l.Factor) is { UnitPrice: { } price } largest && lines.All(l => Agree(largest, price, l))
            ? new SalePrice(ToBase(price, largest.Factor), largest.Currency, RateOf(largest.Currency), sequence)
            : new SalePrice(null, null, null, sequence);

        decimal? RateOf(string? currency) => Rates(lines, corrections).FirstOrDefault(r => r.Currency == CurrencyRules.Normalize(currency))?.Rate;
    }

    /// <summary>
    /// The exchange rates that stand, per foreign currency of the prices that stand: the last one written alone for the currency
    /// since the price was, else the one the price itself was written with.
    /// </summary>
    public static IReadOnlyList<SaleRate> Rates(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SaleCorrection> corrections)
    {
        var price = LastPrice(corrections);
        var own = price is not null
            ? [(price.Currency, price.Rate)]
            : lines.Where(l => l.UnitPrice is not null).Select(l => (Currency: CurrencyRules.Normalize(l.Currency), l.Rate));
        return [.. own.Where(o => o.Currency != CurrencyRules.Default).GroupBy(o => o.Currency).Select(g => new SaleRate(
            g.Key,
            corrections.Where(c => c.RateOnly && c.Currency == g.Key && c.Sequence > (price?.Sequence ?? 0)).MaxBy(c => c.Sequence) is { } alone
                ? [alone.Rate]
                : [.. g.Select(o => o.Rate).Distinct()]))];
    }

    private static SaleCorrection? LastPrice(IEnumerable<SaleCorrection> corrections) => corrections.Where(c => !c.RateOnly).MaxBy(c => c.Sequence);

    private static bool Agree(SaleLinePrice largest, decimal price, SaleLinePrice line) =>
        line.Currency == largest.Currency
        && line.UnitPrice is { } own
        && (line.Factor == largest.Factor
            ? own == price
            : Typed(own) == Typed(price * line.Factor / largest.Factor)
                && Math.Abs((own / line.Factor - price / largest.Factor) * line.Quantity) < 0.005m);

    private static decimal Typed(decimal price) => Math.Round(price, 4, MidpointRounding.AwayFromZero);

    /// <summary>Whether a price was written at all, the same on every line or not; 0 is a price.</summary>
    public static bool HasPrice(IReadOnlyCollection<SaleLinePrice> lines, IReadOnlyCollection<SaleCorrection> corrections) =>
        corrections.Any(c => !c.RateOnly) || lines.Any(l => l.UnitPrice is not null);

    /// <summary>
    /// The rates a new price without one would empty unseen, for a price holds one rate for all of its lines: those written in its currency
    /// that <paramref name="current"/> does not say, because the lines have different ones or different prices. A single rate is said
    /// there, so whoever sends none has taken it out.
    /// </summary>
    public static SaleRate? EmptiedUnseen(SalePrice current, IReadOnlyList<SaleRate> standing, SalePrice wanted) =>
        wanted.Rate is null && current.Rate is null ? standing.FirstOrDefault(r => r.Currency == wanted.Currency && r.IsWritten) : null;

    public static string RateNeededMessage(SaleRate standing) =>
        $"{standing.Currency} için yazılmış kurlar: {DeliveryNoteTexts.Rates(standing.Standing)}. Yeni fiyat hepsinin yerine geçer; kuru yazın.";

    /// <summary>Whether writing <paramref name="wanted"/> changes or removes a price that is there.</summary>
    public static bool Overwrites(SalePrice current, SalePrice wanted) =>
        current.UnitPrice is not null
        && (current.UnitPrice != wanted.UnitPrice || current.Currency != wanted.Currency || current.Rate != wanted.Rate);
}
