using System.Globalization;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// How a movement reads in the reports (issue 15): kind names, the document column ("hangi belgeyle", K4), the place of
/// a line ("nereden nereye", K3) and the quantity as entered. Pure; the server writes the screens' and the Excel files'
/// texts with it, and the screens use the same names for their filters, so both say the same thing.
/// </summary>
public static class MovementTexts
{
    /// <summary>What an empty side of a line shows: the source of an entry, the target of a sale.</summary>
    public const string None = "—";

    private static readonly CultureInfo Turkish = CultureInfo.GetCultureInfo("tr-TR");

    /// <summary>Every kind a movement may have, in the order the filter lists them.</summary>
    public static IReadOnlyList<MovementKind> Kinds { get; } = Enum.GetValues<MovementKind>();

    public static string KindName(MovementKind kind) => kind switch
    {
        MovementKind.Receipt => "Stok girişi",
        MovementKind.OpeningBalance => "Açılış stoğu",
        MovementKind.Sale => "Satış",
        MovementKind.Waste => "Fire",
        MovementKind.InternalUse => "İç kullanım",
        MovementKind.Move => "Raf taşıma",
        MovementKind.Correction => "Raf düzeltme",
        MovementKind.ConditionChange => "Muhafaza değişikliği",
        MovementKind.MarkDamaged => "Hasarlıya alma",
        MovementKind.RestoreFromDamaged => "Hasarlıdan dönüş",
        MovementKind.Reserve => "Ayırma",
        MovementKind.Unreserve => "Rafa geri alma",
        MovementKind.Deliver => "Teslim",
        MovementKind.CountAdjustment => "Sayım farkı",
        MovementKind.Reversal => "Ters hareket",
        MovementKind.GoodsReceipt => "Mal kabul",
        MovementKind.ReceiptRelease => "Mal kabul kararı",
        MovementKind.SupplierReturn => "Tedarikçiye iade",
        MovementKind.Pick => "Toplama",
        MovementKind.TransferDispatch => "Araç çıktı",
        MovementKind.TransferReceipt => "Transfer teslim alma",
        MovementKind.TransferReturn => "Transfer: gönderende kalan",
        MovementKind.TransferLoss => "Transfer kaybı",
        _ => kind.ToString(),
    };

    public static string DocumentKindName(DocumentKind kind) => kind switch
    {
        DocumentKind.Reservation => "Ayırma",
        DocumentKind.CustomerOrder => "Müşteri siparişi",
        DocumentKind.Transfer => "Transfer",
        DocumentKind.GoodsReceipt => "Mal kabul",
        DocumentKind.CountSession => "Sayım",
        DocumentKind.OpeningImport => "Açılış aktarımı",
        DocumentKind.PutawayList => "Raflama",
        _ => string.Empty,
    };

    /// <summary>Where goods are, in a sentence: "AA01 rafında", "Gelenler'de", "Hasarlı'da".</summary>
    public static string At(string binCode, BinKind kind) => kind switch
    {
        BinKind.Shelf => $"{binCode} rafında",
        BinKind.Incoming or BinKind.Outgoing or BinKind.InTransit => $"{AreaName(kind)}'de",
        _ => $"{AreaName(kind)}'da",
    };

    /// <summary>The name of a special area; a shelf has none (its code is its name).</summary>
    public static string AreaName(BinKind kind) => kind switch
    {
        BinKind.Incoming => "Gelenler",
        BinKind.Outgoing => "Gidecekler",
        BinKind.Reserved => "Ayrılanlar",
        BinKind.Damaged => "Hasarlı",
        BinKind.InTransit => "Yoldaki",
        _ => string.Empty,
    };

    /// <summary>
    /// The display code of a document without a code of its own (an opening import, a T2 document, a reservation whose
    /// row is gone): the first eight hex digits of its id, upper case. Shown only, never stored (issue 14's hand-over).
    /// </summary>
    public static string ShortCode(Guid id) => id.ToString("N")[..8].ToUpperInvariant();

    /// <summary>The document's code: its own (<c>AYR-000001</c>, <c>SAY-000012</c>), else <see cref="ShortCode"/>; empty without a document.</summary>
    public static string DocumentCode(DocumentKind kind, Guid id, string? code) =>
        kind == DocumentKind.None ? string.Empty : string.IsNullOrEmpty(code) ? ShortCode(id) : code;

    /// <summary>"Ayırma · AYR-000001", "Açılış aktarımı · 3F9A2C10"; empty for a movement without a document (its kind says enough).</summary>
    public static string DocumentLabel(DocumentKind kind, Guid id, string? code) =>
        kind == DocumentKind.None ? string.Empty : $"{DocumentKindName(kind)} · {DocumentCode(kind, id, code)}";

