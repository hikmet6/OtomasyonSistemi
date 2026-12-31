using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>A product of the slip in one of the foreign currencies it was sold in: it gets one rate.</summary>
public sealed record SlipRateRow(DeliveryNoteLine Line, DeliveryNoteRate Rate)
{
    /// <summary>"8,3333 USD / Adet"; a product sold at several prices keeps them all.</summary>
    public string PriceText => Line.HasMixedPrices ? $"Farklı fiyatlar ({Rate.Currency})" : $"{SalePriceScreen.PriceText(Line.UnitPrice, Line.Currency)} / {Line.BaseUnitName}";
}

/// <summary>
/// What "Kur gir" of a slip decides without a page: which currencies it asks for, and which products get their rate. A rate leaves
/// the price and the amount as they are.
/// </summary>
public sealed class SlipRateForm(DeliveryNoteDetail note)
{
    private readonly Dictionary<string, decimal?> rates = [];
    private readonly HashSet<string> touched = [];

    /// <summary>Whether the window was opened with every rate written: there is only that to change.</summary>
    private readonly bool openedFull = !RowsOf(note).Any(r => r.Rate.Lacks);

    /// <summary>The slip as last read; another reading leaves what was typed.</summary>
    public DeliveryNoteDetail Note { get; set; } = note;

    /// <summary>Rates that are written already are changed too. So from the start when none is missing: nothing else is left to do.</summary>
    public bool Replace { get; set; } = !RowsOf(note).Any(r => r.Rate.Lacks);

    /// <summary>
    /// The choice is there when some rates are written and some are not, and also when a colleague wrote the missing ones while the
    /// window was open: without it nothing could be done there any more (review 09, M-2).
    /// </summary>
    public bool OffersReplace => All.Any(r => r.Rate.IsWritten) && (!openedFull || All.Any(r => !r.Rate.IsWritten));

    private IEnumerable<SlipRateRow> All => RowsOf(Note);

    /// <summary>What gets the rate of its currency once it is typed. A rate is per product and currency, so one that some of its lines have is only replaced.</summary>
    public IReadOnlyList<SlipRateRow> Rows => [.. All.Where(r => Replace || !r.Rate.IsWritten)];

    /// <summary>Lacks a rate, but another line of the product has one, which would be replaced with it.</summary>
    public IReadOnlyList<SlipRateRow> LeftOut => Replace ? [] : [.. All.Where(r => r.Rate is { Lacks: true, IsWritten: true })];

    /// <summary>Why the window asks for no rate; null while it does or <see cref="LeftOut"/> says it.</summary>
    public string? NothingText => Rows.Count > 0 || LeftOut.Count > 0 ? null
        : All.Any() ? "Kurların hepsi yazılmış. Değiştirmek için \"Yazılmış kurları da değiştir\"i seçin."
        : "Bu fişte kur yazılabilecek ürün yok.";

    /// <summary>The currencies to ask for, in the order the program names them.</summary>
    public IReadOnlyList<string> Currencies => [.. OperationTexts.Currencies.Where(c => Rows.Any(r => r.Rate.Currency == c))];

    public decimal? this[string currency]
    {
        get => rates.GetValueOrDefault(currency);
        set
        {
            touched.Add(currency);
            rates[currency] = value;
        }
    }

    /// <summary>
    /// Whether the empty box of a currency takes the general rate by itself: a rate is missing, and nobody has typed there. Where the
    /// window only changes rates that are written it stays empty, or one press would write over them.
    /// </summary>
    public bool Prefills(string currency) => !touched.Contains(currency) && Rows.Any(r => r.Rate is { IsWritten: false } && r.Rate.Currency == currency);

    /// <summary>Puts the general rate in the box; that is not the user's choice.</summary>
    public void Prefill(string currency, decimal rate) => rates[currency] = rate;

    /// <summary>What is sent: the currencies with a rate typed and their products; null when there is nothing to write.</summary>
    public SetSlipRatesRequest? Request()
    {
        var typed = Currencies.Where(c => this[c] is not null).ToList();
        return typed.Count == 0 ? null : new SetSlipRatesRequest(
            [.. typed.Select(c => new SlipRate(c, this[c]))],
            [.. Rows.Where(r => typed.Contains(r.Rate.Currency)).Select(r => new SlipRateLine(r.Line.ProductId, r.Rate.Currency, r.Line.PriceSequence))],
            Replace);
    }

    private static IEnumerable<SlipRateRow> RowsOf(DeliveryNoteDetail note) =>
        note.Lines.Where(l => l.CanWriteRate).SelectMany(l => l.Rates.Select(r => new SlipRateRow(l, r)));
}
