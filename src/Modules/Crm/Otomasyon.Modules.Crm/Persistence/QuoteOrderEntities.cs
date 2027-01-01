using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Crm.Persistence;

/// <summary>How far a <see cref="QuoteOrder"/> is. Stored: never renumber.</summary>
internal enum QuoteOrderProgress
{
    /// <summary>Written before the order is asked for; what it takes counts as taken.</summary>
    Pending = 1,

    /// <summary>The order exists and its number stands here.</summary>
    Done = 2,
}

/// <summary>
/// An order made of a quote's revision. It is written first and its order made after it, only from what stands here, so that whatever
/// cuts the way it can be gone again (ADR 0030). A quote has at most one that is pending.
/// </summary>
internal sealed class QuoteOrder : IAuditable
{
    /// <summary>Made from the key of the form; the key of the order is made from it.</summary>
    public Guid Id { get; set; }

    public Guid QuoteId { get; set; }

    public Guid RevisionId { get; set; }

    /// <summary>The digest of the form, so the same key with another form is refused.</summary>
    public byte[] RequestHash { get; set; } = [];

    public QuoteOrderProgress State { get; set; }

    public Guid BranchId { get; set; }

    public DateOnly? DeliveryDate { get; set; }

    public OrderPriority Priority { get; set; }

    /// <summary>The note of the order as it is sent, the quote's number in it.</summary>
    public string Note { get; set; } = string.Empty;

    /// <summary>The order, by id only: it belongs to the Inventory module.</summary>
    public Guid? OrderId { get; set; }

    public string? OrderCode { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }
}

/// <summary>What an order takes of a line of the quote; at the same place in the form it came with and in the order's.</summary>
internal sealed class QuoteOrderLine
{
    public Guid QuoteOrderId { get; set; }

    /// <summary>From 1.</summary>
    public int LineNo { get; set; }

    public Guid LineId { get; set; }

    /// <summary>The line's card, or the one it was tied to then.</summary>
    public Guid ProductId { get; set; }

    public Guid UnitId { get; set; }

    public decimal Quantity { get; set; }

    /// <summary>The line's net price, per <see cref="UnitId"/>.</summary>
    public decimal UnitPrice { get; set; }

    public string Currency { get; set; } = string.Empty;
}
