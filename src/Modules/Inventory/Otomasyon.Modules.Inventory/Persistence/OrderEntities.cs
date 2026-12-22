using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Persistence;

/// <summary>
/// A customer order (Müşteri Siparişi, T2-03), of one of two types. A reservation (Ayırma, issue 11, ADR 0009) is a thin
/// header over the ledger: its quantities are the movements that name it, what is left is its balance in Ayrılanlar. An
/// order (Sipariş) has <see cref="CustomerOrderLine"/>s with the quantities wanted, and the goods stay on their shelves,
/// allocated. <see cref="Id"/> is made from the form's key (<c>ReservationRules.IdFor</c>), not a Guid v7. Never deleted.
/// </summary>
internal sealed class CustomerOrder : IAuditable
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    /// <summary><c>MS-000001</c>, from the <c>CustomerOrderCodes</c> sequence; reservations opened before T2-03 keep their <c>AYR-</c> code.</summary>
    public string Code { get; set; } = string.Empty;

    public required CustomerOrderType Type { get; set; }

    /// <summary>
    /// The kind the ledger and the balances name this document by (K2): Reservation for the ones opened before T2-03,
    /// CustomerOrder for every later one of either type. Never changes, not even when a reservation is converted.
    /// </summary>
    public required DocumentKind DocumentKind { get; set; }

    public OrderPriority Priority { get; set; } = OrderPriority.Normal;

    /// <summary>The location the goods are delivered from. Never changes.</summary>
    public Guid BranchId { get; set; }

    /// <summary>The customer (Parties module); no foreign key across modules. Never changes.</summary>
    public Guid PartyId { get; set; }

    /// <summary>The day the customer wants the goods (an order only); empty when none was agreed.</summary>
    public DateOnly? DeliveryDate { get; set; }

    /// <summary>The last day of a reservation (Istanbul): it holds through it and is expired after it, and never ends by itself. None for an order.</summary>
    public DateOnly? ExpiresAt { get; set; }

    /// <summary>
    /// Null while open. A reservation closes when nothing is left (reads repair it against the balance); an order by
    /// <c>OrderClosure</c> alone, written by the engine and the order service.
    /// </summary>
    public DateTimeOffset? ClosedAt { get; set; }

    public DateTimeOffset? CancelledAt { get; set; }

    public Guid? CancelledBy { get; set; }

    public string? CancelReason { get; set; }

    /// <summary>When a reservation was converted into this order; null for one opened as what it is.</summary>
    public DateTimeOffset? ConvertedAt { get; set; }

    public Guid? ConvertedBy { get; set; }

    public string? Note { get; set; }

    /// <summary>Changes with every write of the row: the version a form carries back (K16).</summary>
    public byte[] RowVersion { get; set; } = [];

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    /// <summary>How the ledger and the balances name it.</summary>
    public DocumentRef Document => new(DocumentKind, Id);
}

/// <summary>
/// What a customer order wants of one product: one row per product. The quantity is in base units and only an order has
/// one; a reservation has a row only to keep its price. What was delivered and what is held is read from the ledger and
/// the balances, never stored here. The price is per entered unit, like the ledger's.
/// </summary>
internal sealed class CustomerOrderLine : IAuditable
{
    public Guid Id { get; set; }

    public Guid OrderId { get; set; }

    /// <summary>1, 2, … in the order the products were added.</summary>
    public int LineNo { get; set; }

    public Guid ProductId { get; set; }

    public decimal? Quantity { get; set; }

    /// <summary>How much of the goods on the location's shelves and in its Gelenler is set aside for this line; no bin, batch or condition is chosen.</summary>
    public decimal AllocatedQuantity { get; set; }

    public Guid? EnteredUnitId { get; set; }

    public decimal? EnteredQuantity { get; set; }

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
/// How much of a product the open orders of a location have allocated together: the sum of their lines, and the row every
/// posting and order operation locks first (K9), so it stays at zero rather than being removed.
/// </summary>
internal sealed class ProductAllocation
{
    public Guid ProductId { get; set; }

    public Guid BranchId { get; set; }

    public decimal Quantity { get; set; }
}

/// <summary>
/// An entry of an order's history (K5): allocation leaves no trace in the ledger and could not be told afterwards. Only
/// added, never changed or deleted. An operation without a movement keeps its form's key and body hash here.
/// </summary>
internal sealed class CustomerOrderEvent
{
    public Guid Id { get; set; }

    public Guid CompanyId { get; set; }

    public Guid OrderId { get; set; }

    public OrderEventKind Kind { get; set; }

    public Guid? ProductId { get; set; }

    public decimal? PreviousQuantity { get; set; }

    public decimal? Quantity { get; set; }

    /// <summary>The stock movement that caused it, when one did.</summary>
    public Guid? MovementId { get; set; }

    public string? Note { get; set; }

    public string? IdempotencyKey { get; set; }

    public byte[]? RequestHash { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }
}
