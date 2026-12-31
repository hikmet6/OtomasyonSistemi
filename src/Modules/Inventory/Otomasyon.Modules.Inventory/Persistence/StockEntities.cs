using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>A storage condition (Muhafaza Durumu); a smaller <see cref="Priority"/> is consumed first.</summary>
internal sealed class StorageCondition : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Setting the name also sets <see cref="SearchKey"/>, which makes names unique regardless of case and Turkish letters.</summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            SearchKey = SearchText.Fold(value, Stock.StorageConditionRules.NameLength);
        }
    }

    public string SearchKey { get; private set; } = string.Empty;

    public int Priority { get; set; }

    /// <summary>What an entry gets when no condition is chosen; exactly one row, never inactive.</summary>
    public bool IsDefault { get; set; }

    /// <summary>The system row "Belirtilmemiş" for untracked categories; exactly one row, never inactive or deleted.</summary>
    public bool IsUnspecified { get; set; }

    /// <summary>An inactive condition takes no new goods; balances already in it stay.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>Moves with every edit of the row; the edit window sends back the one it opened.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A batch (Parti): goods of one product that came in together and carry the same receipt date, lot, supplier, source
/// document and purchase price. <see cref="Fingerprint"/> is those fields hashed (<c>Stock.BatchFingerprint</c>).
/// </summary>
internal sealed class Batch : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>The stock card (Catalog module); no foreign key across modules.</summary>
    public Guid ProductId { get; set; }

    /// <summary>Giriş Tarihi: FIFO goes by it. There is no production date.</summary>
    public DateOnly ReceiptDate { get; set; }

    public string? LotNo { get; set; }

    /// <summary>The supplier (Parties module) the goods came from; the owner's way to trace a faulty product back.</summary>
    public Guid? SupplierId { get; set; }

    public DocumentKind SourceDocumentKind { get; set; }

    public Guid SourceDocumentId { get; set; }

    public decimal? UnitCost { get; set; }

    public string? CostCurrency { get; set; }

    public decimal? CostRate { get; set; }

    public byte[] Fingerprint { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A write of a batch's purchase price after it came in (Fiyat düzeltmesi, T2-01 K10, owner ruling S2). The batch and the
/// ledger never change (ADR 0007); the price that stands is the correction with the highest <see cref="Sequence"/>, else
/// <see cref="Batch.UnitCost"/>. Per base unit, like the batch. Only added: never changed or deleted.
/// </summary>
internal sealed class BatchCostCorrection
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid BatchId { get; set; }

    /// <summary>1 for the first write of the batch, then one more each time; unique per batch.</summary>
    public int Sequence { get; set; }

    public decimal UnitCost { get; set; }

    public string Currency { get; set; } = "TRY";

    public decimal? Rate { get; set; }

    /// <summary>The price this write replaced; empty when the batch had none.</summary>
    public decimal? PreviousUnitCost { get; set; }

    public string? PreviousCurrency { get; set; }

    public decimal? PreviousRate { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// A balance (Bakiye): how much of a product's batch, in one storage condition (and tied to one document in the
/// document areas), lies in a bin. Written only by the stock posting with single conditional statements (ADR 0007); a
/// balance that reaches zero stays as a row.
/// </summary>
internal sealed class StockQuant
{
    public Guid Id { get; set; }

    public Guid ProductId { get; set; }

    public Guid BinId { get; set; }

    /// <summary>Copied from the bin (it never changes), so totals per location need no join.</summary>
    public Guid BranchId { get; set; }

    /// <summary>Copied from the bin (it never changes).</summary>
    public BinKind BinKind { get; set; }

    public Guid BatchId { get; set; }

    public Guid ConditionId { get; set; }

    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>Kept for screens that ask "has it changed since I opened it"; the write path does not use it.</summary>
    public byte[] RowVersion { get; set; } = [];
}

/// <summary>A stock movement (Hareket): who did what and why. Never changed or deleted; a mistake is undone by a reversal.</summary>
internal sealed class StockMovement : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public MovementKind Kind { get; set; }

    public string? Reason { get; set; }

    public string? Note { get; set; }

    /// <summary>The party (customer or supplier) of the whole operation.</summary>
    public Guid? PartyId { get; set; }

    public DocumentKind DocumentKind { get; set; }

    public Guid DocumentId { get; set; }

    public string? IdempotencyKey { get; set; }

    public byte[]? RequestHash { get; set; }

    /// <summary>
    /// The location the movement happened at (a posting is at one location; the receipt of a transfer has a second,
    /// <see cref="ToBranchId"/>, and this is the sender). Written by the engine; the reports filter on it through an index
    /// instead of working it out from the first line's bins (issue 15, review 15 I-2). Null only for a movement without lines.
    /// </summary>
    public Guid? BranchId { get; set; }

    /// <summary>The location a transfer's goods were taken over at (T2-06, K3); null for every other kind.</summary>
    public Guid? ToBranchId { get; set; }

    /// <summary>The movement this one reverses; a movement is reversed at most once.</summary>
    public Guid? ReversesMovementId { get; set; }

    public List<StockMovementLine> Lines { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// One ledger line: a quantity of a product's batch, in base units, out of a balance (<c>From*</c>), into a balance
/// (<c>To*</c>) or both. Never changed or deleted.
/// </summary>
internal sealed class StockMovementLine
{
    public Guid Id { get; set; }

    public Guid MovementId { get; set; }

    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>In the product's base unit, above zero.</summary>
    public decimal Quantity { get; set; }

    /// <summary>The unit and quantity as entered, for display only.</summary>
    public Guid? EnteredUnitId { get; set; }

    public decimal? EnteredQuantity { get; set; }

    public Guid? FromBinId { get; set; }

    public Guid? FromConditionId { get; set; }

    public DocumentKind FromDocumentKind { get; set; }

    public Guid FromDocumentId { get; set; }

    public Guid? ToBinId { get; set; }

    public Guid? ToConditionId { get; set; }

    public DocumentKind ToDocumentKind { get; set; }

    public Guid ToDocumentId { get; set; }

    /// <summary>The batch moved: the source's on the way out, the new or matching one on the way in.</summary>
    public Guid BatchId { get; set; }

    /// <summary>The line's price: the purchase price of an entry, the sale price of a sale.</summary>
    public decimal? UnitPrice { get; set; }

    public string? PriceCurrency { get; set; }

    public decimal? PriceRate { get; set; }
}
