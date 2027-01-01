using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>What the slips and the price of a written sale show (T2-04, K25), apart from the pages so it can be tested.</summary>
public static class SalePriceScreen
{
    /// <summary>
    /// The price the correction window opens with and the unit it is for: the unit the sale was entered in, so a price agreed
    /// per box is corrected per box. The price is kept per base unit, rounded; what that rounding costs in a box (999,9996 in
    /// a price of before it had eight decimals) is not shown.
    /// </summary>
    public static (decimal? UnitPrice, Guid? UnitId) Start(SalePriceDetail sale)
    {
        if (sale.Written.Select(w => w.UnitName).Distinct().ToList() is not [var name]
            || sale.Units.FirstOrDefault(u => u.Name == name && u.Name != sale.BaseUnitName) is not { } unit)
        {
            return (InUnit(sale, null), null);
        }

        if (sale.UnitPrice is not null && SoldAt(sale) is [{ UnitPrice: { } written }])
        {
            return (OperationTexts.Plain(written), unit.UnitId);
        }

        return (InUnit(sale, unit.UnitId), unit.UnitId);
    }

    /// <summary>The prices it was sold at, while none was written since; the same price at another exchange rate is no other price.</summary>
    public static IReadOnlyList<SaleWrittenPrice> SoldAt(SalePriceDetail sale) =>
        sale.Sequence > sale.History.Count(h => h.RateOnly) ? [] : [.. sale.Written.DistinctBy(w => (w.UnitPrice, w.Currency, w.UnitName))];

    /// <summary>The price that stands, per one of the product's units (null is the base unit).</summary>
    public static decimal? InUnit(SalePriceDetail sale, Guid? unitId) => sale.UnitPrice is not { } each ? null
        : unitId is { } id && sale.Units.FirstOrDefault(u => u.UnitId == id) is { } unit ? PerUnit(each, unit.Factor)
        : OperationTexts.Plain(each);

    /// <summary>
    /// Whether the boxes hold another price than the one that stands; only that is worth a correction (P-12). A price kept as
    /// 8,3333 opens as 100 a box and is not that: saving the 100 repairs it.
    /// </summary>
    public static bool IsChanged(SalePriceDetail sale, decimal? price, Guid? unitId, string currency, decimal? rate) =>
        price is not null
        && (sale.UnitPrice is null
            || !Stands(sale.UnitPrice.Value, price.Value, sale.Units.FirstOrDefault(u => u.UnitId == unitId)?.Factor ?? 1m)
            || currency != sale.Currency
            || (currency != OperationTexts.DefaultCurrency && rate != sale.Rate));

    /// <summary>
    /// Whether the server takes <paramref name="price"/> per <paramref name="factor"/> base units for <paramref name="each"/>, the
    /// price that stands (its <c>SalePriceRules.ToBase</c>): as it reads in that unit, or the same once per base unit.
    /// </summary>
    private static bool Stands(decimal each, decimal price, decimal factor) =>
        price == Math.Round(each * factor, factor > 1m ? 4 : 8, MidpointRounding.AwayFromZero)
        || (price <= (each + 1) * factor // a number far beyond it could not be divided by a tiny unit
            && Math.Round(price / factor, 8, MidpointRounding.AwayFromZero) == each);

    /// <summary>
    /// A price per base unit as one per <paramref name="factor"/> of them, without what its rounding adds: a base price was
    /// rounded to eight decimals, one with no more than four perhaps to four (before it had eight). Per a part of the base
    /// unit every decimal counts, as the server reads it.
    /// </summary>
    public static decimal PerUnit(decimal basePrice, decimal factor)
    {
        var exact = basePrice * factor;
        var whole = Math.Round(exact, 2, MidpointRounding.AwayFromZero);
        var rounding = decimal.Round(basePrice, 4) == basePrice ? 0.00005m : 0.000000005m;
        return OperationTexts.Plain(factor > 1m && Math.Abs(exact - whole) <= factor * rounding ? whole
            : Math.Round(exact, factor > 1m ? 4 : 8, MidpointRounding.AwayFromZero));
    }

    /// <summary>"125,00 TL"; "—" without a price.</summary>
    public static string PriceText(decimal? price, string? currency) => PriceText(price, currency, OperationTexts.Price);

    /// <summary>The same with every decimal the price is kept with, for the window that corrects it: "8,33333333 TL".</summary>
    public static string KeptPriceText(decimal? price, string? currency) => PriceText(price, currency, OperationTexts.KeptPrice);

    private static string PriceText(decimal? price, string? currency, Func<decimal, string> text) =>
        price is { } value ? $"{text(value)} {OperationTexts.CurrencySymbol(currency ?? OperationTexts.DefaultCurrency)}" : "—";

