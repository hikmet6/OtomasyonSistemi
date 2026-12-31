using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A stock place at a location: a shelf bin (Raf) or one of the five special areas (Alan), told apart by
/// <see cref="Kind"/>. Stock (issue 10) points at <see cref="Id"/>, so the code of a shelf may change.
/// </summary>
internal sealed class Bin : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>The location (Organization module); no foreign key across modules, checked when the bin is opened.</summary>
    public Guid BranchId { get; set; }

    public BinKind Kind { get; set; }

    /// <summary>Uppercase ASCII, unique within the location; a special area's code is fixed.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary><see cref="NaturalCode.SortKey"/> of <see cref="Code"/>, so the database sorts AA2 before AA10.</summary>
    public string SortKey { get; set; } = string.Empty;

    public string? Note { get; set; }

    /// <summary>An inactive shelf keeps its code (it cannot be opened again) and takes no new stock; areas are always active.</summary>
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// The count (Sayım, issue 12) holding the bin; while set, no goods go out of it (<c>Stock.CountLockPolicy</c>). No
    /// foreign key: the count belongs to issue 12.
    /// </summary>
    public Guid? CountLockId { get; set; }

    /// <summary>
    /// Changes with an edit of the shelf (<see cref="BinWriter"/>); the edit window sends back the one it opened. Not a SQL
    /// <c>rowversion</c>: a count writes <see cref="CountLockId"/> on the same row and must not make an open window stale.
    /// </summary>
    public byte[] RowVersion { get; set; } = BinRules.NewRowVersion();

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
