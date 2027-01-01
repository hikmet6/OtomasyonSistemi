using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Identity;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.Web.Ui.Crm;

/// <summary>The whole form of the quote editor: its head and its lines, what they come to and what is sent.</summary>
public sealed class QuoteDraftModel
{
    private static readonly (string Field, string Label)[] headNames =
    [
        ("partyId", "Müşteri"), ("contactId", "İlgili kişi"), ("quoteDate", "Tarih"), ("validUntil", "Geçerlilik"), ("subject", "Konu"), ("paymentTerms", "Ödeme"),
        ("deliveryTerms", "Teslim"), ("notes", "Notlar"), ("internalNote", "İç not"), ("infoRateUsd", "USD kuru"), ("infoRateEur", "EUR kuru"),
        ("lines", "Kalemler (en az bir satır gerekli)"),
    ];

    private readonly Dictionary<string, string> errors = new(StringComparer.Ordinal);
    private readonly decimal? vatRate;

    /// <summary>The customer and the person of the draft that was opened: taken out and put back, they are the same again.</summary>
    private readonly (Guid Party, Guid? ContactId, string? ContactName)? stored;

    /// <summary>How long a new quote is valid, until the user chooses a last day.</summary>
    private int? validityDays;

    /// <summary>A new quote as the settings begin it.</summary>
    public QuoteDraftModel(QuoteDefaults defaults, DateOnly today)
    {
        vatRate = OperationTexts.Plain(defaults.VatRate);
        validityDays = defaults.ValidityDays;
        SetQuoteDate(ReservationDates.Picker(today));
        (PaymentTerms, DeliveryTerms) = (defaults.PaymentTerms, defaults.DeliveryTerms);
    }

    /// <summary>The open draft of a quote.</summary>
    public QuoteDraftModel(QuoteDetail quote, decimal? vatRate)
    {
        var draft = quote.Current;
        this.vatRate = vatRate is { } rate ? OperationTexts.Plain(rate) : null;
        Party = new PartyListItem(quote.PartyId, string.Empty, quote.PartyTitle, PartyKind.Company, true, false, true);
        (QuoteDate, ValidUntil) = (ReservationDates.Picker(draft.QuoteDate), ReservationDates.Picker(draft.ValidUntil));
        (ContactId, ContactName, Subject) = (draft.ContactId, draft.ContactName, draft.Subject);
        (PaymentTerms, DeliveryTerms, Notes, InternalNote) = (draft.PaymentTerms, draft.DeliveryTerms, draft.Notes, draft.InternalNote);
        stored = (quote.PartyId, draft.ContactId, draft.ContactName);
        (InfoRateUsd, InfoRateEur, ShowDiscount) = (OperationTexts.Plain(draft.InfoRateUsd), OperationTexts.Plain(draft.InfoRateEur), draft.ShowDiscount);
        Lines = [.. draft.Lines.Select(l => new QuoteLineModel(l))];
    }

    public PartyListItem? Party { get; private set; }

    public Guid? ContactId { get; private set; }

    /// <summary>The name written on the quote, for a person no longer in the list or not shown to this user.</summary>
    public string? ContactName { get; private set; }

    public DateTime? QuoteDate { get; private set; }

    public DateTime? ValidUntil { get; private set; }

    public string? Subject { get; set => Set(ref field, value, "subject"); }

    public string? PaymentTerms { get; set => Set(ref field, value, "paymentTerms"); }

    public string? DeliveryTerms { get; set => Set(ref field, value, "deliveryTerms"); }

    public string? Notes { get; set => Set(ref field, value, "notes"); }

    public string? InternalNote { get; set => Set(ref field, value, "internalNote"); }

    public decimal? InfoRateUsd { get; set => Set(ref field, value, "infoRateUsd"); }

    public decimal? InfoRateEur { get; set => Set(ref field, value, "infoRateEur"); }

    /// <summary>Whether the PDF shows the list prices and the discounts.</summary>
    public bool ShowDiscount { get; set; }

    public List<QuoteLineModel> Lines { get; } = [];

    /// <summary>The main lines and the alternatives, which share one limit.</summary>
    public int LineCount => Lines.Sum(l => 1 + l.Alternatives.Count);

