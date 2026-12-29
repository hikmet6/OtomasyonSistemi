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
    public const string ToList = "Listeye git";

    /// <summary>The page at the document's location.</summary>
    public static string Address(Guid branchId) => $"{PendingRoutes.PutBack}?lokasyon={branchId}";

    /// <summary>A place as the screens write it: a shelf by its code, Gelenler by its name.</summary>
    public static string Place(string code) => code == BinAreas.IncomingCode ? BinNames.KindOf(BinKind.Incoming) : code;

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