    /// <summary>An exchange rate without trailing zeros: "41,1234".</summary>
    public static string Rate(decimal rate) => rate.ToString("0.######", OperationTexts.Turkish);

    /// <summary>A price of the history with its rate, for a rate may be all that a write changed: "10,00 USD · kur 41,5".</summary>
    public static string KeptPriceText(decimal? price, string? currency, decimal? rate) =>
        KeptPriceText(price, currency) + (price is not null && rate is { } known ? $" · kur {Rate(known)}" : string.Empty);

    /// <summary>What a write of the price replaced: a price at several rates says so.</summary>
    public static string PreviousText(SalePriceChange change) => 
        KeptPriceText(change.PreviousUnitPrice, change.PreviousCurrency, change.PreviousRate) + (change.HadDifferentRates ? " · farklı kurlar" : string.Empty);

    /// <summary>The rates that are written for the sale in <paramref name="currency"/>; null when none is.</summary>
    public static IReadOnlyList<decimal?>? WrittenRates(SalePriceDetail sale, string currency) =>
        sale.Rates.FirstOrDefault(r => r.Currency == currency && r.Rates.Any(each => each is not null))?.Rates;

    /// <summary>What stands in the place of the rate box's own number: that the lines have different rates, or the written one while the box is empty.</summary>
    public static string? WrittenRatesText(SalePriceDetail sale, string currency, decimal? rate) => WrittenRates(sale, currency) switch
    {
        null => null,
        { Count: > 1 } rates => $"Satırların kuru farklı: {DeliveryNoteTexts.Rates(rates)}. Yazacağınız kur hepsinin yerine geçer.",
        var one => rate is null ? $"Yazılmış kur: {DeliveryNoteTexts.Rates(one)}" : null,
    };

    /// <summary>
    /// Whether saving now would empty written rates without the user having said so: the box is empty because the lines have different
    /// rates (the server refuses that too) or another currency was chosen meanwhile, not because the user <paramref name="touched"/> it.
    /// </summary>
    public static bool EmptiesRates(SalePriceDetail sale, string currency, decimal? rate, bool touched) =>
        rate is null && WrittenRates(sale, currency) is not null && (!touched || sale.Rate is null);

    public static readonly ApiResult RateNeeded = new()
    {
        Errors = [RateNeededMessage], Fields = new Dictionary<string, IReadOnlyList<string>> { ["rate"] = [RateNeededMessage] },
    };

    private const string RateNeededMessage = "Yazılmış kurlar silinmesin diye kaydedilmedi; kuru yazın.";

    /// <summary>A write of the exchange rate alone in the history: "Kur (USD): 40 → 41,5".</summary>
    public static string RateChangeText(SalePriceChange change) =>
        $"Kur ({change.Currency}): {(change.PreviousCurrency is null ? "farklı kurlar" : RateOrNone(change.PreviousRate))} → {RateOrNone(change.Rate)}";

    private static string RateOrNone(decimal? rate) => rate is { } known ? Rate(known) : "yok";

    /// <summary>The rates beside a price of the slip: "kur 41,5", or each with its currency; empty when there is none to show.</summary>
    public static string RatesText(DeliveryNoteLine line) => string.Join(" · ", line.Rates.Where(r => r.IsWritten)
        .Select(r => $"{(line.Rates.Count > 1 ? r.Currency + " " : string.Empty)}{(r is { Rate: null, Lacks: false } ? string.Empty : "kur ")}{DeliveryNoteTexts.Rate(r)}"));

    /// <summary>
    /// What the button beside a written price says: who may write it corrects it, the others see its history when there is
    /// one. Null: no button (browser check B-7).
    /// </summary>
    public static string? ButtonText(bool canWrite, bool corrected) => canWrite ? "Fiyatı düzelt" : corrected ? "Fiyat geçmişi" : null;

    /// <summary>A card's name beside its designation, only when it says something else (browser check B-5).</summary>
    public static string? NameBeside(string designation, string name) =>
        string.Equals(designation.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase) ? null : name;

    /// <summary>How much of a product a slip gives: "2 Koli (24 Adet)" when it was entered in another unit.</summary>
    public static string QuantityText(DeliveryNoteLine line)
    {
        var inBase = $"{SearchNames.Number(line.Quantity)} {line.BaseUnitName}";
        return line is { EnteredQuantity: { } entered, EnteredUnitName: { } unit } && unit != line.BaseUnitName
            ? $"{SearchNames.Number(entered)} {unit} ({inBase})"
            : inBase;
    }

    public static string SlipAddress(Guid id) => $"/teslim-fisleri/{id}";

    public static string PrintAddress(Guid id) => $"/teslim-fisleri/{id}/yazdir";
}
