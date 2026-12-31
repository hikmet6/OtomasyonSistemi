using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// What "Kur gir" of a slip decides without a page: which currencies it asks for, and which products get their rate. A rate leaves
/// the price and the amount as they are.
/// </summary>
public sealed class SlipRateForm(DeliveryNoteDetail note)
{
    private readonly Dictionary<string, decimal?> rates = [];
    private readonly HashSet<string> touched = [];

    /// <summary>The slip as last read; another reading leaves what was typed.</summary>
    public DeliveryNoteDetail Note { get; set; } = note;

    /// <summary>Rates that are written already are changed too. So from the start when none is missing: nothing else is left to do.</summary>
    public bool Replace { get; set; } = !note.Lines.Any(l => l is { CanWriteRate: true, LacksRate: true });

    /// <summary>The choice says something only when there are rates to change, and lines without one beside them.</summary>
    public bool OffersReplace => Note.Lines.Any(l => l is { CanWriteRate: true, LacksRate: false }) && Note.Lines.Any(l => l is { CanWriteRate: true, LacksRate: true });

    /// <summary>The products that get the rate of their currency once it is typed.</summary>
    public IReadOnlyList<DeliveryNoteLine> Lines => [.. Note.Lines.Where(l => l.CanWriteRate && (l.LacksRate || Replace))];

    /// <summary>The products with a foreign price that would be among <see cref="Lines"/>, but take no rate here.</summary>
    public IReadOnlyList<DeliveryNoteLine> LeftOut =>
        [.. Note.Lines.Where(l => !l.CanWriteRate && (l.LacksRate || (Replace && l.Currency is { } currency && currency != OperationTexts.DefaultCurrency)))];

    /// <summary>The currencies to ask for, in the order the program names them.</summary>
    public IReadOnlyList<string> Currencies => [.. OperationTexts.Currencies.Where(c => Lines.Any(l => l.Currency == c))];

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
    public bool Prefills(string currency) => !touched.Contains(currency) && Lines.Any(l => l.LacksRate && l.Currency == currency);

    public void Use(string currency, decimal rate) => rates[currency] = rate;

    /// <summary>What is sent: the currencies with a rate typed and their products; null when there is nothing to write.</summary>
    public SetSlipRatesRequest? Request()
    {
        var typed = Currencies.Where(c => this[c] is not null).ToList();
        return typed.Count == 0 ? null : new SetSlipRatesRequest(
            [.. typed.Select(c => new SlipRate(c, this[c]))],
            [.. Lines.Where(l => typed.Contains(l.Currency!)).Select(l => new SlipRateLine(l.ProductId, l.PriceSequence))],
            Replace);
    }

    /// <summary>Why a product without a rate gets none here.</summary>
    public static string LeftOutText(DeliveryNoteLine line) =>
        line.HasMixedPrices ? "farklı fiyatlarla satıldı; kuru \"Fiyatı düzelt\" ile tek fiyat yazılarak girilir."
        : "kur tek başına yazılırsa tutarı kuruş oynar; \"Fiyatı düzelt\" ile yazın.";
}
