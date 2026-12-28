using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;
using Otomasyon.Web.Ui.Live;

namespace Otomasyon.Web.Ui.Inventory;

/// <summary>
/// A stop of the walk (T2-04): where a line, or a part of it, is taken from now and how much. No shelf: nothing lies where it
/// could be taken from. <see cref="Changed"/>: this is not what the list suggested when it opened.
/// </summary>
public sealed record PickStop(
    PickListLineInfo Line, Guid? BinId, string? BinCode, Guid? BatchId, DateOnly? ReceiptDate, string? LotNo, Guid ConditionId, string ConditionName, decimal Quantity, bool Changed);

/// <summary>A row of "Toplananları gir" as the user fills it: the shelf the paper names (or another) and what was taken.</summary>
public sealed class PaperRow(PickStop stop, BinInfo? bin)
{
    public PickStop Stop { get; } = stop;

    public BinInfo? Bin { get; set; } = bin;

    public decimal? Quantity { get; set; }

    /// <summary>What the shelf holds could not be read, so nobody knows which goods were taken there; the row is not sent (P-26).</summary>
    public string? ReadError { get; private set; }

    /// <summary>The conditions in which another shelf than the paper's holds the product; the paper says nothing about them.</summary>
    public IReadOnlyList<Guid> Conditions { get; private set; } = [];

    /// <summary>The condition the worker names when the other shelf has several.</summary>
    public Guid? ConditionId { get; set; }

    /// <summary>The goods come from another shelf than the paper names (or it names none).</summary>
    public bool Elsewhere => Bin is { } shelf && shelf.Id != Stop.BinId;

    public bool AsksCondition => Elsewhere && Conditions.Count > 1;

    /// <summary>
    /// The condition a send names: the paper's on its own shelf. Another shelf's is not known from the paper: none when it has
    /// the product in one condition only, else the one chosen.
    /// </summary>
    public Guid? SentCondition => !Elsewhere ? Stop.ConditionId : AsksCondition ? ConditionId : null;

    /// <summary>Another shelf was named: its conditions are known once <see cref="Holds"/> is called.</summary>
    public void TakeFrom(BinInfo? shelf) => (Bin, Conditions, ConditionId, ReadError) = (shelf, [], null, null);

    /// <summary>What the product's stock says about the shelf of the row; goods under a document are not taken from.</summary>
    public void Holds(IEnumerable<ProductStockRow> stock) =>
        (Conditions, ReadError) = ([.. stock.Where(r => r.BinId == Bin?.Id && r.Document.IsNone && r.Quantity > 0).Select(r => r.ConditionId).Distinct()], null);

    public void NotRead(string error) => ReadError = $"{PickingTexts.ShelfNotRead} {error}";

    /// <summary>Added by "başka raftan": it can be taken away again.</summary>
    public bool Extra { get; private init; }

    /// <summary>A second row of the same line, for what came from another shelf.</summary>
    public PaperRow FromAnotherShelf() => new(Stop, null) { Extra = true };

    /// <summary>
    /// "Boşları listedeki gibi doldur": what the paper says was taken. What was typed stays, also a 0; a row the paper names no
    /// shelf for, or whose shelf was changed, stays empty.
    /// </summary>
    public void AsListed() => Quantity ??= Extra || Stop.BinId is null || Bin?.Id != Stop.BinId ? null : Stop.Quantity;
}

/// <summary>What the pick list screens decide by themselves (T2-04), apart from the pages so it can be tested.</summary>
public static class PickingScreen
{
    /// <summary>
    /// Whether a live signal concerns an open list's screen (K23). A picking signal names the list, or its order when the order
    /// was cancelled or a movement of it undone. Stock and the orders' changes count when they touch one of the list's
    /// products at its location, or its order: also the one its transfer fetches goods for (T2-08). A transfer's signals count
    /// only when they name the list's. A count may have closed the task of a shelf that a line was not sent to (T2-05, K13), and
    /// its signal names no list, so every one counts; but a signal that names locations concerns only their lists.
    /// </summary>
    public static bool Concerns(LiveSignal signal, Guid listId, PickListDetail? shown)
    {
        if (signal.Topic == LiveTopic.Picking && signal.DocumentId == listId)
        {
            return true;
        }

        if (shown is not null && signal.Topic != LiveTopic.Counts && signal.DocumentId is { } named
            && (named == shown.Header.SourceDocument.Id || named == shown.Header.Order?.Id))
        {
            return true;
        }

        return LiveMatch.Concerns(signal, shown?.Header.BranchId) && signal.Topic switch
        {
            LiveTopic.Counts => true,
            LiveTopic.Picking => signal.Wide || signal.DocumentId is null,
            LiveTopic.Transfers => signal.Wide || (signal.DocumentId is null && shown?.Header.Order is not null),
            _ => shown is not null && LiveMatch.TouchesAny(signal, shown.Lines.Select(l => l.ProductId)),
        };
    }

