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

    /// <summary>
    /// The list price and the net price as they were last typed, loaded or taken from the card, each with its unit. Another unit is
    /// always worked out from these and never from the last result: there and back gives the same price.
    /// </summary>
    private PriceIn? listGiven;
    private PriceIn? netGiven;

    /// <summary>Of the two the user types, the net price leads and the percent follows; otherwise the other way round.</summary>
    private bool netLeads;

    /// <summary>
    /// The discount of a list price that was taken out: it comes back with the next one unless another number was typed since. With the
    /// same list price a net price that led comes back too, for its rounded percent would give another one.
    /// </summary>
    private (decimal? Percent, bool Kept, PriceIn? List, PriceIn? Net) discountBefore;

    /// <summary>The card was put on a line that had no unit yet: its price comes with the first one.</summary>
    private bool awaitsUnit;

    /// <summary>The prices are still those of another unit, and nobody could work them out.</summary>
    private bool unitUnknown;

    /// <summary>Where the discount comes from. Typed by hand, no filling in touches the prices any more.</summary>
    private (DiscountSource Source, string? Text) origin;

    /// <summary>The discount that comes with the price of the card once there is a unit.</summary>
    private QuoteCardDiscount? waiting;

    public QuoteOfferModel(string currency, decimal? vatRate, Guid? unitId = null) => (Currency, VatRate, UnitId) = (currency, vatRate, unitId);

    protected QuoteOfferModel(QuoteLineInfo line)
        : this(line.Currency, OperationTexts.Plain(line.VatRate), line.UnitId)
    {
        (ProductId, Code, Description, BrandName, DeliveryNote, CardIsPassive) =
            (line.ProductId, line.Code, line.Description, line.BrandName, line.DeliveryNote, line.CardIsPassive);
        (OrderProductId, OrderProductCode) = (line.OrderProductId, line.OrderProductCode);
        (ListPrice, DiscountPercent, NetPrice) =
            (OperationTexts.Plain(line.ListPrice), OperationTexts.Plain(line.DiscountPercent), OperationTexts.Plain(line.NetPrice));
        (listGiven, netGiven) = (Given(ListPrice), Given(NetPrice));
        netLeads = ListPrice is { } list && NetPrice is { } net && net != QuoteMath.Net(list, DiscountPercent ?? 0m);
        // A discount nobody says the source of was written before there were any: it is as good as typed.
        origin = line.DiscountSource == DiscountSource.None && (DiscountPercent is > 0m || netLeads) ? (DiscountSource.Manual, null) : (line.DiscountSource, line.DiscountSourceText);
    }

    private readonly record struct PriceIn(decimal Price, Guid? Unit);

    /// <summary>Null for free text.</summary>
    public Guid? ProductId { get; private set; }

    /// <summary>The card a line of free text is ordered as. It is sent back as it was read: without it the save would untie the line.</summary>
    public Guid? OrderProductId { get; private set; }

    public string? OrderProductCode { get; private set; }

    /// <summary>The card itself; null until it was read, and for free text.</summary>
    public QuoteCard? Card { get; private set; }

    public bool CardIsPassive { get; private set; }

    /// <summary>The unit the prices are for; of an alternative the main line's.</summary>
    public Guid? UnitId { get; private set; }

    public string? Code { get; set => Set(ref field, value, "code"); }

    public string? Description { get; set => Set(ref field, value, "description"); }

    public string? BrandName { get; set => Set(ref field, value, "brandName"); }

    public string? DeliveryNote { get; set => Set(ref field, value, "deliveryNote"); }

    public string Currency { get; set => Set(ref field, value, "currency"); }

    public decimal? VatRate { get; set => Set(ref field, value, "vatRate"); }

    public decimal? ListPrice { get; private set; }

    public decimal? DiscountPercent { get; private set; }

    public decimal? NetPrice { get; private set; }

    /// <summary>Without a list price there is no discount to say it of.</summary>
    public DiscountSource DiscountSource => ListPrice is null ? DiscountSource.None : origin.Source;

    /// <summary>"Marka: SKF"; null without a rule.</summary>
    public string? DiscountSourceText => ListPrice is null ? null : origin.Text;

    /// <summary>The discount of the customer stands ready and comes with the list price, which is missing.</summary>
    public bool DiscountWaits => ListPrice is null && origin.Source is not (DiscountSource.None or DiscountSource.Manual);

    /// <summary>What is wrong with the three prices as they stand.</summary>
    public QuotePriceProblem? PriceProblem => QuoteMath.CheckPrice(ListPrice, DiscountPercent, NetPrice);

    /// <summary>Said beside the prices until one is typed; it stops no save, for the user may mean them as they stand.</summary>
    public string? PriceWarning => !unitUnknown ? null
        : ProductId is not null && Card is null ? "Kart okunamadı; fiyatı yeni birime göre kontrol edin." : "Fiyatı yeni birime göre kontrol edin.";

    public bool HasErrors => errors.Count > 0;

    public static QuoteOfferModel AlternativeOf(QuoteLineInfo line) => new(line);

    public string? ErrorOf(string field) => errors.GetValueOrDefault(field) ?? (PriceProblem is { } problem && problem.Field == field ? problem.Message : null);

    public void SetError(string field, string message) => errors[field] = message;

    public void ClearError(string field) => errors.Remove(field);

    public void ClearErrors() => errors.Clear();

    /// <summary>
    /// The user typed a list price: it keeps the percent and the net price follows, also after a moment without one. Where a net price
    /// was typed first and no percent says how it came about, that price stands and the percent follows.
    /// </summary>
    public void SetListPrice(decimal? price)
    {
        if (price == ListPrice)
        {
            return;
        }

        var before = ListPrice;
        PriceTyped();
        (ListPrice, listGiven) = (price, Given(price));
        awaitsUnit &= price is null;
        if (price is null)
        {
            discountBefore = (DiscountPercent, Kept: !netLeads || NetPrice is not { } stood || stood <= before, Given(before), netLeads ? netGiven : null);
            DiscountPercent = null;
        }
        else if (discountBefore.Kept)
        {
            netLeads = discountBefore.Net is not null && discountBefore.List == listGiven;
            (DiscountPercent, discountBefore) = (discountBefore.Percent, default);
            if (!netLeads)
            {
                FollowDiscount();
            }
        }
        else
        {
            netLeads = DiscountPercent is null && NetPrice is { } net && (before is null || (netLeads && net > before));
            origin = netLeads ? (DiscountSource.Manual, null) : origin;
            Follow();
        }

        PricesChanged();
    }

    /// <summary>The user typed a percent: the net price follows; an emptied one is no discount.</summary>
    public void SetDiscount(decimal? percent)
    {
        if (percent == DiscountPercent)
        {
            return;
        }

        PriceTyped();
        (DiscountPercent, netLeads, discountBefore, origin) = (percent, false, default, (DiscountSource.Manual, null));
        FollowDiscount();
        PricesChanged();
    }

    /// <summary>The user typed a net price: it stays as it is and the percent follows.</summary>
    public void SetNetPrice(decimal? price)
    {
        if (price == NetPrice)
        {
            return;
        }

        PriceTyped();
        (NetPrice, netGiven, netLeads, origin) = (price, Given(price), price is not null, (DiscountSource.Manual, null));
        if (netLeads)
        {
            (awaitsUnit, discountBefore) = (false, default);
            FollowNetPrice();
        }
        else
        {
            discountBefore.Net = null;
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
    /// Puts a card on the line: its texts, its list price per unit of the line and that price's currency; without one the currency of
    /// the line stays. The card it was to be ordered as goes: the line has its own now.
    /// </summary>
    /// <param name="card">The card.</param>
    /// <param name="discount">What the customer gets on it; null for none.</param>
    public void Take(QuoteCard card, QuoteCardDiscount? discount = null)
    {
        Know(card);
        Untie();
        (ProductId, Code, Description, BrandName) = (card.Id, card.Code, card.Description, card.BrandName);
        (awaitsUnit, waiting, origin) = (UnitId is null && card.ListPrice is not null, discount, default);
        TakeCardPrice();
    }

    /// <summary>
    /// The one place a line starts at a list price with a discount, or with none: a card that is put on it, and "Müşteri iskontosunu
    /// uygula". Nobody typed these numbers, so the line is not one written by hand afterwards.
    /// </summary>
    public void StartAt(decimal listPrice, QuoteCardDiscount? discount)
    {
        if (listPrice != ListPrice)
        {
            (ListPrice, listGiven) = (listPrice, Given(listPrice));
        }

        (DiscountPercent, origin) = (OperationTexts.Plain(discount?.Percent), (discount?.Source ?? DiscountSource.None, discount?.SourceText));
        (netLeads, awaitsUnit, discountBefore) = (false, false, default);
        FollowDiscount();
        PricesChanged();
    }

    /// <summary>
    /// Gives the line of a card the discount of the customer in the place of the one it has; null takes that away. One written by
    /// hand stays. Without a list price, or with a wrong one, it comes with the price typed next. True when a number of the line changed.
    /// </summary>
    public bool Apply(QuoteCardDiscount? discount)
    {
        if (ProductId is null || origin.Source == DiscountSource.Manual)
        {
            return false;
        }

        waiting = discount;
        if (ListPrice is not { } list)
        {
            // A net price that was written without a list price is no result of a discount: it stands.
            if (discountBefore.Kept || NetPrice is null)
            {
                discountBefore = (OperationTexts.Plain(discount?.Percent), true, null, null);
                origin = (discount?.Source ?? DiscountSource.None, discount?.SourceText);
            }

            return false;
        }

        var before = (DiscountPercent ?? 0m, NetPrice);
        StartAt(list, discount);
        return before != (DiscountPercent ?? 0m, NetPrice);
    }

    /// <summary>A line of free text is no longer ordered as a card.</summary>
    public void Untie()
    {
        (OrderProductId, OrderProductCode) = (null, null);
        ClearError("orderProductId");
    }

    /// <summary>
    /// The unit of the line is another one: the prices follow from what was given. The one that leads is carried over exactly.
    /// </summary>
    /// <param name="unit">The new unit.</param>
    /// <param name="main">The card of the main line, whose units say what free text under it is counted in.</param>
    internal void MoveTo(Guid unit, QuoteCard? main)
    {
        (UnitId, unitUnknown) = (unit, false);
        if (awaitsUnit)
        {
            var typed = (DiscountPercent, origin);
            if (TakeCardPrice())
            {
                if (typed.origin.Source == DiscountSource.Manual)
                {
                    (DiscountPercent, origin) = typed;
                    FollowDiscount();
                }

                return;
            }
        }

        // A price typed before there was a unit is a price per the first one.
        (listGiven, netGiven) = (Here(listGiven), Here(netGiven));
        var netStands = netLeads || ListPrice is null;
        var (list, net) = (PriceNow(listGiven, main, isList: true), PriceNow(netGiven, main, isList: false));
        // A percent or a list price nobody can use gives no net price: then the one that stands goes along.
        var follows = !netStands && QuoteMath.CheckPrice(list, DiscountPercent, null) is null;
        if ((listGiven is not null && list is null) || (!follows && netGiven is not null && net is null))
        {
            unitUnknown = true;
            return;
        }

        ListPrice = list;
        if (!follows)
        {
            NetPrice = net;
            if (netStands)
            {
                FollowNetPrice();
            }
        }
        else if (NetPrice is not null)
        {
            FollowDiscount();
        }

        PricesChanged();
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
        Blank(DeliveryNote), OwnText(Code), OwnText(BrandName), OrderProductId: OrderProductId,
        DiscountSource: DiscountSource, DiscountSourceText: DiscountSourceText);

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

    private PriceIn? Given(decimal? price) => price is { } said ? new(said, UnitId) : null;

    private PriceIn? Here(PriceIn? given) => given is { Unit: null } some ? some with { Unit = UnitId } : given;

    /// <summary>What was given, per the unit of the line now; null when no card says how the two units compare.</summary>
    private decimal? PriceNow(PriceIn? given, QuoteCard? main, bool isList)
    {
        // A number that is no price at all stays as typed beside its message.
        if (given is not { } said || said.Unit == UnitId || QuoteMath.CheckPrice(said.Price, null, null) is not null)
        {
            return given?.Price;
        }

        if (isList && Card is { } own && own.Currency == Currency && said.Price == own.PriceFor(said.Unit) && own.PriceFor(UnitId) is { } listed)
        {
            return listed;
        }

        // A card that was not read says nothing; its main line's is not asked in its place.
        var card = Knows(Card, said.Unit) ? Card : ProductId is null || Card is not null ? main : null;
        return Knows(card, said.Unit) ? QuoteMath.PerUnit(said.Price, card!.FactorOf(said.Unit)!.Value, card.FactorOf(UnitId)!.Value) : null;
    }

    private bool Knows(QuoteCard? card, Guid? unit) => card?.FactorOf(unit) is not null && card.FactorOf(UnitId) is not null;

    /// <summary>The list price of the card per the unit of the line, in its currency, with the discount of the customer.</summary>
    private bool TakeCardPrice()
    {
        if (Card?.PriceFor(UnitId) is not { } price)
        {
            return false;
        }

        PriceTyped();
        Currency = Card.Currency ?? Currency;
        (ListPrice, listGiven) = (price, Given(price));
        StartAt(price, waiting);
        return true;
    }

    private void Follow()
    {
        if (netLeads)
        {
            FollowNetPrice();
        }
        else
        {
            FollowDiscount();
        }
    }

    private void FollowDiscount()
    {
        if (ListPrice is { } list && QuoteMath.CheckPrice(list, DiscountPercent, null) is null)
        {
            NetPrice = QuoteMath.Net(list, DiscountPercent ?? 0m);
            netGiven = Given(NetPrice);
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

    /// <summary>The user gives a number: the prices beside it are meant as they stand, per the unit of the line now.</summary>
    private void PriceTyped()
    {
        if (unitUnknown)
        {
            (listGiven, netGiven, unitUnknown) = (Given(ListPrice), Given(NetPrice), false);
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
    public QuoteLineModel(string currency, decimal? vatRate, QuoteUnit? unit = null)
        : base(currency, vatRate, unit?.Id) => UnitName = unit?.Name;

    public QuoteLineModel(QuoteLineInfo line)
        : base(line)
    {
        (Quantity, UnitName) = (OperationTexts.Plain(line.Quantity), line.UnitName);
        Alternatives = [.. line.Alternatives.Select(AlternativeOf)];
    }

    public decimal? Quantity
    {
        get;
        set
        {
            Set(ref field, value, "quantity");
            CheckCards();
        }
    }

    public string? UnitName { get; private set; }

    public List<QuoteOfferModel> Alternatives { get; } = [];

    /// <summary>The line of a card, in its base unit.</summary>
    public static QuoteLineModel Of(QuoteCard card, string currency, decimal? vatRate, QuoteCardDiscount? discount = null)
    {
        var line = new QuoteLineModel(currency, vatRate, card.Units[0]);
        line.Take(card, discount);
        return line;
    }

    public void SetUnit(QuoteUnit unit)
    {
        UnitName = unit.Name;
        ClearError("unitId");
        foreach (var offer in Alternatives.Prepend(this))
        {
            offer.MoveTo(unit.Id, Card);
        }

        CheckCards();
    }

    /// <summary>An alternative of a card: it starts with the KDV of this line, and with its currency when the card has no list price.</summary>
    public QuoteOfferModel AddAlternative(QuoteCard card, QuoteCardDiscount? discount = null)
    {
        var other = new QuoteOfferModel(Currency, VatRate, UnitId);
        other.Take(card, discount);
        Alternatives.Add(other);
        return other;
    }

    public QuoteOfferModel AddAlternative(string text)
    {
        var other = new QuoteOfferModel(Currency, VatRate, UnitId) { Description = text };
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

        CheckCards();
    }

    /// <summary>
    /// What was said about a card was about the quantity and the unit before. An alternative is offered in the unit of this line, so its
    /// card must have that unit.
    /// </summary>
    private void CheckCards()
    {
        ClearError("orderProductId");
        foreach (var other in Alternatives)
        {
            other.ClearError("productId");
            other.ClearError("orderProductId");
            if (other.Card is { } card && UnitId is not null && card.FactorOf(UnitId) is null)
            {
                other.SetError("productId", $"Bu kart ana satırın birimini ({UnitName}) kullanmıyor.");
            }
        }
    }

    internal SaveQuoteLine ToLine() => new(
        ProductId, Description?.Trim() ?? string.Empty, OperationTexts.Plain(Quantity ?? 0m), UnitId ?? Guid.Empty, Currency, OperationTexts.Plain(VatRate ?? 0m),
        OperationTexts.Plain(ListPrice), Discount, OperationTexts.Plain(NetPrice), Blank(DeliveryNote), OwnText(Code), OwnText(BrandName),
        [.. Alternatives.Select(a => a.ToAlternative())], OrderProductId, DiscountSource, DiscountSourceText);
}
