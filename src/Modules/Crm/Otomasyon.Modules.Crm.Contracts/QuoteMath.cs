namespace Otomasyon.Modules.Crm.Contracts;

/// <summary>What the totals need of a line. A line without a net price (a draft) is a part of no total, nor is an alternative.</summary>
public sealed record QuoteAmountLine(
    decimal Quantity, decimal? ListPrice, decimal? NetPrice, string Currency, decimal VatRate, bool IsAlternative = false);

/// <summary>The VAT (KDV) of one rate: of the sum of its lines' amounts.</summary>
public sealed record QuoteVat(decimal Rate, decimal Base, decimal Amount);

/// <summary>
/// The totals of a quote in one currency: Ara toplam (<paramref name="Gross"/>), İskonto, KDV matrahı (<paramref name="Base"/>), the
/// VAT per rate with the lowest first, Genel toplam (<paramref name="Grand"/>). Currencies are never added to each other.
/// </summary>
public sealed record QuoteCurrencyTotal(string Currency, decimal Gross, decimal Discount, decimal Base, IReadOnlyList<QuoteVat> Vat, decimal Grand);

public sealed record QuoteInfoRate(string Currency, decimal Rate);

/// <summary>The grand totals in TL, for information only; it is never shown without the rates it was made with.</summary>
public sealed record QuoteTlEquivalent(decimal Amount, IReadOnlyList<QuoteInfoRate> Rates);

/// <summary>What is wrong with a price: the field of the line and the reason in Turkish.</summary>
public sealed record QuotePriceProblem(string Field, string Message);

/// <summary>
/// The money of a quote (ADR 0030): the server, the screens and the PDF all count here and nowhere else. A half is always
/// rounded away from zero. The numbers must have passed <see cref="CheckPrice"/> and the limits below; within them nothing overflows.
/// </summary>
public static class QuoteMath
{
    /// <summary>The largest quantity and price are those of a stock movement, so an order can take whatever a quote says.</summary>
    public const decimal MaxQuantity = 999_999_999.999m;
    public const decimal MaxPrice = 999_999_999.9999m;
    public const decimal MaxRate = 999_999m;
    public const decimal MaxVatRate = 100m;

    /// <summary>The largest amount of a line and total of a currency: what decimal(18,2) holds.</summary>
    public const decimal MaxAmount = 9_999_999_999_999_999.99m;

    public const int QuantityDecimals = 3;
    public const int PriceDecimals = 4;
    public const int PercentDecimals = 2;
    public const int AmountDecimals = 2;
    public const int RateDecimals = 6;

    private const string PriceMessage = "Fiyat sıfır ya da daha büyük, en çok dört ondalıklı bir sayı olmalı.";
    private const string AmountMessage = "Satır tutarı çok büyük; miktarı ya da fiyatı küçültün.";

    /// <summary>TL first, and the order of the totals.</summary>
    public static IReadOnlyList<string> Currencies { get; } = [Lira, "USD", "EUR"];

    private const string Lira = "TRY";

    /// <summary>The net price of a list price and a discount in percent.</summary>
    public static decimal Net(decimal listPrice, decimal discountPercent) => Round(listPrice * (100m - discountPercent) / 100m, PriceDecimals);

    /// <summary>The discount in percent of a net price that was typed; the net price stays as typed. None of a list price of zero.</summary>
    public static decimal Discount(decimal listPrice, decimal netPrice) =>
        listPrice == 0m ? 0m : Round((listPrice - netPrice) * 100m / listPrice, PercentDecimals);

    /// <summary>A price per one unit of a card as the price per another; each factor says how many base units its unit is.</summary>
    public static decimal PerUnit(decimal price, decimal fromFactor, decimal toFactor) => Round(price * toFactor / fromFactor, PriceDecimals);

    /// <summary>
    /// The discount a line is stored with. One left empty beside a list price is the percent of the two prices, so that the line says
    /// what the totals say. <see cref="CheckPrice"/> takes the triple whichever of its equations held.
    /// </summary>
    public static decimal? StoredDiscount(decimal? listPrice, decimal? discountPercent, decimal? netPrice) =>
        discountPercent ?? (listPrice is { } list && netPrice is { } net ? Discount(list, net) : null);

    /// <summary>
    /// Whether a line may stand with these prices; null when it may. The three must hold in one direction: the discount or the net
    /// price was typed and the other follows. No discount beside a list price is a discount of zero. Without a net price, as in a
    /// draft, each only has to be a number of its kind.
    /// </summary>
    public static QuotePriceProblem? CheckPrice(decimal? listPrice, decimal? discountPercent, decimal? netPrice)
    {
        if (listPrice is { } wrongList && !IsPrice(wrongList))
        {
            return new("listPrice", PriceMessage);
        }

        if (discountPercent is { } wrongDiscount && !IsPercent(wrongDiscount))
        {
            return new("discountPercent", "İskonto 0 ile 100 arasında, en çok iki ondalıklı bir sayı olmalı.");
        }

        if (discountPercent is not null && listPrice is null)
        {
            return new("discountPercent", "Liste fiyatı olmadan iskonto yazılamaz.");
        }

        if (netPrice is not { } net)
        {
            return null;
        }

        if (!IsPrice(net))
        {
            return new("netPrice", PriceMessage);
        }

        if (listPrice is not { } list)
        {
            return null;
        }

        var discount = discountPercent ?? 0m;
        return net > list ? new("netPrice", "Net fiyat liste fiyatından yüksek olamaz.")
            : net == Net(list, discount) || discount == Discount(list, net) ? null
            : new("discountPercent", "İskonto, liste fiyatı ve net fiyatla uyuşmuyor.");
    }

