using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>
/// What a main line and an alternative of the quote editor share: the card or free text, the prices, the currency and the KDV.
/// The messages of a refused save live on the line itself: it takes them along when it moves, and each goes with the next change of its box.
/// <para>
/// The rules of the three prices. What the boxes show is worked out from what is meant: a list price, and either a percent or a net
/// price that leads; the other one follows. They change only when the user changes a number, so a line that was only loaded stays as stored.
/// </para>
/// <list type="bullet">
/// <item>The net price leads when it was typed last, and is by hand. Another list price is a new net price at the same percent, but
/// a net price that was typed without a list price, or above it, stands.</item>
/// <item>The percent leads otherwise: one typed, by hand, or that of a rule of the customer. An emptied percent is no discount. One that is
/// the very percent of the net price that leads replaces nothing.</item>
/// <item>A number nobody can use stays in its box with its message and is no new price, nor is an emptied list price: what was meant
/// waits behind it and comes back with the next right number. A percent typed without a list price comes with that one.</item>
/// <item>An emptied net price is no price by hand: the percent leads, and the net price comes back with the next number. One that was typed
/// without a list price only covered the percent that was meant before: that one comes back, with its source.</item>
/// <item>"uygula" replaces the percent of a card that is not by hand, also behind an empty or wrong box, so that no percent of an earlier
/// customer's rule comes back. Choosing another customer changes nothing by itself.</item>
/// <item>Another unit carries the one that leads over exactly, always from the unit it was given in: there and back is the same price.</item>
/// <item>Another currency converts nothing: the numbers stay.</item>
/// </list>
/// </summary>
public class QuoteOfferModel
{
    private static readonly string[] priceFields = ["listPrice", "discountPercent", "netPrice"];

    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);

    /// <summary>The prices that are meant, whatever stands in the boxes. There is a net price whenever it leads.</summary>
    private Price? list;
    private decimal? percent;
    private Price? net;
    private bool netLeads;

    /// <summary>What stands in a box in the place of what is meant: nothing or no price, a percent that is none or lacks its list price, no price.</summary>
    private InBox? listBox;
    private decimal? percentBox;
    private decimal? netBox;

    /// <summary>The card was put on a line that had no unit yet: its price comes with the first one.</summary>
    private bool awaitsUnit;

    /// <summary>The prices are still those of another unit, and nobody could work them out.</summary>
    private bool unitUnknown;

    /// <summary>Where the percent comes from. By hand, no filling in touches the prices any more.</summary>
    private (DiscountSource Source, string? Text) origin;

    /// <summary>The percent that was meant, and where it came from, when a net price was typed without a list price; of use while that one stands alone.</summary>
    private (decimal? Percent, (DiscountSource Source, string? Text) Origin) covered;

    /// <summary>The discount that comes with the price of the card, also when that waits for the first unit.</summary>
    private QuoteCardDiscount? waiting;

    public QuoteOfferModel(string currency, decimal? vatRate, Guid? unitId = null) => (Currency, VatRate, UnitId) = (currency, vatRate, unitId);

    protected QuoteOfferModel(QuoteLineInfo line)
        : this(line.Currency, OperationTexts.Plain(line.VatRate), line.UnitId)
    {
        (ProductId, Code, Description, BrandName, DeliveryNote, CardIsPassive) =
            (line.ProductId, line.Code, line.Description, line.BrandName, line.DeliveryNote, line.CardIsPassive);
        (OrderProductId, OrderProductCode) = (line.OrderProductId, line.OrderProductCode);
        (list, percent, net) = (Given(OperationTexts.Plain(line.ListPrice)), OperationTexts.Plain(line.DiscountPercent), Given(OperationTexts.Plain(line.NetPrice)));
        netLeads = net is { } stored && (list is not { } beside || stored.Now != QuoteMath.Net(beside.Now, percent ?? 0m));
        // A discount nobody says the source of was written before there were any: it is as good as typed.
        origin = line.DiscountSource == DiscountSource.None && (percent is > 0m || netLeads) ? (DiscountSource.Manual, null) : (line.DiscountSource, line.DiscountSourceText);
    }

    /// <summary>A price per the unit of the line now, and as it was given: another unit is always worked out from that, never from the last result.</summary>
    private readonly record struct Price(decimal Now, decimal Given, Guid? Unit);

    private readonly record struct InBox(decimal? Number);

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

    public decimal? ListPrice => listBox is { } shown ? shown.Number : list?.Now;

    public decimal? DiscountPercent => percentBox ?? (ListPrice is null ? null : percent);

    public decimal? NetPrice => netBox ?? net?.Now;

    /// <summary>Without a list price there is no discount to say it of.</summary>
    public DiscountSource DiscountSource => ListPrice is null ? DiscountSource.None : percentBox is null ? origin.Source : DiscountSource.Manual;

    /// <summary>"Marka: SKF"; null without a rule.</summary>
    public string? DiscountSourceText => ListPrice is null || percentBox is not null ? null : origin.Text;

    /// <summary>The user wrote the discount or the net price: "uygula" leaves it alone.</summary>
    public bool IsByHand => origin.Source == DiscountSource.Manual || (percentBox is { } typed && QuoteMath.IsPercent(typed));

    /// <summary>The discount of the customer stands ready and comes with the list price, which is missing.</summary>
    public bool DiscountWaits => ListPrice is null && !IsByHand && origin.Source != DiscountSource.None;

    /// <summary>The net price leads and there is no list price it was typed beside.</summary>
    private bool NetStandsAlone => netLeads && list is null;

    /// <summary>A list price stands in its box that a net price can be worked out from.</summary>
    private bool HasList => listBox is null && list is { } meant && IsPrice(meant.Now);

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

    /// <summary>The user typed a list price, or emptied its box.</summary>
    public void SetListPrice(decimal? price)
    {
        if (price == ListPrice)
        {
            return;
        }

        awaitsUnit &= price is null;
        if (price is { } typed && IsPrice(typed))
        {
            PriceTyped();
            var same = list?.Now == typed;
            netLeads &= same || list is not { } before || net?.Now > before.Now;
            (list, listBox) = (same ? list : Given(typed), null);
            if (!netLeads)
            {
                FollowPercent();
            }
            else
            {
                // Also for the same list price: in another unit than before, the two rounded prices may have another percent.
                (percent, origin) = (PercentOfNet(), (DiscountSource.Manual, null));
            }

            TakeWaitingPercent();
        }
        else
        {
            listBox = new(price);
        }

        PricesChanged();
    }

    /// <summary>The user typed a percent, or emptied its box.</summary>
    public void SetDiscount(decimal? typed)
    {
        if (typed == DiscountPercent)
        {
            return;
        }

        if (typed is { } number && !(HasList && QuoteMath.IsPercent(number)))
        {
            percentBox = typed;
        }
        else if (typed is null && (ListPrice is null || percent is null))
        {
            percentBox = null; // nothing was meant before the number that is taken out now
        }
        else
        {
            PriceTyped();
            TypePercent(typed);
        }

        PricesChanged();
    }

    /// <summary>The user typed a net price, or emptied its box.</summary>
    public void SetNetPrice(decimal? price)
    {
        if (price == NetPrice)
        {
            return;
        }

        if (price is not { } typed)
        {
            (percent, origin) = NetStandsAlone ? covered : (percent, origin);
            (net, netBox, netLeads) = (null, null, false);
        }
        else if (!IsPrice(typed))
        {
            netBox = price;
        }
        else
        {
            PriceTyped();
            covered = percentBox is { } waits && QuoteMath.IsPercent(waits) ? (waits, (DiscountSource.Manual, null))
                : NetStandsAlone ? covered
                : (percent, origin);
            (net, netBox, percentBox, netLeads, awaitsUnit, origin) = (Given(typed), null, null, true, false, (DiscountSource.Manual, null));
            list = listBox is null ? list : null;
            percent = HasList ? PercentOfNet() : null;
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
        (awaitsUnit, waiting, percentBox, covered) = (UnitId is null && card.ListPrice is not null, discount, null, default);
        if (!TakeCardPrice() && !netLeads)
        {
            // Before the first unit the discount stands ready already: the user may type a list price first.
            (percent, origin) = awaitsUnit ? Filled(discount) : (percent, default);
        }
    }

    /// <summary>
    /// "Müşteri iskontosunu uygula": gives the line of a card the discount of the customer in the place of the one it has; null takes
    /// that away. One by hand stays; when it is a net price that covers the discount of a rule, the new one is covered in its place. Without
    /// a list price, or with a wrong one, it comes with the price typed next. True when a number of the line changed.
    /// </summary>
    public bool Apply(QuoteCardDiscount? discount)
    {
        if (ProductId is null || origin.Source == DiscountSource.Manual)
        {
            if (ProductId is not null && covered.Origin.Source != DiscountSource.Manual)
            {
                covered = Filled(discount);
            }

            return false;
        }

        var before = (DiscountPercent ?? 0m, NetPrice);
        waiting = discount;
        FillIn(discount);
        if (percentBox is { } wrong && !QuoteMath.IsPercent(wrong))
        {
            percentBox = null;
            ClearError("discountPercent");
        }

        if (!HasList)
        {
            return false;
        }

        netBox = null;
        FollowPercent();
        PricesChanged();
        return before != (DiscountPercent ?? 0m, NetPrice);
    }

    /// <summary>A line of free text is no longer ordered as a card.</summary>
    public void Untie()
    {
        (OrderProductId, OrderProductCode) = (null, null);
        ClearError("orderProductId");
    }

    /// <summary>The unit of the line is another one: the prices that are meant go along, and a wrong number stays as it was typed.</summary>
    /// <param name="unit">The new unit.</param>
    /// <param name="main">The card of the main line, whose units say what free text under it is counted in.</param>
    internal void MoveTo(Guid unit, QuoteCard? main)
    {
        (UnitId, unitUnknown) = (unit, false);
        if (!awaitsUnit || !TakeCardPrice())
        {
            var (movedList, movedNet) = (Moved(list, main, isList: true), Moved(net, main, isList: false));
            if ((list is not null && movedList is null) || (net is not null && movedNet is null))
            {
                unitUnknown = true;
                return;
            }

            // Without its list price in the box a net price goes along by itself, also one that was worked out.
            (list, net) = (movedList, movedNet);
            if (netLeads && HasList)
            {
                percent = PercentOfNet();
            }
            else if (!netLeads && net is not null)
            {
                FollowPercent();
            }
        }

        TakeWaitingPercent();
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

    private static bool IsPrice(decimal price) => QuoteMath.CheckPrice(price, null, null) is null;

    private Price? Given(decimal? price) => price is { } said ? new(said, said, UnitId) : null;

    /// <summary>A price per the unit of the line now; null when no card says how the two units compare.</summary>
    private Price? Moved(Price? price, QuoteCard? main, bool isList)
    {
        if (price is not { } said)
        {
            return null;
        }

        // A price typed before there was a unit is a price per the first one.
        if (said.Unit is null || said.Unit == UnitId)
        {
            return said with { Now = said.Given, Unit = UnitId };
        }

        if (isList && Card is { } own && own.Currency == Currency && said.Given == own.PriceFor(said.Unit) && own.PriceFor(UnitId) is { } listed)
        {
            return said with { Now = listed };
        }

        // A card that was not read says nothing; its main line's is not asked in its place.
        var card = Knows(Card, said.Unit) ? Card : ProductId is null || Card is not null ? main : null;
        return Knows(card, said.Unit) ? said with { Now = QuoteMath.PerUnit(said.Given, card!.FactorOf(said.Unit)!.Value, card.FactorOf(UnitId)!.Value) } : null;
    }

    private bool Knows(QuoteCard? card, Guid? unit) => card?.FactorOf(unit) is not null && card.FactorOf(UnitId) is not null;

    /// <summary>The list price of the card per the unit of the line, in its currency, with the discount of the customer.</summary>
    private bool TakeCardPrice()
    {
        if (Card?.PriceFor(UnitId) is not { } price)
        {
            return false;
        }

        Currency = Card.Currency ?? Currency;
        (list, listBox, netBox, awaitsUnit, unitUnknown) = (Given(price), null, null, false, false);
        FillIn(waiting);
        FollowPercent();
        PricesChanged();
        return true;
    }

    /// <summary>Nobody typed this percent: the line is not one by hand.</summary>
    private void FillIn(QuoteCardDiscount? discount) => ((percent, origin), netLeads) = (Filled(discount), false);

    private static (decimal? Percent, (DiscountSource Source, string? Text) Origin) Filled(QuoteCardDiscount? discount) =>
        (OperationTexts.Plain(discount?.Percent), (discount?.Source ?? DiscountSource.None, discount?.SourceText));

    /// <summary>The percent leads from now on, unless it is the very percent of the net price that leads: that one stands to the last digit.</summary>
    private void TypePercent(decimal? typed)
    {
        netLeads &= typed == percent;
        (percent, percentBox, netBox, origin) = (typed, null, HasList ? null : netBox, (DiscountSource.Manual, null));
        if (!netLeads)
        {
            FollowPercent();
        }
    }

    /// <summary>A percent typed while there was no list price comes with it.</summary>
    private void TakeWaitingPercent()
    {
        if (HasList && percentBox is { } typed && QuoteMath.IsPercent(typed))
        {
            TypePercent(typed);
        }
    }

    private void FollowPercent()
    {
        if (HasList && list is { } meant)
        {
            // While nobody knows the unit of the list price, the net price is per that one too.
            net = new(QuoteMath.Net(meant.Now, percent ?? 0m), QuoteMath.Net(unitUnknown ? meant.Given : meant.Now, percent ?? 0m), unitUnknown ? meant.Unit : UnitId);
        }
    }

    /// <summary>A net price above the list price has no percent; the line says so at its box.</summary>
    private decimal? PercentOfNet() => list is { } meant && net is { } led && led.Now <= meant.Now ? QuoteMath.Discount(meant.Now, led.Now) : null;

    /// <summary>The user gives a number: the prices beside it are meant as they stand, per the unit of the line now.</summary>
    private void PriceTyped()
    {
        if (unitUnknown)
        {
            (list, net, unitUnknown) = (Given(list?.Now), Given(net?.Now), false);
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