    public bool IsFull => LineCount >= QuoteLimits.Lines;

    /// <summary>The lines that are part of the totals: every number of theirs is there and right.</summary>
    private IEnumerable<QuoteLineModel> Counted => Lines.Where(l => l.Amount(l.Quantity) is not null && l.VatRate is { } vat && QuoteMath.IsVatRate(vat));

    public IReadOnlyList<QuoteCurrencyTotal> Totals =>
        QuoteMath.Totals(Counted.Select(l => new QuoteAmountLine(l.Quantity!.Value, l.ListPrice, l.NetPrice, l.Currency, l.VatRate!.Value)));

    public int Uncounted => Lines.Count - Counted.Count();

    /// <summary>Whether a message stands at a box of the part that can be folded away.</summary>
    public bool HasErrorInTerms => errors.Keys.Any(k => k is "paymentTerms" or "deliveryTerms" or "notes" or "internalNote" or "infoRateUsd" or "infoRateEur");

    public string? ErrorOf(string field) => errors.GetValueOrDefault(field);

    /// <summary>Another customer: the person belonged to the one before. The customer of the opened draft brings its person back.</summary>
    public void SetParty(PartyListItem? party)
    {
        if (party?.Id != Party?.Id)
        {
            (ContactId, ContactName) = stored is { } draft && draft.Party == party?.Id ? (draft.ContactId, draft.ContactName) : (null, null);
            errors.Remove("contactId");
        }

        Party = party;
        errors.Remove("partyId");
    }

    public void SetContact(Guid? id, string? name)
    {
        (ContactId, ContactName) = (id, name);
        errors.Remove("contactId");
    }

    public void SetQuoteDate(DateTime? day)
    {
        QuoteDate = day;
        errors.Remove("quoteDate");
        if (validityDays is { } days && day is { } first)
        {
            ValidUntil = first.AddDays(days);
            errors.Remove("validUntil");
        }
    }

    public void SetValidUntil(DateTime? day)
    {
        (ValidUntil, validityDays) = (day, null);
        errors.Remove("validUntil");
    }

    /// <summary>A line for the card at the end, with the currency of the line above when the card has no list price.</summary>
    public QuoteLineModel Add(QuoteCard card, QuoteCardDiscount? discount = null)
    {
        var line = QuoteLineModel.Of(card, CurrencyAbove, vatRate, discount);
        Lines.Add(line);
        return line;
    }

    /// <summary>A line of free text at the end.</summary>
    public QuoteLineModel Add(string text)
    {
        var line = new QuoteLineModel(CurrencyAbove, vatRate) { Description = text };
        Lines.Add(line);
        return line;
    }

    private string CurrencyAbove => Lines.Count > 0 ? Lines[^1].Currency : QuoteMath.Currencies[0];

    public static void Move<T>(List<T> list, T item, int by)
    {
        var at = list.IndexOf(item);
        if (at >= 0 && at + by >= 0 && at + by < list.Count)
        {
            list.RemoveAt(at);
            list.Insert(at + by, item);
        }
    }

    /// <summary>The form as it is sent, without its key and version.</summary>
    /// <param name="mayChooseContact">A user who may not see the persons sends none, which leaves the one on the quote.</param>
    public SaveQuoteRequest ToRequest(bool mayChooseContact) => new(
        Party?.Id ?? Guid.Empty, Day(QuoteDate), Day(ValidUntil), [.. Lines.Select(l => l.ToLine())], mayChooseContact ? ContactId : null,
        QuoteOfferModel.Blank(Subject), QuoteOfferModel.Blank(PaymentTerms), QuoteOfferModel.Blank(DeliveryTerms), QuoteOfferModel.Blank(Notes),
        QuoteOfferModel.Blank(InternalNote), ShowDiscount, OperationTexts.Plain(InfoRateUsd), OperationTexts.Plain(InfoRateEur));

