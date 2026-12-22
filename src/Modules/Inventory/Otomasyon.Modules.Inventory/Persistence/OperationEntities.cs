using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A reservation (Ayırma, issue 11, ADR 0009): a thin header over the ledger. Its lines are the movements that name it
/// (<c>DocumentRef(DocumentKind.Reservation, Id)</c>), and what is left is its balance in Ayrılanlar; nothing here is counted twice.
/// <see cref="Id"/> is made from the form's key (<c>ReservationRules.IdFor</c>), not a Guid v7.
/// </summary>
internal sealed class CustomerOrder : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>AYR-000001</c>; unique in the company, from the <c>ReservationCodes</c> sequence.</summary>
    public string Code { get; set; } = string.Empty;

    /// <summary>The location: the goods were taken from its shelves and lie in its Ayrılanlar.</summary>
    public Guid BranchId { get; set; }

    /// <summary>The customer (Parties module); no foreign key across modules. Never changes.</summary>
    public Guid PartyId { get; set; }

    /// <summary>The last day (Istanbul): it holds through it and is expired after it, and never ends by itself.</summary>
    public DateOnly ExpiresAt { get; set; }

    /// <summary>Set when nothing is left after a delivery or a cancellation; null while open. Reads repair it against the balance.</summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public string? Note { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>
/// A reason (Gerekçe) offered by a stock form of its <see cref="Scope"/>. The movement records its name as text, so a
/// later rename or retirement never changes the ledger. Never deleted.
/// </summary>
internal sealed class StockReason : IAuditable
{
    private string name = string.Empty;

    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary>Setting the name also sets <see cref="SearchKey"/>, unique per company and scope regardless of case and Turkish letters.</summary>
    public string Name
    {
        get => name;
        set
        {
            name = value;
            SearchKey = Operations.StockReasonRules.Key(value);
        }
    }

    public string SearchKey { get; private set; } = string.Empty;

    public StockReasonScope Scope { get; set; }

    /// <summary>The form asks for a note with it ("Diğer").</summary>
    public bool RequiresNote { get; set; }

    public int SortOrder { get; set; }

    public bool IsActive { get; set; } = true;

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}
