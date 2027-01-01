using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>
/// What a main line and an alternative of the quote editor share: the card or free text, the prices, the currency and the KDV.
/// A price is worked out only when the user changes a number, so a line that was only loaded stays as it is stored. The messages
/// of a refused save live on the line itself: it takes them along when it moves, and each goes with the next change of its box.
/// </summary>
public class QuoteOfferModel
{
    private static readonly string[] priceFields = ["listPrice", "discountPercent", "netPrice"];

    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);

    public QuoteOfferModel(string currency, decimal? vatRate) => (Currency, VatRate) = (currency, vatRate);

    protected QuoteOfferModel(QuoteLineInfo line)
        : this(line.Currency, OperationTexts.Plain(line.VatRate))
    {
        (ProductId, Code, Description, BrandName, DeliveryNote, CardIsPassive) =
            (line.ProductId, line.Code, line.Description, line.BrandName, line.DeliveryNote, line.CardIsPassive);
        (ListPrice, DiscountPercent, NetPrice) =
            (OperationTexts.Plain(line.ListPrice), OperationTexts.Plain(line.DiscountPercent), OperationTexts.Plain(line.NetPrice));
    }

    /// <summary>Null for free text.</summary>
    public Guid? ProductId { get; private set; }

    /// <summary>The card itself; null until it was read, and for free text.</summary>
    public QuoteCard? Card { get; private set; }

    public bool CardIsPassive { get; private set; }

    public string? Code { get; set => Set(ref field, value, "code"); }

    public string? Description { get; set => Set(ref field, value, "description"); }

    public string? BrandName { get; set => Set(ref field, value, "brandName"); }

    public string? DeliveryNote { get; set => Set(ref field, value, "deliveryNote"); }

    public string Currency { get; set => Set(ref field, value, "currency"); }

    public decimal? VatRate { get; set => Set(ref field, value, "vatRate"); }

    public decimal? ListPrice { get; private set; }

    public decimal? DiscountPercent { get; private set; }

    public decimal? NetPrice { get; private set; }

    /// <summary>What is wrong with the three prices as they stand.</summary>
    public QuotePriceProblem? PriceProblem => QuoteMath.CheckPrice(ListPrice, DiscountPercent, NetPrice);

    public bool HasErrors => errors.Count > 0;

    public static QuoteOfferModel AlternativeOf(QuoteLineInfo line) => new(line);

    public string? ErrorOf(string field) => errors.GetValueOrDefault(field) ?? (PriceProblem is { } problem && problem.Field == field ? problem.Message : null);

    public void SetError(string field, string message) => errors[field] = message;

    public void ClearError(string field) => errors.Remove(field);

    public void ClearErrors() => errors.Clear();

    /// <summary>
    /// A typed list price keeps the percent, and the net price follows. Where a net price was typed first and no percent says how it
    /// came about, that price stands and the percent follows.
    /// </summary>
    public void SetListPrice(decimal? price)
    {
        if (price == ListPrice)
        {
            return;
        }

        var netWasTyped = DiscountPercent is null && NetPrice is { } net && (ListPrice is not { } before || net > before);
        (ListPrice, DiscountPercent) = (price, price is null ? null : DiscountPercent);
        if (netWasTyped)
        {
            FollowNetPrice();
        }
        else
        {
            FollowDiscount();
        }

        PricesChanged();
    }

    /// <summary>A typed percent changes the net price; an emptied one is no discount.</summary>
    public void SetDiscount(decimal? percent)
    {
        if (percent == DiscountPercent)
        {
            return;
        }

        DiscountPercent = percent;
        FollowDiscount();
        PricesChanged();
    }

    /// <summary>A typed net price stays as it is and changes the percent.</summary>
    public void SetNetPrice(decimal? price)
    {
        if (price == NetPrice)
        {
            return;
        }

        NetPrice = price;
        if (price is not null)
        {
            FollowNetPrice();
        }

        PricesChanged();
    }

    /// <summary>Tutar at the quantity of the line; null while a number of it is missing or wrong.</summary>
    public decimal? Amount(decimal? quantity) =>
        quantity is { } count && StockQuantityRules.Check(count) is null && NetPrice is { } net && PriceProblem is null
        && QuoteMath.CheckAmount(count, ListPrice, net) is null
            ? QuoteMath.LineAmount(count, net)
            : null;

    /// <summary>The card of a line that was loaded; its text and prices stay as the quote says.</summary>
    public void Know(QuoteCard card) => (Card, CardIsPassive) = (card, !card.IsActive);

    /// <summary>
    /// Puts a card on the line: its texts, its list price per <paramref name="unit"/> and that price's currency; without one the
    /// currency of the line stays.
    /// </summary>
    public void Take(QuoteCard card, Guid? unit)
    {
        Know(card);
        (ProductId, Code, Description, BrandName) = (card.Id, card.Code, card.Description, card.BrandName);
        if (card.PriceFor(unit) is { } price)
        {
            Currency = card.Currency ?? Currency;
            StartAt(price, discount: null);
        }
    }

    /// <summary>The unit of the line is another one: what a price says per unit follows, the percent stays.</summary>
    internal void Reprice(Guid? before, Guid? now)
    {
        if (Card is not { } card || card.FactorOf(before) is not { } from || card.FactorOf(now) is not { } to || from == to || PriceProblem is not null)
        {
            return;
        }

        if (ListPrice is { } list)
        {
            // The card's own price is taken anew, so changing the unit there and back loses no decimals.
            SetListPrice(card.Currency == Currency && list == card.PriceFor(before) ? card.PriceFor(now) : QuoteMath.PerUnit(list, from, to));
        }
        else if (NetPrice is { } net)
        {
            SetNetPrice(QuoteMath.PerUnit(net, from, to));
        }
    }

    /// <summary>The numbers nobody can save, said before anything is sent. A net price may be missing in a draft.</summary>
    internal virtual void Check()
    {
        if (string.IsNullOrWhiteSpace(Description))
        {
            SetError("description", "Açıklamayı yazın.");
        }

        if (VatRate is null)
        {
            SetError("vatRate", "KDV oranını yazın; KDV yoksa 0 yazın.");
        }

        if (PriceProblem is { } problem)
        {
            SetError(problem.Field, problem.Message);
        }
    }

    internal SaveQuoteAlternative ToAlternative() => new(
        ProductId, Description?.Trim() ?? string.Empty, Currency, OperationTexts.Plain(VatRate ?? 0m), OperationTexts.Plain(ListPrice), Discount, OperationTexts.Plain(NetPrice),
        Blank(DeliveryNote), OwnText(Code), OwnText(BrandName));

    /// <summary>The percent as it is stored, so the saved line and the sent one say the same.</summary>
    protected decimal? Discount => OperationTexts.Plain(QuoteMath.StoredDiscount(ListPrice, DiscountPercent, NetPrice));

    /// <summary>The code and the brand of a card are the card's: only free text sends its own.</summary>
    protected string? OwnText(string? text) => ProductId is null ? Blank(text) : null;

    internal static string? Blank(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    protected void Set<T>(ref T field, T value, string name)
    {
        field = value;
        errors.Remove(name);
    }

    /// <summary>The one place where a card's price enters a line, with the discount it starts at.</summary>
    private void StartAt(decimal listPrice, decimal? discount)
    {
        (ListPrice, DiscountPercent) = (listPrice, discount);
        FollowDiscount();
        PricesChanged();
    }

    private void FollowDiscount()
    {
        if (ListPrice is { } list && QuoteMath.CheckPrice(list, DiscountPercent, null) is null)
        {
            NetPrice = QuoteMath.Net(list, DiscountPercent ?? 0m);
        }
    }

    private void FollowNetPrice()
    {
        if (ListPrice is { } list && NetPrice is { } net)
        {
            // A net price above the list price has no percent; the line says so at its box.
            DiscountPercent = net >= 0m && net <= list && QuoteMath.CheckPrice(list, null, null) is null ? QuoteMath.Discount(list, net) : null;
        }
    }

    private void PricesChanged()
    {
        foreach (var field in priceFields)
        {
            errors.Remove(field);
        }
    }
}

