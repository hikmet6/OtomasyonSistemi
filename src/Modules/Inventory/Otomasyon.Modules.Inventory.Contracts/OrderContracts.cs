namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>What a customer order (Müşteri Siparişi) is. The numbers are stored; never renumber them.</summary>
public enum CustomerOrderType
{
    /// <summary>Ayırma: the goods lie in Ayrılanlar until a last day; its quantities are the ledger's (ADR 0009).</summary>
    Reservation = 1,

    /// <summary>Sipariş: wanted quantities; the goods stay on their shelves, allocated as far as they are there.</summary>
    Order = 2,
}

/// <summary>How pressing an order is. The numbers are stored; never renumber them.</summary>
public enum OrderPriority
{
    Normal = 1,

    /// <summary>Acil: its allocation is trimmed last; it never takes another order's.</summary>
    Urgent = 2,
}

/// <summary>What an entry of an order's history says. The numbers are stored; never renumber them.</summary>
public enum OrderEventKind
{
    Created = 1,
    LinesAdded = 2,
    QuantityChanged = 3,

    /// <summary>Free goods were allocated to the order.</summary>
    Allocated = 4,

    /// <summary>The order gave allocated goods back (a smaller quantity, a cancellation).</summary>
    AllocationReleased = 5,

    /// <summary>A stock movement took goods the order had allocated (waste, a count, a permitted sale); they wait again.</summary>
    AllocationTrimmed = 6,

    Converted = 7,
    Cancelled = 8,
    HeaderChanged = 9,
    Reopened = 10,
}

/// <summary>The bounds of an order's form (defaults changeable later). Screens bound their fields with these; the API enforces them.</summary>
public static class OrderLimits
{
    public const int MaxLines = 500;

    /// <summary>How many days ahead a delivery date may lie.</summary>
    public const int MaxDeliveryDays = 365;

    public const int ReasonLength = 200;

    public const int NoteLength = 500;
}

/// <summary>An order that has goods of a product allocated: in the 409 of an operation that would have taken them (its <c>orders</c>).</summary>
public sealed record AllocatedOrder(Guid Id, string Code, decimal Quantity);
