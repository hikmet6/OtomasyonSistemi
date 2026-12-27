using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A pick list (Toplama listesi, T2-04 K1): what to fetch from the shelves for a source document. It holds and locks no
/// stock; its lines are the plan, and what was picked is the ledger's Pick lines its <see cref="PickListPick"/> rows name.
/// <see cref="Id"/> is made from the form's key (<c>PickRules.IdFor</c>). Never deleted; a source has at most one open list.
/// </summary>
internal sealed class PickList : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>TL-000001</c>; unique in the company, from the <c>PickListCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The location the goods are picked at: the source's.</summary>
    public Guid BranchId { get; set; }

    /// <summary>What the goods are picked for: today a customer order (its own ledger kind); a transfer later.</summary>
    public DocumentKind SourceDocumentKind { get; set; }

    public Guid SourceDocumentId { get; set; }

    public string? Note { get; set; }

    /// <summary>Null while open. Completed and SourceDone are set (and undone) by reads, against the ledger and the source.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Who closed it with "Listeyi kapat"; null when the system closed it.</summary>
    public Guid? ClosedBy { get; set; }

    public PickCloseKind? CloseKind { get; set; }

    public string? CloseReason { get; set; }

    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A line of a pick list: one per product, shelf, batch and condition, in base units. Written once when the list opens and
/// never changed: the suggestion stays as it was, whatever the worker takes instead.
/// </summary>
internal sealed class PickListLine
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    /// <summary>1, 2, … in shelf order.</summary>
    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    public Guid ConditionId { get; set; }

    public Guid? BatchId { get; set; }

    /// <summary>The place suggested when the list opened; null when no usable shelf covered the quantity ("Raf seçin").</summary>
    public Guid? SuggestedBinId { get; set; }

    public decimal PlannedQuantity { get; set; }
}

/// <summary>
/// How much of a line a movement picked (K1): the movement's document is the order, so the list is known only here. The
/// shelf, batch and condition are read from the ledger; a movement that was reversed does not count.
/// </summary>
internal sealed class PickListPick
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    public Guid LineId { get; set; }

    public Guid MovementId { get; set; }

    public decimal Quantity { get; set; }
}
