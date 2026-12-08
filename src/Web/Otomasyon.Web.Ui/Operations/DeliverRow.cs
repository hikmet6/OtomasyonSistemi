using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>One product of the Teslim et dialog (issue 11) as the user fills it: how much goes, and the sale price.</summary>
public sealed class DeliverRow(ReservationLine line)
{
    public ReservationLine Line { get; } = line;

    public decimal? Quantity { get; set; } = OperationTexts.Plain(line.Remaining);

    public decimal? UnitPrice { get; set; }

    public string Currency { get; set; } = OperationTexts.DefaultCurrency;

    public decimal? Rate { get; set; }

    /// <summary>
    /// The rows a send carries, in the order the API counts its line errors: every row for "Tamamını teslim et", the rows
    /// with a quantity otherwise.
    /// </summary>
    public static IReadOnlyList<DeliverRow> Sent(IReadOnlyList<DeliverRow> rows, bool all) => all ? rows : [.. rows.Where(r => r.Quantity is > 0)];

    /// <summary>
    /// The lines of a delivery, always named (review 11, M6): "Tamamını teslim et" delivers what the dialog showed as left,
    /// so a product someone added meanwhile is not delivered unseen, and less left than shown gets the API's refusal.
    /// A price goes only with a user who may see prices.
    /// </summary>
    public static IReadOnlyList<DeliverLine> Lines(IReadOnlyList<DeliverRow> rows, bool all, bool mayPrice) =>
        [.. Sent(rows, all).Select(r =>
        {
            var priced = mayPrice && r.UnitPrice is not null;
            return new DeliverLine(
                r.Line.ProductId,
                all ? r.Line.Remaining : r.Quantity ?? 0,
                priced ? r.UnitPrice : null,
                priced ? r.Currency : null,
                priced && r.Currency != OperationTexts.DefaultCurrency ? r.Rate : null);
        })];
}
