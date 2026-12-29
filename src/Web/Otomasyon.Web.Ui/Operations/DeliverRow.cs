using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>
/// One product of the Teslim et dialog (issue 11) as the user fills it: how much goes. The price is the document's (T2-04,
/// K16). A row takes what lies ready in Gidecekler and Ayrılanlar and the order still wants (T2-09, K4), or ("Raftan ver", K17) goods of a shelf nobody picked.
/// </summary>
public sealed class DeliverRow(OrderLine line, bool fromShelf = false)
{
    public OrderLine Line { get; } = line;

    public bool FromShelf { get; } = fromShelf;

    /// <summary>What comes ready in the box: all that is ready, or what the shelves can give of what the order still takes.</summary>
    public decimal? Quantity { get; set; } = OperationTexts.Plain(fromShelf ? Math.Min(LeftOnShelves(line), line.Allocated + line.Free) : line.Deliverable);

    /// <summary>The shelf (or Gelenler) of a "Raftan ver" row.</summary>
    public BinInfo? Bin { get; set; }

    /// <summary>Where the goods of the row come from; a delivery empties Gidecekler first.</summary>
    public string Source => FromShelf ? "Raftan"
        : Line.InOutgoing <= 0 ? "Ayrılanlar'dan"
        : Line.InReserved <= 0 ? "Gidecekler'den"
        : "Gidecekler'den, sonra Ayrılanlar'dan";

    /// <summary>What is wrong with the shelf box: a filled "Raftan ver" row must name its shelf.</summary>
    public string? Problem => FromShelf && Quantity is > 0 && Bin is null ? PickingTexts.ChooseShelf + "." : null;

    /// <summary>What the order still takes of a product beyond what was delivered, lies ready or comes from another location (T2-08, K4).</summary>
    public static decimal LeftOnShelves(OrderLine line) => Math.Max(0m, (line.Quantity ?? 0m) - line.Delivered - line.Remaining - line.Coming);

    /// <summary>Whether "Raftan ver" is offered: an open order (never a reservation, whose goods are set aside) that still takes some.</summary>
    public static bool MayTakeFromShelf(OrderDetail order, OrderLine line) =>
        order.Header is { Type: CustomerOrderType.Order, IsOpen: true, CancelledAt: null } && LeftOnShelves(line) > 0;

    /// <summary>
    /// The rows the dialog opens with: what lies ready. When nothing does (nobody picked the order), what its shelves can
    /// give, so the seller at the counter need not open each product.
    /// </summary>
    public static List<DeliverRow> For(OrderDetail order)
    {
        List<DeliverRow> ready = [.. order.Lines.Where(l => l.Deliverable > 0).Select(l => new DeliverRow(l))];
        return ready.Count > 0 ? ready
            : [.. order.Lines.Where(l => MayTakeFromShelf(order, l) && l.Allocated + l.Free > 0).Select(l => new DeliverRow(l, fromShelf: true))];
    }

    /// <summary>
    /// The shelves the smart pick names for <paramref name="wanted"/> of a product, each with how much: what it would take,
    /// less what the window's other rows already take there (T2-04, P-14). Only shelves of the order's own location: the
    /// suggestions go on to other locations, a delivery does not (P-23).
    /// </summary>
    public static IReadOnlyList<(BinInfo Bin, decimal Quantity)> Places(
        decimal wanted, IEnumerable<PickSuggestionInfo> suggestions, IEnumerable<DeliverRow> named, Guid branchId, string branchCode)
    {
        var taken = named.Where(r => r is { FromShelf: true, Bin: not null }).GroupBy(r => r.Bin!.Id).ToDictionary(g => g.Key, g => g.Sum(r => r.Quantity ?? 0m));
        var places = new List<(BinInfo Bin, decimal Quantity)>();
        foreach (var shelf in suggestions.Where(s => s.BranchId == branchId).GroupBy(s => s.BinId))
        {
            var take = Math.Min(wanted, shelf.Sum(s => s.Take) - taken.GetValueOrDefault(shelf.Key));
            if (take > 0)
            {
                wanted -= take;
                places.Add((PickingScreen.BinOf(shelf.Key, shelf.First().BinCode, branchId, branchCode), take));
            }
        }

        return places;
    }

    /// <summary>
    /// The rows a send carries, in the order the API counts its line errors: the rows with a quantity; "Tamamını teslim et"
    /// takes every row of what lies ready as well.
    /// </summary>
    public static IReadOnlyList<DeliverRow> Sent(IReadOnlyList<DeliverRow> rows, bool all) => [.. rows.Where(r => (all && !r.FromShelf) || r.Quantity is > 0)];

    /// <summary>
    /// The lines of a delivery, always named (review 11, M6): "Tamamını teslim et" delivers what the dialog showed as left,
    /// so a product someone added meanwhile is not delivered unseen, and less left than shown gets the API's refusal.
    /// </summary>
    public static IReadOnlyList<DeliverLine> Lines(IReadOnlyList<DeliverRow> rows, bool all) =>
        [.. Sent(rows, all).Select(r => new DeliverLine(r.Line.ProductId, all && !r.FromShelf ? r.Line.Deliverable : r.Quantity ?? 0) { FromBinId = r.Bin?.Id })];
}