    /// <summary>The screen of the document, for the documents that have one (a reservation, a transfer, a count, a goods receipt, a putaway list).</summary>
    public static string? DocumentLink(DocumentKind kind, Guid id) => kind switch
    {
        DocumentKind.Reservation or DocumentKind.CustomerOrder => $"/siparisler/{id}",
        DocumentKind.Transfer => $"/transferler/{id}",
        DocumentKind.CountSession => $"/sayim/{id}",
        DocumentKind.GoodsReceipt => $"/mal-kabul/{id}",
        DocumentKind.PutawayList => $"/raflama/{id}",
        _ => null,
    };

    /// <summary>
    /// One side of a line (K3): "AA01 · DEPO1 · Kutulu" for a shelf, "Gelenler · DEPO1" for an area, "Ayrılanlar AYR-000001 ·
    /// DEPO1" for a document area, <see cref="None"/> when the line has no such side. The condition is left out where the
    /// card does not track it (Belirtilmemiş).
    /// </summary>
    public static string Place(
        string? binCode, BinKind? binKind, string? branchCode, string? conditionName, bool conditionUnspecified,
        DocumentKind documentKind = DocumentKind.None, Guid documentId = default, string? documentCode = null)
    {
        if (binCode is null || binKind is null)
        {
            return None;
        }

        var bin = Bin(binCode, binKind.Value, documentKind, documentId, documentCode);

        var parts = new List<string>(3) { bin };
        if (!string.IsNullOrEmpty(branchCode))
        {
            parts.Add(branchCode);
        }

        if (!conditionUnspecified && !string.IsNullOrEmpty(conditionName))
        {
            parts.Add(conditionName);
        }

        return string.Join(" · ", parts);
    }

    /// <summary>A bin as a row names it: the shelf's code, or the area's name with its document ("Ayrılanlar AYR-000001").</summary>
    public static string Bin(string binCode, BinKind binKind, DocumentKind documentKind = DocumentKind.None, Guid documentId = default, string? documentCode = null)
    {
        var bin = binKind == BinKind.Shelf ? binCode : AreaName(binKind);
        return documentKind == DocumentKind.None ? bin : $"{bin} {DocumentCode(documentKind, documentId, documentCode)}";
    }

    /// <summary>"24 Adet", or "2 Koli (= 24 Adet)" when the line was entered in another unit.</summary>
    public static string Quantity(decimal quantity, string? baseUnit, decimal? enteredQuantity = null, string? enteredUnit = null)
    {
        var inBase = Join(Number(quantity), baseUnit);
        return enteredQuantity is { } entered && !string.IsNullOrEmpty(enteredUnit) && !string.Equals(enteredUnit, baseUnit, StringComparison.Ordinal)
            ? $"{Join(Number(entered), enteredUnit)} (= {inBase})"
            : inBase;
    }

    /// <summary>Whether a line's price is what was paid for the goods (an entry, an opening): the purchase price (K2).</summary>
    /// <remarks>
    /// The one list (T2-01, K13): the engine's <c>MovementRules.PriceIsCost</c> reads it, so a kind whose price is a cost is
    /// added here only. The price of a purchase line is per entered unit; the batch keeps its cost per base unit.
    /// </remarks>
    public static bool PriceIsPurchase(MovementKind kind) => kind is MovementKind.Receipt or MovementKind.OpeningBalance or MovementKind.GoodsReceipt;

    /// <summary>Whether a line's price is what the goods were sold for (a sale, an internal use, a delivery): the sale price (K2).</summary>
    public static bool PriceIsSale(MovementKind kind) => kind is MovementKind.Sale or MovementKind.InternalUse or MovementKind.Deliver;

    /// <summary>
    /// Whether a movement is put right on the transfer's own screen and never by the general "Geri al" (T2-06, K3): the vehicle
    /// that left, the goods taken over, what was decided on goods that did not arrive, and a transfer's goods put back on a shelf.
    /// A transfer's picking is undone like any other.
    /// </summary>
    /// <remarks>The one list: the engine's reversal refuses by it, and the movement's detail hides the button by it.</remarks>
    public static bool IsCorrectedByTransfer(MovementKind kind, DocumentKind document) =>
        kind is MovementKind.TransferDispatch or MovementKind.TransferReceipt or MovementKind.TransferReturn or MovementKind.TransferLoss
        || (kind == MovementKind.Unreserve && document == DocumentKind.Transfer);

    /// <summary>A quantity the Turkish way, with at most three decimals: 1,5.</summary>
    public static string Number(decimal value) => value.ToString("0.###", Turkish);

    private static string Join(string number, string? unit) => string.IsNullOrEmpty(unit) ? number : $"{number} {unit}";
}