    /// <summary>Whether the amounts of a line fit; the prices have passed <see cref="CheckPrice"/> and the quantity its limit.</summary>
    public static QuotePriceProblem? CheckAmount(decimal quantity, decimal? listPrice, decimal? netPrice) =>
        netPrice is { } net && LineAmount(quantity, net) > MaxAmount ? new("netPrice", AmountMessage)
        : listPrice is { } list && LineAmount(quantity, list) > MaxAmount ? new("listPrice", AmountMessage)
        : null;

    /// <summary>Whether it is a discount: 0 to 100 with at most two decimals.</summary>
    public static bool IsPercent(decimal percent) => percent is >= 0m and <= 100m && HasAtMost(percent, PercentDecimals);

    public static bool IsVatRate(decimal rate) => rate is >= 0m and <= MaxVatRate && HasAtMost(rate, PercentDecimals);

    /// <summary>Whether it is an exchange rate, with the limits an order takes.</summary>
    public static bool IsRate(decimal rate) => rate is > 0m and <= MaxRate && HasAtMost(rate, RateDecimals);

    /// <summary>Tutar: the quantity at the net price.</summary>
    public static decimal LineAmount(decimal quantity, decimal netPrice) => Round(quantity * netPrice, AmountDecimals);

    /// <summary>The quantity at the list price, or at the net price of a line without one.</summary>
    public static decimal LineGross(decimal quantity, decimal? listPrice, decimal netPrice) => LineAmount(quantity, listPrice ?? netPrice);

    /// <summary>The totals of every currency that has a priced line, in the order of <see cref="Currencies"/>.</summary>
    public static IReadOnlyList<QuoteCurrencyTotal> Totals(IEnumerable<QuoteAmountLine> lines)
    {
        var priced = lines.Where(l => !l.IsAlternative && l.NetPrice is not null).ToLookup(l => l.Currency);
        return [.. Currencies.Where(priced.Contains).Select(currency => TotalOf(currency, priced[currency]))];
    }

    /// <summary>The totals of a revision's lines as they are read.</summary>
    public static IReadOnlyList<QuoteCurrencyTotal> TotalsOf(IEnumerable<QuoteLineInfo> lines) =>
        Totals(lines.Select(l => new QuoteAmountLine(l.Quantity, l.ListPrice, l.NetPrice, l.Currency, l.VatRate)));

    /// <summary>Whether every total is an amount that fits.</summary>
    public static bool Fit(IEnumerable<QuoteCurrencyTotal> totals) => totals.All(t => t.Gross <= MaxAmount && t.Grand <= MaxAmount);

    /// <summary>
    /// The grand totals together in TL, rounded once. Null when a foreign currency of the quote has no rate, and when there is none.
    /// </summary>
    public static QuoteTlEquivalent? TlEquivalent(IReadOnlyList<QuoteCurrencyTotal> totals, decimal? usdRate, decimal? eurRate)
    {
        var (sum, rates) = (0m, new List<QuoteInfoRate>());
        foreach (var total in totals)
        {
            if (total.Currency == Lira)
            {
                sum += total.Grand;
                continue;
            }

            if ((total.Currency == "USD" ? usdRate : eurRate) is not { } rate)
            {
                return null;
            }

            sum += total.Grand * rate;
            rates.Add(new(total.Currency, rate));
        }

        return rates.Count == 0 ? null : new(Round(sum, AmountDecimals), rates);
    }

    private static QuoteCurrencyTotal TotalOf(string currency, IEnumerable<QuoteAmountLine> lines)
    {
        var amounts = lines.Select(l => (l.VatRate, Amount: LineAmount(l.Quantity, l.NetPrice!.Value), Gross: LineGross(l.Quantity, l.ListPrice, l.NetPrice.Value))).ToList();
        var (gross, sum) = (amounts.Sum(a => a.Gross), amounts.Sum(a => a.Amount));
        List<QuoteVat> vat =
        [
            .. amounts.GroupBy(a => a.VatRate).OrderBy(g => g.Key).Select(g =>
            {
                var part = g.Sum(a => a.Amount);
                return new QuoteVat(g.Key, part, Round(part * g.Key / 100m, AmountDecimals));
            }),
        ];
        return new(currency, gross, gross - sum, sum, vat, sum + vat.Sum(v => v.Amount));
    }

    private static bool IsPrice(decimal price) => price is >= 0m and <= MaxPrice && HasAtMost(price, PriceDecimals);

    private static bool HasAtMost(decimal number, int decimals) => decimal.Round(number, decimals) == number;

    private static decimal Round(decimal number, int decimals) => decimal.Round(number, decimals, MidpointRounding.AwayFromZero);
}
