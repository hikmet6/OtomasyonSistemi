namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// One write of a written sale's price (Fiyat düzeltmesi, T2-04 K25), per base unit: the price written, the one it replaced
/// (empty when there was none or the lines had different ones), why, and who wrote it when. Only added, never changed. One that
/// is <see cref="RateOnly"/> names no price: it wrote the exchange rate of <see cref="Currency"/> in the place of
/// <see cref="PreviousRate"/> (<see cref="PreviousCurrency"/> is empty when the lines had different rates).
/// </summary>
public sealed record SalePriceChange(
    int Sequence,
    decimal? UnitPrice,
    string Currency,
    decimal? Rate,
    decimal? PreviousUnitPrice,
    string? PreviousCurrency,
    decimal? PreviousRate,
    string? Note,
    DateTimeOffset CreatedAt,
    string? CreatedByName)
{
    public bool RateOnly { get; init; }

    /// <summary>The price it replaced stood at different exchange rates, which <see cref="PreviousRate"/> cannot say.</summary>
    public bool HadDifferentRates { get; init; }
}

/// <summary>
/// A price the ledger lines of a sale were written with, per the unit they were entered in, and how much (in base units) was
/// sold at it. More than one of them means one form named the product at different prices.
/// </summary>
public sealed record SaleWrittenPrice(decimal? UnitPrice, string? Currency, decimal? Rate, string UnitName, decimal Quantity);

/// <summary>
/// The sale price of a product of a sale or a delivery as it stands (<c>GET /api/stock/movements/{id}/sale-price/{productId}</c>),
/// per base unit: the latest correction, else the price it was written with (empty when none was entered or the lines differ,
/// <see cref="Written"/> then names them). <see cref="Sequence"/> is the number of corrections; a write sends it back, so two
/// writes from the same price end in one change and one conflict. <see cref="CanWrite"/>: the caller may write now.
/// <see cref="Units"/> are the units a price may be written per, the base unit first.
/// </summary>
public sealed record SalePriceDetail(
    Guid MovementId,
    Guid ProductId,
    string InternalCode,
    string Designation,
    decimal Quantity,
    string BaseUnitName,
    decimal? UnitPrice,
    string? Currency,
    decimal? Rate,
    int Sequence,
    bool CanWrite,
    IReadOnlyList<SaleWrittenPrice> Written,
    IReadOnlyList<SalePriceChange> History,
    IReadOnlyList<ProductFormUnit> Units)
{
    /// <summary>The exchange rates that stand for its foreign prices; <see cref="Rate"/> is empty also when they are different.</summary>
    public IReadOnlyList<SaleStandingRates> Rates { get; init; } = [];
}

/// <summary>The exchange rates of the lines of a sale in one foreign currency, each named once; an empty one is a line without a rate.</summary>
public sealed record SaleStandingRates(string Currency, IReadOnlyList<decimal?> Rates);

/// <summary>
/// What of a sale's or a delivery's products the caller may do (<c>GET /api/stock/movements/{id}/sale-prices</c>), so a list
/// offers "Fiyatı düzelt" only to who may write and the history only where there is one. No price is in it.
/// </summary>
public sealed record SalePriceState(Guid ProductId, bool CanWrite, bool IsCorrected);

/// <summary>
/// Writes the sale price of a product of a written sale, per <see cref="UnitId"/> (the base unit when empty); never empty (0 is
/// a price). It is kept per base unit. <see cref="Sequence"/> is the one the caller read. A price holds one rate: without
/// <see cref="Rate"/> it is refused where rates stand that <see cref="SalePriceDetail.Rate"/> did not say.
/// </summary>
public sealed record SetSalePriceRequest(
    int Sequence, decimal? UnitPrice, Guid? UnitId = null, string? Currency = null, decimal? Rate = null, string? Note = null);

/// <summary>The exchange rate of the invoice's day for one foreign currency: how many TRY one of it is.</summary>
public sealed record SlipRate(string? Currency, decimal? Rate);

/// <summary>A product of the slip that gets the rate of one of its currencies, with the <see cref="DeliveryNoteLine.PriceSequence"/> the caller read.</summary>
public sealed record SlipRateLine(Guid ProductId, string? Currency, int Sequence);

/// <summary>
/// "Kur gir" (<c>POST /api/delivery-notes/{id}/rates</c>): writes a rate to the foreign prices of a slip and nothing else, all of
/// <see cref="Lines"/> or none. Another rate that is there is only replaced with <see cref="Replace"/>. Sent again it writes nothing more.
/// </summary>
public sealed record SetSlipRatesRequest(IReadOnlyList<SlipRate>? Rates, IReadOnlyList<SlipRateLine>? Lines, bool Replace = false);
