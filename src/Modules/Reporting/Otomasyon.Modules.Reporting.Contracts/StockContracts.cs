using System.Text.Json.Serialization;

namespace Otomasyon.Modules.Reporting.Contracts;

/// <summary>One storage condition's share of the goods on shelves and in Gelenler, in priority order.</summary>
public sealed record ReportConditionQuantity(Guid ConditionId, string Name, decimal Quantity);

/// <summary>
/// Stok Durumu, Liste (issue 15, K6): one card at one location, in its base unit. <see cref="Available"/> (Satılabilir)
/// is the location's shelves plus Gelenler less <see cref="Allocated"/>; both are null when a filter keeps only some of its
/// balances (a shelf, an area, a condition, receipt days), since an allocation names none of these. The areas stand
/// apart. <see cref="AvailableByCondition"/> splits the location's goods, allocated ones too, in priority order.
/// </summary>
public sealed record StockStatusRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    string? CategoryName,
    string BaseUnit,
    Guid BranchId,
    string BranchCode,
    decimal Shelf,
    decimal Incoming,
    decimal? Available,
    decimal Outgoing,
    decimal Reserved,
    decimal Damaged,
    decimal InTransit,
    IReadOnlyList<ReportConditionQuantity> AvailableByCondition)
{
    /// <summary>Tahsisli (T2-03): what open orders hold of the goods on the location's shelves and in its Gelenler.</summary>
    public decimal? Allocated { get; init; }

    /// <summary>
    /// Kontrolde (T2-01, K12): goods that came on a receipt waiting for its control, counted if counted, else as on the
    /// document. Not stock: not in <see cref="Available"/>, not in the balances.
    /// </summary>
    public decimal InControl { get; init; }
}

/// <summary>A page of Stok Durumu; the total is exact.</summary>
public sealed record StockStatusList(IReadOnlyList<StockStatusRow> Items, int Total);

/// <summary>
/// Stok Durumu, Ayrıntılı Liste (issue 15): one balance (card, bin, condition, batch, document). <see cref="Place"/> is
/// the shelf's code, or the area's name with its document ("Ayrılanlar AYR-000001"). <see cref="Condition"/> names the condition,
/// "Belirtilmemiş" for a card that does not track it. <see cref="UnitCost"/> is the batch's purchase cost ("Alış maliyeti"), written only
/// for <c>Inventory.Cost.View</c> (K2).
/// </summary>
public sealed record StockBalanceRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BaseUnit,
    Guid BranchId,
    string BranchCode,
    Guid BinId,
    string BinCode,
    int BinKind,
    string Place,
    string? Condition,
    DateOnly? ReceiptDate,
    string? LotNo,
    int DocumentKind,
    Guid DocumentId,
    string Document,
    string? DocumentLink,
    decimal Quantity)
{
    /// <summary>The balance's batch: the price dialog of Stok Durumu writes its purchase price (T2-01, K10).</summary>
    public Guid BatchId { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public ReportPrice? UnitCost { get; init; }

    /// <summary>The card's brand: with the full code it names the card (Marka + Tam kod), review 15 M5.</summary>
    public string? BrandName { get; init; }
}

/// <summary>A page of balances; the total is exact.</summary>
public sealed record StockBalanceList(IReadOnlyList<StockBalanceRow> Items, int Total);

/// <summary>
/// Raf İçeriği (issue 15): what stands in a bin, the bins in their shelf order (<c>SortKey</c>). No price: the purchase
/// cost is Stok Durumu's alone.
/// </summary>
public sealed record BinContentsReportRow(
    Guid BranchId,
    string BranchCode,
    Guid BinId,
    string BinCode,
    int BinKind,
    string Place,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BaseUnit,
    string? Condition,
    DateOnly? ReceiptDate,
    string? LotNo,
    int DocumentKind,
    Guid DocumentId,
    string Document,
    string? DocumentLink,
    decimal Quantity)
{
    /// <summary>The card's brand: with the full code it names the card (Marka + Tam kod), review 15 M5.</summary>
    public string? BrandName { get; init; }
}

/// <summary>A page of Raf İçeriği; the total is exact.</summary>
public sealed record BinContentsReportList(IReadOnlyList<BinContentsReportRow> Items, int Total);
