using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>Turkish texts of "Rafa Geri Al" (T2-09, K6), and what its page and the two windows decide by themselves.</summary>
public static class PutBackScreen
{
    public const string Title = "Rafa Geri Al";

    public const string Put = "Rafa koy";

    public const string Nothing = "Rafa geri alınacak mal yok.";

    /// <summary>The way to the page from a document that has goods on it.</summary>
    public const string ToList = $"{Title} sayfasına git";

    public const string Refused = "Bu sayfayı görme yetkiniz yok.";

    /// <summary>What becomes of goods picked for an order that is cancelled or lowered (K2); the windows name how much.</summary>
    public const string GoesThere = $"Hazırlanmış mal {Title} sayfasına düşer.";

    /// <summary>The page at the document's location.</summary>
    public static string Address(Guid branchId) => $"{PendingRoutes.PutBack}?lokasyon={branchId}";

    /// <summary>A place as the screens write it: a shelf by its code, Gelenler by its name.</summary>
    public static string Place(string code) => code == BinAreas.IncomingCode ? BinNames.KindOf(BinKind.Incoming) : code;

    /// <summary>A row as it is read aloud: every row has the same boxes and buttons.</summary>
    public static string NameOf(PutBackRow row, string code) => $"{row.Designation}, {code}";

    /// <summary>What of a lowered order's goods is too much and what the customer still gets, as the order's window says it.</summary>
    public static string Parts(OrderLine line) => $"{SearchNames.Number(line.PutBack)} fazla, {SearchNames.Number(line.Deliverable)} sipariş için";

    /// <summary>Only a part of what the order holds is too much: it is still wanted, but less of it.</summary>
    public static bool IsSplit(OrderDetail order) => order.Header.CancelledAt is null && order.Lines.Any(l => l.PutBack > 0);

    /// <summary>
    /// The rows of the order's window: everything it holds. Of a lowered order only what nobody wants is filled in, over the rows of a
    /// product in turn; the rest stays empty and goes only when the user writes it.
    /// </summary>
    public static List<PutBackEntry> RowsOf(OrderDetail order)
    {
        List<PutBackEntry> rows = [.. order.Held.Select(h => new PutBackEntry(h))];
        if (!IsSplit(order))
        {
            return rows;
        }

        var left = order.Lines.ToDictionary(l => l.ProductId, l => l.PutBack);
        foreach (var row in rows)
        {
            var part = Math.Min(row.Row.Quantity, left.GetValueOrDefault(row.Row.ProductId));
            row.Quantity = part > 0 ? OperationTexts.Plain(part) : null;
            left[row.Row.ProductId] = left.GetValueOrDefault(row.Row.ProductId) - part;
        }

        return rows;
    }

    /// <summary>What is said of a written row.</summary>
    public static string Done(PutBackRow row, decimal quantity, BinInfo bin, bool before) =>
        $"{row.Designation} → {OperationTexts.BinName(bin)}: {SearchNames.Number(quantity)} {row.BaseUnitName} rafa geri alındı{(before ? " (bu işlem daha önce kaydedilmişti)" : string.Empty)}.";

    /// <summary>What is said of a row whose answer was lost, once its page was left.</summary>
    public static string LostElsewhere(string code) => $"{code} · {TransferTexts.Return} için yanıt gelmedi; kaydedilmiş olabilir. {Title} sayfasına bakın.";
}

/// <summary>Goods to put back as the user fills them in: where they go, in which condition and how many.</summary>
public sealed class PutBackEntry(PutBackRow row)
{
    public PutBackRow Row { get; private set; } = row;

    /// <summary>The shelf the user chose; the suggestion is never written here without a tap.</summary>
    public BinInfo? Bin { get; set; }

    public Guid ConditionId { get; set; } = row.ConditionId;

    public decimal? Quantity { get; set; } = OperationTexts.Plain(row.Quantity);

    /// <summary>What is wrong with the quantity here already, so that it is not sent.</summary>
    public string? Problem => Quantity > Row.Quantity ? $"En çok {SearchNames.Number(Row.Quantity)} {Row.BaseUnitName} geri alınabilir." : null;

    /// <summary>The line fields whose box says something else since the last send: what the server said of them is about a value that is gone.</summary>
    public HashSet<string> Mended { get; } = [];

    /// <summary>Whether <see cref="PutBackFields"/> draws no box for this line field: the condition of goods whose card does not track it.</summary>
    public bool HasNoBox(string field) => field == "toConditionId" && !Row.TracksCondition;

    /// <summary>The condition to send: null while the goods keep theirs.</summary>
    public Guid? NewConditionId => ConditionId == Row.ConditionId ? null : ConditionId;

    /// <summary>The same goods from the same shelf, in two reads of one document.</summary>
    public static (Guid ProductId, Guid BatchId, Guid ConditionId, Guid? PreviousBinId) KeyOf(PutBackRow row) =>
        (row.ProductId, row.BatchId, row.ConditionId, row.PreviousBinId);

    /// <summary>The goods as they were read now: what the user typed stays, a quantity nobody touched follows.</summary>
    public void Follow(PutBackRow now)
    {
        if (Quantity == Row.Quantity)
        {
            Quantity = OperationTexts.Plain(now.Quantity);
        }

        Row = now;
    }
}
