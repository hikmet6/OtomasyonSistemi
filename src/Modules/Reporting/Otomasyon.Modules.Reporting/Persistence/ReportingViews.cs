using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Reporting.Persistence;

/// <summary>What a movement and each of its lines carry alike, for the filters the two lists of movements share.</summary>
internal interface IMovementFacts
{
    DateTimeOffset CreatedAt { get; }

    Guid? CreatedBy { get; }

    MovementKind Kind { get; }

    Guid? PartyId { get; }

    DocumentKind DocumentKind { get; }

    Guid DocumentId { get; }

    Guid? BranchId { get; }

    Guid? ToBranchId { get; }
}

/// <summary>What a balance and a pending receipt carry alike, for the filters on the location and the card.</summary>
internal interface ICardStockRow
{
    Guid ProductId { get; }

    string? InternalCode { get; }

    string? NormalizedDesignation { get; }

    Guid? BrandId { get; }

    Guid? CategoryId { get; }

    Guid BranchId { get; }
}

/// <summary>
/// <c>reporting.Movements</c>: one row per stock movement. <see cref="BranchId"/> is its location, and
/// <see cref="ToBranchId"/> the one the goods arrived at when a transfer is taken over, the only movement at two locations
/// (T2-06); <see cref="ReversedByMovementId"/> is the reversal of this movement, if any.
/// </summary>
internal sealed class MovementRecord : IMovementFacts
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
internal sealed class MovementLineRecord : IMovementFacts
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
internal sealed class StockBalanceRecord : ICardStockRow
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
internal sealed class PendingReceiptRecord : ICardStockRow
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

/// <summary>
/// <c>reporting.SaleLines</c> (T2-11): the ledger lines that count as sales (Satış and Teslim, S23) with their card. A sale
/// that was undone is not here, whenever it was undone, and neither is its reversal. <see cref="Quantity"/> is in base units;
/// <see cref="Amount"/> is the line's money at the price that stands, four decimals, null when it has no price (0 is a
/// price), and <see cref="Currency"/> is null with it.
/// </summary>
internal sealed class SaleLineRecord
{
    public Guid LineId { get; set; }

    public Guid MovementId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? BranchId { get; set; }

    public Guid? PartyId { get; set; }

    public Guid ProductId { get; set; }

    public decimal Quantity { get; set; }

    public decimal? Amount { get; set; }

    public string? Currency { get; set; }

    public string InternalCode { get; set; } = string.Empty;

    public string Designation { get; set; } = string.Empty;

    public string NormalizedDesignation { get; set; } = string.Empty;

    public bool ProductIsActive { get; set; }

    public Guid BrandId { get; set; }

    public string? BrandName { get; set; }

    public Guid CategoryId { get; set; }

    public Guid BaseUnitId { get; set; }

    public string? BaseUnitName { get; set; }

    public ParseStatus ParseStatus { get; set; }

    public string? EquivalenceKey { get; set; }

    public Guid? EquivalenceRootCategoryId { get; set; }

    public string? EquivalenceRootCategoryName { get; set; }

    public Guid? EquivalenceGroupId { get; set; }
}

/// <summary><c>reporting.Reservations</c> (T2-11): the Ayırma documents (not the orders) with their customer and last day.</summary>
internal sealed class ReservationRecord
{
    public Guid Id { get; set; }

    public string Code { get; set; } = string.Empty;

    /// <summary>The kind its goods lie under: an <c>AYR-</c> document of T1 keeps Reservation, a later one has CustomerOrder.</summary>
    public DocumentKind DocumentKind { get; set; }

    public Guid BranchId { get; set; }

    public Guid PartyId { get; set; }

    /// <summary>The last day it is held for; every Ayırma has one.</summary>
    public DateOnly ExpiresAt { get; set; }
}

/// <summary><c>reporting.Conditions</c> (T2-11): the storage conditions, with which one is the default and which is "Belirtilmemiş".</summary>
internal sealed class ConditionRecord
{
    public Guid Id { get; set; }

    public string Name { get; set; } = string.Empty;

    public int Priority { get; set; }

    public bool IsDefault { get; set; }

    public bool IsUnspecified { get; set; }
}

/// <summary><c>reporting.CategoryTree</c>: every category with each of its descendants, itself included.</summary>
internal sealed class CategoryTreeRecord
{
    public Guid RootId { get; set; }

    public Guid DescendantId { get; set; }
}

/// <summary>
/// <c>reporting.Cards</c> (T2-12): every stock card, sold or not, with what puts it in a bucket of equivalents and the names
/// it is shown by.
/// </summary>
internal sealed class CardRecord
{
    public Guid ProductId { get; set; }

    public string InternalCode { get; set; } = string.Empty;

    public string Designation { get; set; } = string.Empty;

    public string NormalizedDesignation { get; set; } = string.Empty;

    public bool IsActive { get; set; }

    public string? BrandName { get; set; }

    public Guid CategoryId { get; set; }

    public Guid BaseUnitId { get; set; }

    public string? BaseUnitName { get; set; }

    public bool AllowsFraction { get; set; }

    public ParseStatus ParseStatus { get; set; }

    public string? EquivalenceKey { get; set; }

    public Guid? EquivalenceRootCategoryId { get; set; }

    public string? EquivalenceRootCategoryName { get; set; }

    public Guid? EquivalenceGroupId { get; set; }
}

/// <summary><c>reporting.Categories</c> (T2-12): the category tree with each category's own target months, null when it takes them from above.</summary>
internal sealed class CategoryRecord
{
    public Guid Id { get; set; }

    public Guid? ParentId { get; set; }

    public string Name { get; set; } = string.Empty;

    public int? TargetMonths { get; set; }
}
