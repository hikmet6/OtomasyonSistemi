using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A transfer (T2-06, K5): goods one location sends to another. Its row says who asked for what and where it stands; the goods
/// themselves are the ledger's, under <c>DocumentKind.Transfer</c>: what was picked, sent and taken over is read from there and
/// never stored here. Opening one holds no stock. <see cref="Id"/> is made from the form's key (<c>TransferRules.IdFor</c>).
/// Never deleted.
/// </summary>
internal sealed class Transfer : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>TR-000001</c>; unique in the company, from the <c>TransferCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The location that sends: the goods are its own until they are taken over.</summary>
    public Guid SourceBranchId { get; set; }

    /// <summary>The location that receives; never the source.</summary>
    public Guid TargetBranchId { get; set; }

    /// <summary>
    /// The customer order it fetches goods for (Bağlı transfer, T2-08, K1): it goes to that order's location, its lines hold what
    /// they ask for at the sender, and what arrives is the order's. Null for every other transfer. Written once, never changed,
    /// not even by a cancellation of either: what the tie means is read from the order as it stands.
    /// </summary>
    public Guid? OrderId { get; set; }

    public TransferStatus Status { get; set; }

    public string? Note { get; set; }

    /// <summary>When the first vehicle left.</summary>
    public DateTimeOffset? DispatchedAt { get; set; }

    /// <summary>When nothing of it was on the way any more.</summary>
    public DateTimeOffset? ReceivedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? CancelledBy { get; set; }

    public string? CancelReason { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A dispatch slip (Sevk fişi, T2-06 K5, owner answer S31): the numbered paper that goes with the vehicle, one for every
/// "Araç çıktı"; the transfer keeps its own number. A thin record over that movement: what left is the ledger's. Only added,
/// never changed.
/// </summary>
internal sealed class TransferDispatchSlip
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>SF-000001</c>; one series for every location, from the <c>DispatchSlipCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid TransferId { get; set; }

    /// <summary>The movement of "Araç çıktı"; each has exactly one slip.</summary>
    public Guid MovementId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}

/// <summary>
/// Goods the receiver reports that nobody sent (Fazla mal, T2-06 K5, K18): more of a product, or something else. It moves
/// nothing by itself; the sender adds the goods to the transfer, once, or rejects the report with a reason.
/// <see cref="Id"/> is made from the form's key (<c>TransferRules.SurplusIdFor</c>). Never deleted.
/// </summary>
internal sealed class TransferSurplus
{
    public Guid Id { get; set; }

    public Guid TransferId { get; set; }

    public Guid ProductId { get; set; }

    /// <summary>In base units.</summary>
    public decimal Quantity { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public TransferSurplusState State { get; set; }

    public DateTimeOffset? ResolvedAt { get; set; }

    public Guid? ResolvedBy { get; set; }

    /// <summary>Why it was rejected.</summary>
    public string? ResolveReason { get; set; }

    /// <summary>The movement of "Sevke ekle", which has a slip of its own.</summary>
    public Guid? MovementId { get; set; }
}

/// <summary>
/// A line of a transfer: how much of a product was asked for, in base units. One line per product; what it asks for is written
/// once.
/// </summary>
internal sealed class TransferLine
{
    public Guid Id { get; set; }

    public Guid TransferId { get; set; }

    /// <summary>1, 2, … as the form listed them.</summary>
    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>
    /// What the sender's shelves hold for it and nobody else may take (T2-08, K2): a part of the location's
    /// <see cref="ProductAllocation"/>, only while a bound transfer is being prepared; always zero in any other transfer.
    /// </summary>
    public decimal AllocatedQuantity { get; set; }
}