    /// <summary>Whether "Bulunamadı" can be said of a stop (T2-05, K9): only a shelf is counted, not Gelenler.</summary>
    public static bool MayMark(PickStop stop) => stop is { BinId: not null, BinCode: not null and not BinAreas.IncomingCode };

    /// <summary>The line's goods were said to be missing at this shelf, which still waits for its count.</summary>
    public static bool IsMarked(PickListLineInfo line, Guid binId) => line.Misses.Any(m => m.IsTaskOpen && m.BinId == binId);

    /// <summary>
    /// Where what is left of a line is taken from now (K8): its suggested shelf while that covers it, else the places the API
    /// names, best first, and a stop without a shelf for what no place has. A shelf the line marked as "Bulunamadı" is never
    /// a stop while it waits for its count (T2-05); one that another line marked is, when nothing else has the goods, and then
    /// the suggestion did not change.
    /// </summary>
    public static IReadOnlyList<PickStop> StopsOf(PickListLineInfo line)
    {
        if (line.Remaining <= 0)
        {
            return [];
        }

        if (line.Current.Count == 0 && !line.SuggestedSetAside && line.SuggestedBinId is not null && line.OnSuggested >= line.Remaining)
        {
            return [new PickStop(line, line.SuggestedBinId, line.SuggestedBinCode, line.BatchId, line.ReceiptDate, line.LotNo, line.ConditionId, line.ConditionName, line.Remaining, false)];
        }

        var missing = line.Remaining - line.Current.Sum(p => p.Take);
        var stays = line.SuggestedCountPending && missing <= 0 && line.Current.All(p => p.BinId == line.SuggestedBinId);
        var changed = line.SuggestedBinId is not null && !stays;
        var stops = line.Current
            .Select(p => new PickStop(line, p.BinId, p.BinCode, p.BatchId, p.ReceiptDate, p.LotNo, p.ConditionId, p.ConditionName, p.Take, changed))
            .ToList();
        return missing > 0
            ? [.. stops, new PickStop(line, null, null, null, null, null, line.ConditionId, line.ConditionName, missing, changed)]
            : stops;
    }

    /// <summary>
    /// All stops in the order one walks: by the code of the shelf the goods are on now, in its natural order, and on one shelf as
    /// the list shows its rows; without a shelf last.
    /// </summary>
    public static IReadOnlyList<PickStop> Walk(IEnumerable<PickListLineInfo> lines) =>
        [.. lines.SelectMany(StopsOf)
            .OrderBy(s => s.BinCode is null)
            .ThenBy(s => s.BinCode is { } code ? NaturalCode.SortKey(code) : string.Empty, StringComparer.Ordinal)

            .ThenBy(s => s.Line.LineNo)];

    /// <summary>
    /// What a scan means: the product's stop at the shelf that was read, else its first with goods left, else its first line
    /// with nothing left (so the screen can say it is picked). Null when the product is not on the list.
    /// </summary>
    public static PickStop? StopFor(IEnumerable<PickListLineInfo> lines, Guid productId, Guid? binId)
    {
        var own = lines.Where(l => l.ProductId == productId).ToList();
        var stops = Walk(own);
        return stops.FirstOrDefault(s => binId is not null && s.BinId == binId)
            ?? stops.FirstOrDefault()
            ?? own.Select(NothingLeft).FirstOrDefault();
    }

