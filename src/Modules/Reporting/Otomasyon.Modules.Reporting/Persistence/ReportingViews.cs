using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Reporting.Persistence;

/// <summary>
/// <c>reporting.Movements</c>: one row per stock movement. <see cref="BranchId"/> is its location, and
/// <see cref="ToBranchId"/> the one the goods arrived at when a transfer is taken over, the only movement at two locations
/// (T2-06); <see cref="ReversedByMovementId"/> is the reversal of this movement, if any.
/// </summary>
internal sealed class MovementRecord
{
    public Guid MovementId { get; set; }

    public Guid CompanyId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public MovementKind Kind { get; set; }

    public string? Reason { get; set; }

    public string? Note { get; set; }

    public Guid? PartyId { get; set; }

    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    public string? DocumentCode { get; set; }

    public Guid? ReversesMovementId { get; set; }

    public Guid? ReversedByMovementId { get; set; }

    public int LineCount { get; set; }

    public Guid? BranchId { get; set; }

    public Guid? ToBranchId { get; set; }
}

/// <summary>
/// <c>reporting.MovementLines</c>: one row per ledger line with its movement's header, the names of its bins and
/// conditions, its batch and its document codes. <see cref="BranchId"/> and <see cref="ToBranchId"/> are the movement's: the
/// source bin is at the first, the target bin at the second when there is one.
/// </summary>
internal sealed class MovementLineRecord
{
    public Guid LineId { get; set; }

    public Guid MovementId { get; set; }

    public int LineNo { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public MovementKind Kind { get; set; }

    public string? Reason { get; set; }

    public string? Note { get; set; }

    public Guid? PartyId { get; set; }

    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    public string? DocumentCode { get; set; }

    public Guid? ReversesMovementId { get; set; }

    public Guid? ReversedByMovementId { get; set; }

    public Guid ProductId { get; set; }

    public decimal Quantity { get; set; }

    public Guid? EnteredUnitId { get; set; }

    public decimal? EnteredQuantity { get; set; }

    public Guid? BranchId { get; set; }

    public Guid? ToBranchId { get; set; }

    public Guid? FromBinId { get; set; }

    public string? FromBinCode { get; set; }

    public BinKind? FromBinKind { get; set; }

    public Guid? FromConditionId { get; set; }

    public string? FromConditionName { get; set; }

    public bool? FromConditionUnspecified { get; set; }

    public DocumentKind FromDocumentKind { get; set; }

    public Guid FromDocumentId { get; set; }

    public string? FromDocumentCode { get; set; }

    public Guid? ToBinId { get; set; }

    public string? ToBinCode { get; set; }

    public BinKind? ToBinKind { get; set; }

    public Guid? ToConditionId { get; set; }

    public string? ToConditionName { get; set; }

    public bool? ToConditionUnspecified { get; set; }

    public DocumentKind ToDocumentKind { get; set; }

    public Guid ToDocumentId { get; set; }

    public string? ToDocumentCode { get; set; }

    public Guid BatchId { get; set; }

    public DateOnly? ReceiptDate { get; set; }

    public string? LotNo { get; set; }

    public Guid? SupplierId { get; set; }

    public decimal? BatchUnitCost { get; set; }

    public string? BatchCostCurrency { get; set; }

    public decimal? BatchCostRate { get; set; }

    public decimal? UnitPrice { get; set; }

    public string? PriceCurrency { get; set; }

    public decimal? PriceRate { get; set; }
}

/// <summary><c>reporting.Documents</c>: the documents that carry a code (Müşteri siparişi <c>MS-…</c>, Ayırma <c>AYR-…</c>, Transfer <c>TR-…</c>, Sayım <c>SAY-…</c>).</summary>
internal sealed class DocumentRecord
{
    public DocumentKind Kind { get; set; }

    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;
}

/// <summary>
/// <c>reporting.Allocations</c>: how much of a product the open orders of a location have allocated together (T2-03).
/// Satılabilir is Raf + Gelenler less this; rows at zero are left out.
/// </summary>
internal sealed class AllocationRecord
{
    public Guid ProductId { get; set; }

    public Guid BranchId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// <c>reporting.StockBalances</c>: one row per balance above zero (zero rows are never shown; the filter stays the literal
/// <c>Quantity &gt; 0</c> so the filtered indexes match), with the card, bin, condition and batch it stands for.
/// </summary>
internal sealed class StockBalanceRecord
{
    public Guid QuantId { get; set; }

    public Guid ProductId { get; set; }

    public string? InternalCode { get; set; }

    public string? Designation { get; set; }

    public string? NormalizedDesignation { get; set; }

    public bool? ProductIsActive { get; set; }

    public Guid? BrandId { get; set; }

    public string? BrandName { get; set; }

    public Guid? CategoryId { get; set; }

    public string? CategoryName { get; set; }

    public Guid? BaseUnitId { get; set; }

    public string? BaseUnitName { get; set; }

    public Guid BranchId { get; set; }

    public Guid BinId { get; set; }

    public string? BinCode { get; set; }

    public BinKind BinKind { get; set; }

    public string? SortKey { get; set; }

    public Guid ConditionId { get; set; }

    public string? ConditionName { get; set; }

    public int? ConditionPriority { get; set; }

    public bool? ConditionUnspecified { get; set; }

    public Guid BatchId { get; set; }

    public DateOnly? ReceiptDate { get; set; }

    public string? LotNo { get; set; }

    public Guid? SupplierId { get; set; }

    public decimal? UnitCost { get; set; }

    public string? CostCurrency { get; set; }

    public decimal? CostRate { get; set; }

    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    public string? DocumentCode { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// <c>reporting.PendingReceipts</c> (T2-01, K12): per location and card, what came on receipts waiting for their control
/// (the counted sound and damaged goods of a counted line, else its document quantity), with the card as the stock
/// views name it, so the Stok Durumu filters apply. Only above zero.
/// </summary>
internal sealed class PendingReceiptRecord
{
    public Guid BranchId { get; set; }

    public Guid ProductId { get; set; }

    public string? InternalCode { get; set; }

    public string? Designation { get; set; }

    public string? NormalizedDesignation { get; set; }

    public Guid? BrandId { get; set; }

    public string? BrandName { get; set; }

    public Guid? CategoryId { get; set; }

    public string? CategoryName { get; set; }

    public string? BaseUnitName { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary><c>reporting.CategoryTree</c>: every category with each of its descendants, itself included.</summary>
internal sealed class CategoryTreeRecord
{
    public Guid RootId { get; set; }

    public Guid DescendantId { get; set; }
}
