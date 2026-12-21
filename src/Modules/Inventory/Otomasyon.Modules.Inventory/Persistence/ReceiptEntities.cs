using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A goods receipt (Mal kabul, T2-01 K1): goods that came from a supplier to a location, entered and counted line by line.
/// It writes no stock until the control is finished, which posts one <c>GoodsReceipt</c> movement. <see cref="Id"/> is made
/// from the form's key (<c>ReceiptRules.IdFor</c>). It is never deleted; a cancelled receipt stays.
/// </summary>
internal sealed class GoodsReceipt : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>MK-000001</c>; unique in the company, from the <c>ReceiptCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid BranchId { get; set; }

    public Guid SupplierId { get; set; }

    /// <summary>The supplier's invoice or delivery note number, if any.</summary>
    public string? ExternalNo { get; set; }

    /// <summary>The day the goods came: the Giriş Tarihi of the batches the control opens (owner ruling S1).</summary>
    public DateOnly ArrivalDate { get; set; }

    public string? Note { get; set; }

    public ReceiptStatus Status { get; set; }

    public DateTimeOffset? ControlledAt { get; set; }

    public Guid? ControlledBy { get; set; }

    /// <summary>Set when it is controlled and no discrepancy is open or waiting to be returned; emptied when a decision is undone.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? CancelledBy { get; set; }

    public string? CancelReason { get; set; }

    /// <summary>Moves with every line change too: finishing the control from an older read is a conflict.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A line of a receipt (K3): one product, lot and condition, in the card's base unit. <see cref="Id"/> is made by the
/// client, so a send repeated after a lost answer writes it once. Empty counts are "not counted yet"; zero is a count.
/// </summary>
internal sealed class GoodsReceiptLine : IAuditable
{
    public Guid Id { get; set; }

    public Guid ReceiptId { get; set; }

    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>Always set: the card's default condition or Belirtilmemiş when it was not chosen.</summary>
    public Guid? ConditionId { get; set; }

    public string? LotNo { get; set; }

    /// <summary>What the supplier's document says; zero for goods that came without being on it.</summary>
    public decimal DocumentQuantity { get; set; }

    public decimal? CountedSound { get; set; }

    public decimal? CountedDamaged { get; set; }

    /// <summary>The purchase price per base unit, kept only from someone with the cost permission.</summary>
    public decimal? UnitPrice { get; set; }

    public string? Currency { get; set; }

    public decimal? Rate { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A discrepancy the control found on a line (K8): a shortage, an excess or damaged goods, for its whole quantity. A
/// decision (and the movement it writes, if any) closes it; undoing the decision opens it again.
/// </summary>
internal sealed class GoodsReceiptDiscrepancy
{
    public Guid Id { get; set; }

    public Guid ReceiptId { get; set; }

    public Guid LineId { get; set; }

    public DiscrepancyType Type { get; set; }

    public decimal Quantity { get; set; }

    public DiscrepancyStatus Status { get; set; }

    public DateTimeOffset? DecidedAt { get; set; }

    public Guid? DecidedBy { get; set; }

    public DateTimeOffset? ReturnedAt { get; set; }

    public Guid? ReturnedBy { get; set; }

    public string? Note { get; set; }

    /// <summary>The movement of the decision or the return, while it stands.</summary>
    public Guid? MovementId { get; set; }

    public byte[] RowVersion { get; set; } = [];
}
