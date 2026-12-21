using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A putaway list (Raflama listesi, T2-02): a thin header over Gelenler. It writes, holds and locks no stock; its lines
/// are the plan (product, condition, quantity, suggested shelf), and what was shelved is the ledger's Move lines that name
/// it as their document (ADR 0009). <see cref="Id"/> is made from the form's key (<c>PutawayRules.IdFor</c>). Never deleted.
/// </summary>
internal sealed class PutawayList : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>RL-000001</c>; unique in the company, from the <c>PutawayCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The location whose Gelenler the goods lie in.</summary>
    public Guid BranchId { get; set; }

    /// <summary>The document the goods came with (a goods receipt), when the list was opened for one; None otherwise.</summary>
    public DocumentKind SourceDocumentKind { get; set; }

    public Guid SourceDocumentId { get; set; }

    public string? Note { get; set; }

    /// <summary>Null while open. Completed and NothingLeft are set (and Completed undone) by reads, against the ledger.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Who closed it with "Listeyi kapat"; null when the system closed it.</summary>
    public Guid? ClosedBy { get; set; }

    public PutawayCloseKind? CloseKind { get; set; }

    public string? CloseReason { get; set; }

    /// <summary>Changes with every write of the row; a shelving updates the row first, so shelvings of one list queue up.</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A line of a putaway list: one per product and condition, in base units. Written once when the list opens and never
/// changed: the suggestion is stored as it was (K3), what was shelved is read from the ledger (K4).
/// </summary>
internal sealed class PutawayListLine
{
    public Guid Id { get; set; }

    public Guid ListId { get; set; }

    /// <summary>1, 2, … in the order the list was opened with.</summary>
    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    public Guid ConditionId { get; set; }

    public decimal PlannedQuantity { get; set; }

    /// <summary>The shelf suggested when the list opened; null when the product stood on no usable shelf ("Raf seçin").</summary>
    public Guid? SuggestedBinId { get; set; }
}
