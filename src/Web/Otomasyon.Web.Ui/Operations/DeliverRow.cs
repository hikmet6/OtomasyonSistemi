using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>One product of the Teslim et dialog (issue 11) as the user fills it: how much goes. The price is the document's (T2-04, K16).</summary>
public sealed class DeliverRow(OrderLine line)
{
    public OrderLine Line { get; } = line;

    public decimal? Quantity { get; set; } = OperationTexts.Plain(line.Remaining);

    /// <summary>
    /// The rows a send carries, in the order the API counts its line errors: every row for "Tamamını teslim et", the rows
    /// with a quantity otherwise.
    /// </summary>
    public static IReadOnlyList<DeliverRow> Sent(IReadOnlyList<DeliverRow> rows, bool all) => all ? rows : [.. rows.Where(r => r.Quantity is > 0)];

    /// <summary>
    /// The lines of a delivery, always named (review 11, M6): "Tamamını teslim et" delivers what the dialog showed as left,
    /// so a product someone added meanwhile is not delivered unseen, and less left than shown gets the API's refusal.
    /// </summary>
    public static IReadOnlyList<DeliverLine> Lines(IReadOnlyList<DeliverRow> rows, bool all) =>
        [.. Sent(rows, all).Select(r => new DeliverLine(r.Line.ProductId, all ? r.Line.Remaining : r.Quantity ?? 0))];
}
