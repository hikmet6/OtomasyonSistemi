using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A shelf count (Sayım, issue 12, ADR 0010): one shelf, its lock (<c>Bin.CountLockId = Id</c>) and its state. It never
/// holds the system quantity; the counter's lines are <see cref="CountLine"/>, what was compared at the close is
/// <see cref="CountResult"/>, and the correction is the <c>CountAdjustment</c> movement carrying this count.
/// <see cref="Id"/> is made from the form's key (<c>CountRules.IdFor</c>), not a Guid v7.
/// </summary>
internal sealed class CountSession : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>SAY-000001</c>; unique in the company, from the <c>CountCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    public Guid BranchId { get; set; }

    public Guid BinId { get; set; }

    public CountStatus Status { get; set; }

    /// <summary>Written when starting.</summary>
    public string? Note { get; set; }

    /// <summary>Why the approver sent it back ("Yeniden say"); the counter sees it.</summary>
    public string? ReturnNote { get; set; }

    public DateTimeOffset? SubmittedAt { get; set; }

    public Guid? SubmittedBy { get; set; }

    /// <summary>
    /// When it was approved, cancelled or closed without a difference; <see cref="ReviewedBy"/> is empty on that last close. Of an
    /// open count of an area, when it was last sent back: its counting began again then (T2-10). An open shelf count has none.
    /// </summary>
    public DateTimeOffset? ReviewedAt { get; set; }

    public Guid? ReviewedBy { get; set; }

    /// <summary>The reason chosen at the approval; <see cref="ReasonText"/> is the movement's reason text.</summary>
    public Guid? ReasonId { get; set; }

    public string? ReasonText { get; set; }

    /// <summary>
    /// The key of the approval that closed it: the same approval sent again is answered with its first result, also when it
    /// wrote no movement because nothing differed any more (review 12, M-2).
    /// </summary>
    public string? ApprovalKey { get; set; }

    /// <summary>Set when it closes: whether a difference was written.</summary>
    public bool? HadDifference { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A line the counter entered: a work sheet, not a ledger (changed and deleted while counting). <see cref="Id"/> is made by
/// the client, so a send repeated after a lost answer writes it once. The same product may be on several lines; they add up.
/// </summary>
internal sealed class CountLine : IAuditable
{
    public Guid Id { get; set; }

    public Guid SessionId { get; set; }

    public Guid ProductId { get; set; }

    public Guid ConditionId { get; set; }

    /// <summary>In the card's base unit; more than zero.</summary>
    public decimal Quantity { get; set; }

    /// <summary>The unit and quantity as the counter typed them, for showing back.</summary>
    public Guid? EnteredUnitId { get; set; }

    public decimal? EnteredQuantity { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// What a count compared, per (product, condition): the system's quantity and the counted total; a key zero on both sides is
/// not written. A shelf's are written at the close. An area's are written at the finish, since it opens then, and wait for the
/// approval, which writes this very difference (T2-10, K2); sent back or cancelled, they are deleted. Those of a closed count
/// are never changed: the difference report and the audit trail read them.
/// </summary>
internal sealed class CountResult
{
    public Guid SessionId { get; set; }

    public Guid ProductId { get; set; }

    public Guid ConditionId { get; set; }

    public decimal SystemQuantity { get; set; }

    public decimal CountedQuantity { get; set; }
}