    /// <summary>The stop of one line at the shelf that was read: how much is taken there comes ready, all that is left elsewhere.</summary>
    public static PickStop StopAt(PickListLineInfo line, Guid? binId)
    {
        var stops = StopsOf(line);
        return stops.FirstOrDefault(s => s.BinId == binId)
            ?? (stops.Count > 0 ? stops[0] with { Quantity = line.Remaining } : NothingLeft(line));
    }

    /// <summary>The goods on the shelf that come chosen for a stop: its batch in its condition, else its condition's oldest; none otherwise.</summary>
    public static BinContentRow? RowFor(IReadOnlyList<BinContentRow> rows, PickStop stop)
    {
        var same = rows.Where(r => r.ConditionId == stop.ConditionId).ToList();
        return same.FirstOrDefault(r => r.BatchId == stop.BatchId) ?? same.MinBy(r => r.ReceiptDate);
    }

    /// <summary>
    /// The batch a send of the panel names. Without one the shelf gives its oldest goods of the condition, from two batches
    /// when it must, so a batch goes only when the worker tapped a row or the goods have a lot number to follow.
    /// </summary>
    public static Guid? BatchOf(BinContentRow? goods, bool tapped) => goods is not null && (tapped || goods.LotNo is { Length: > 0 }) ? goods.BatchId : null;

    private static PickStop NothingLeft(PickListLineInfo line) =>
        new(line, line.SuggestedBinId, line.SuggestedBinCode, line.BatchId, line.ReceiptDate, line.LotNo, line.ConditionId, line.ConditionName, 0, false);

    /// <summary>The rows of "Toplananları gir": the paper's, with its shelves and no quantity.</summary>
    public static List<PaperRow> PaperRows(PickListDetail list) =>
        [.. Walk(list.Lines).Select(s => new PaperRow(s, BinOf(s, list.Header)))];

    /// <summary>The bin a stop names, as a bin box shows it.</summary>
    public static BinInfo? BinOf(PickStop stop, PickListItem header) => stop is { BinId: { } id, BinCode: { } code }
        ? BinOf(id, code, header.BranchId, header.BranchCode)
        : null;

    /// <summary>A shelf or Gelenler that the server named as a place to take goods from, as a bin box shows it.</summary>
    public static BinInfo BinOf(Guid id, string code, Guid branchId, string branchCode) =>
        new(id, branchId, branchCode, code == BinAreas.IncomingCode ? BinKind.Incoming : BinKind.Shelf, code, null, true, true);

    /// <summary>The rows a send carries, in the order the API counts its line errors.</summary>
    public static IReadOnlyList<PaperRow> Filled(IEnumerable<PaperRow> rows) => [.. rows.Where(r => r.Quantity is > 0)];

    /// <summary>The first filled row that names no shelf, or not which of another shelf's goods, and what it says; null when all do.</summary>
    public static (int Index, string Message)? Problem(IReadOnlyList<PaperRow> filled)
    {
        var index = filled.ToList().FindIndex(r => ProblemOf(r) is not null);
        return index < 0 ? null : (index, ProblemOf(filled[index])!);
    }

    private static string? ProblemOf(PaperRow row) => row.Bin is null ? PickingTexts.ChooseShelf + "."
        : row.ReadError is { } unread ? unread
        : row.AsksCondition && row.ConditionId is null ? PickingTexts.ChooseCondition
        : null;

    /// <summary>
    /// The lines of the paper form. The condition is the paper's on its own shelf (<see cref="PaperRow.SentCondition"/>); the batch goes only for goods with a lot number taken where
    /// the paper says, since that is what the worker read on it. Otherwise the oldest goods of the shelf are written.
    /// </summary>
    public static IReadOnlyList<PickLineRequest> LinesOf(IReadOnlyList<PaperRow> filled) =>
        [.. filled.Where(r => r.Bin is not null).Select(r => new PickLineRequest(
            r.Stop.Line.Id, r.Bin!.Id, r.Quantity ?? 0, r.Stop.LotNo is not null && !r.Elsewhere ? r.Stop.BatchId : null, r.SentCondition))];

    /// <summary>Whether an order's screen offers a new list (K3, K4): an open order with something allocated and no open list.</summary>
    public static bool MayOpenFor(OrderDetail order) =>
        order is { Header: { Type: CustomerOrderType.Order, IsOpen: true }, OpenPickList: null } && order.Lines.Any(l => l.Allocated > 0);
}