    /// <summary>What can be seen to be missing or wrong without asking the server; true when there is none.</summary>
    public bool Check()
    {
        ClearErrors();
        if (Party is null)
        {
            errors["partyId"] = "Müşteriyi seçin.";
        }

        if (QuoteDate is null)
        {
            errors["quoteDate"] = "Teklif tarihini seçin.";
        }

        if (ValidUntil is null)
        {
            errors["validUntil"] = "Geçerlilik tarihini seçin.";
        }

        foreach (var line in Lines)
        {
            line.Check();
        }

        return errors.Count == 0 && !Offers.Any(o => o.HasErrors);
    }

    /// <summary>
    /// Puts each message of a refused save at its box, so that a line keeps it when it moves, and gives back those no box shows.
    /// </summary>
    /// <param name="headBoxes">The fields of the head the page draws a box for.</param>
    public IReadOnlyList<string> Place(ApiResult failure, IReadOnlyCollection<string> headBoxes)
    {
        ClearErrors();
        if (failure.Fields.Count == 0)
        {
            return failure.Errors;
        }

        List<string> others = [];
        foreach (var (field, messages) in failure.Fields.Where(f => f.Value.Count > 0))
        {
            var path = QuoteLinePath.Read(field);
            if (path is not null && At(path) is { } offer && IsBox(offer, path.Field))
            {
                offer.SetError(path.Field, messages[0]);
            }
            else if (headBoxes.Contains(field))
            {
                errors[field] = messages[0];
            }
            else
            {
                others.AddRange(path is not null ? messages.Select(m => $"{path.Name}: {m}") : messages);
            }
        }

        return others;
    }

    /// <summary>
    /// What keeps the quote from being sent, at its boxes: the server names only the first (QuoteRules.CheckSend). True when nothing does.
    /// </summary>
    public bool CheckSend(DateOnly today)
    {
        if (ValidUntil is { } last && DateOnly.FromDateTime(last) < today)
        {
            errors["validUntil"] = "Geçerlilik tarihi geçmiş; bugün ya da sonrası olmalı.";
        }

        if (Lines.Count == 0)
        {
            errors["lines"] = "En az bir satır gerekli.";
        }

        foreach (var offer in Offers.Where(o => o.NetPrice is null))
        {
            offer.SetError("netPrice", "Göndermek için net fiyat gerekli.");
        }

        return errors.Count == 0 && !Offers.Any(o => o.HasErrors);
    }

    /// <summary>The boxes of the head with a message, by their labels; the lines too when there is none to hold a message.</summary>
    public IReadOnlyList<string> WrongHead => [.. headNames.Where(n => errors.ContainsKey(n.Field)).Select(n => n.Label)];

    /// <summary>Where the messages stand: "Satır 2 (alternatif)".</summary>
    public IReadOnlyList<string> WrongLines =>
    [
        .. Lines.Select((l, i) => l.HasErrors ? $"Satır {i + 1}" : l.Alternatives.Any(a => a.HasErrors) ? $"Satır {i + 1} (alternatif)" : null).OfType<string>(),
    ];

    /// <summary>Every main line with its alternatives behind it.</summary>
    public IEnumerable<QuoteOfferModel> Offers => Lines.SelectMany(l => l.Alternatives.Prepend(l));

    private void ClearErrors()
    {
        errors.Clear();
        foreach (var offer in Offers)
        {
            offer.ClearErrors();
        }
    }

    private QuoteOfferModel? At(QuoteLinePath path)
    {
        var line = Lines.ElementAtOrDefault(path.Line);
        return path.Alternative is { } other ? line?.Alternatives.ElementAtOrDefault(other) : line;
    }

    /// <summary>The boxes of a line. The code and the brand of a card are text; the card itself says what is wrong with it.</summary>
    private static bool IsBox(QuoteOfferModel offer, string field) => field switch
    {
        "description" or "listPrice" or "discountPercent" or "netPrice" or "currency" or "vatRate" or "deliveryNote" => true,
        "code" or "brandName" => offer.ProductId is null,
        "productId" => offer.ProductId is not null,
        "orderProductId" => offer.OrderProductId is not null,
        "quantity" or "unitId" => offer is QuoteLineModel,
        _ => false,
    };

    private static DateOnly Day(DateTime? day) => day is { } chosen ? DateOnly.FromDateTime(chosen) : default;

    private void Set<T>(ref T field, T value, string name)
    {
        field = value;
        errors.Remove(name);
    }
}