/// <summary>A main line of the quote editor with its alternatives, which have its quantity and unit.</summary>
public sealed class QuoteLineModel : QuoteOfferModel
{
    public QuoteLineModel(string currency, decimal? vatRate)
        : base(currency, vatRate)
    {
    }

    public QuoteLineModel(QuoteLineInfo line)
        : base(line)
    {
        (Quantity, UnitId, UnitName) = (OperationTexts.Plain(line.Quantity), line.UnitId, line.UnitName);
        Alternatives = [.. line.Alternatives.Select(AlternativeOf)];
    }

    public decimal? Quantity { get; set => Set(ref field, value, "quantity"); }

    public Guid? UnitId { get; private set; }

    public string? UnitName { get; private set; }

    public List<QuoteOfferModel> Alternatives { get; } = [];

    /// <summary>The line of a card, in its base unit.</summary>
    public static QuoteLineModel Of(QuoteCard card, string currency, decimal? vatRate)
    {
        var line = new QuoteLineModel(currency, vatRate) { UnitId = card.Units[0].Id, UnitName = card.Units[0].Name };
        line.Take(card, line.UnitId);
        return line;
    }

    public void SetUnit(QuoteUnit unit)
    {
        var before = UnitId;
        (UnitId, UnitName) = (unit.Id, unit.Name);
        ClearError("unitId");
        foreach (var offer in Alternatives.Prepend(this))
        {
            offer.Reprice(before, unit.Id);
        }

        CheckUnits();
    }

    /// <summary>An alternative of a card: it starts with the KDV of this line, and with its currency when the card has no list price.</summary>
    public QuoteOfferModel AddAlternative(QuoteCard card)
    {
        var other = new QuoteOfferModel(Currency, VatRate);
        other.Take(card, UnitId);
        Alternatives.Add(other);
        return other;
    }

    public QuoteOfferModel AddAlternative(string text)
    {
        var other = new QuoteOfferModel(Currency, VatRate) { Description = text };
        Alternatives.Add(other);
        return other;
    }

    internal override void Check()
    {
        base.Check();
        if (Quantity is null)
        {
            SetError("quantity", "Miktarı yazın.");
        }

        if (UnitId is null)
        {
            SetError("unitId", "Birimi seçin.");
        }

        foreach (var other in Alternatives)
        {
            other.Check();
        }

        CheckUnits();
    }

    /// <summary>An alternative is offered in the unit of this line, so its card must have that unit.</summary>
    private void CheckUnits()
    {
        foreach (var other in Alternatives)
        {
            other.ClearError("productId");
            if (other.Card is { } card && UnitId is not null && card.FactorOf(UnitId) is null)
            {
                other.SetError("productId", $"Bu kart ana satırın birimini ({UnitName}) kullanmıyor.");
            }
        }
    }

    internal SaveQuoteLine ToLine() => new(
        ProductId, Description?.Trim() ?? string.Empty, OperationTexts.Plain(Quantity ?? 0m), UnitId ?? Guid.Empty, Currency, OperationTexts.Plain(VatRate ?? 0m),
        OperationTexts.Plain(ListPrice), Discount, OperationTexts.Plain(NetPrice), Blank(DeliveryNote), OwnText(Code), OwnText(BrandName),
        [.. Alternatives.Select(a => a.ToAlternative())]);
}
