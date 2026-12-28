using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A count task (Sayım görevi, T2-05 K1): a shelf that waits to be counted because goods were not found on it. It locks
/// nothing and is named by its shelf; a shelf has at most one open task. Written only while the shelf's row is held.
/// </summary>
internal sealed class CountTask
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid BranchId { get; set; }

    public Guid BinId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    /// <summary>Null while open.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    /// <summary>Who approved or finished the count, withdrew the last mark or closed the shelf.</summary>
    public Guid? ClosedBy { get; set; }

    public CountTaskCloseKind? CloseKind { get; set; }

    /// <summary>The approved count that closed it.</summary>
    public Guid? CountId { get; set; }
}

/// <summary>
/// A "Bulunamadı" mark (T2-05 K1): a pick list line's goods were not on a shelf, or not all of them. The quantities are the
/// server's at that moment, in base units; that it was "Eksik" is derived (<c>ShelfMissRules.IsShort</c>). Never deleted;
/// a mistaken one is withdrawn while its task is open.
/// </summary>
internal sealed class ShelfMiss
{
    /// <summary>Made from the form's key (<c>ShelfMissRules.IdFor</c>).</summary>
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid TaskId { get; set; }

    public Guid PickListId { get; set; }

    public Guid LineId { get; set; }

    public Guid BinId { get; set; }

    public Guid ProductId { get; set; }

    public Guid ConditionId { get; set; }

    public Guid? BatchId { get; set; }

    /// <summary>What the line still had to pick.</summary>
    public decimal MissingQuantity { get; set; }

    /// <summary>What the line had picked from this shelf.</summary>
    public decimal PickedQuantity { get; set; }

    /// <summary>What the system had of the product and condition on the shelf.</summary>
    public decimal SystemQuantity { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? WithdrawnAt { get; set; }

    public Guid? WithdrawnBy { get; set; }
}
