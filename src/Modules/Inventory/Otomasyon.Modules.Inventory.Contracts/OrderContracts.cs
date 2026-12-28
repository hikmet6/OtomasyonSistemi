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

    /// <summary>
    /// The order holds less on the shelves: it gave goods back (a smaller quantity, a cancellation), or its own goods left
    /// the shelf for it, which the note says.
    /// </summary>
    AllocationReleased = 5,

    /// <summary>A stock movement took goods the order had allocated (waste, a count, a permitted sale); they wait again.</summary>
    AllocationTrimmed = 6,

    Converted = 7,
    Cancelled = 8,
    HeaderChanged = 9,
    Reopened = 10,

    /// <summary>Depodan istendi (T2-08): goods were asked for from another location, by the transfer the note names.</summary>
    Requested = 11,

    /// <summary>Depodan geldi: goods of such a transfer were taken over into the order's Gidecekler.</summary>
    Arrived = 12,

    /// <summary>Goods asked for will not come by that transfer and wait again; the note says why (given back, not sent, kept, lost).</summary>
    RequestReleased = 13,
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

/// <summary>
/// An order that has goods of a product allocated: in the 409 of an operation that would have taken them (its <c>orders</c>).
/// Goods an order has fetched from the location are named by the transfer that fetches them (T2-08):
/// <paramref name="DocumentKind"/> tells which of the two <paramref name="Id"/> is.
/// </summary>
public sealed record AllocatedOrder(Guid Id, string Code, decimal Quantity, DocumentKind DocumentKind = DocumentKind.CustomerOrder);

/// <summary>What an order should want of a product from now on, in base units (the whole quantity, not the difference).</summary>
public sealed record OrderQuantity(Guid ProductId, decimal Quantity);

/// <summary>
/// Changes the quantities of an order (Sipariş). Less than what is delivered and lies in Ayrılanlar and Gidecekler needs
/// <see cref="Returns"/>: those goods go back to shelves in the same operation. <see cref="Version"/> is the
/// order's as the form read it; an order changed since answers 409.
/// </summary>
public sealed record ChangeOrderQuantitiesRequest(
    string? IdempotencyKey, byte[]? Version, IReadOnlyList<OrderQuantity> Lines, IReadOnlyList<ReturnLine>? Returns = null);

/// <summary>Turns an open reservation into an order: the code, the goods in Ayrılanlar and the history stay (T2-03, K13).</summary>
public sealed record ConvertOrderRequest(string? IdempotencyKey, byte[]? Version, DateOnly? DeliveryDate = null);

/// <summary>"Tahsis et": allocates what is free to the waiting products of an order, or only to <see cref="ProductIds"/>.</summary>
public sealed record AllocateOrderRequest(string? IdempotencyKey, byte[]? Version, IReadOnlyList<Guid>? ProductIds = null);

/// <summary>
/// "Depodan getir" (T2-08): asks another location for products an order waits for, at most what waits, in base units. All of
/// it is set aside there at once, or nothing is asked for. The transfer's id is made from the key.
/// </summary>
public sealed record FetchOrderRequest(string? IdempotencyKey, byte[]? Version, Guid SourceBranchId, IReadOnlyList<OrderQuantity>? Lines);

/// <summary>"İsteği geri çek": gives up a transfer that fetches goods for the order, while nothing of it is picked.</summary>
public sealed record WithdrawFetchRequest(string? IdempotencyKey, byte[]? Version);

/// <summary>A transfer that fetches goods for an order (Bağlı transfer, T2-08): from where, and where it stands.</summary>
public sealed record OrderFetch(
    Guid TransferId,
    string Code,
    Guid SourceBranchId,
    string SourceBranchCode,
    TransferStatus Status,
    DateTimeOffset CreatedAt,
    IReadOnlyList<OrderFetchLine> Lines)
{
    /// <summary>Some of it lies picked in the sender's Gidecekler, so the request is not given up any more ("İsteği geri çek").</summary>
    public bool AnyPicked { get; init; }

    /// <summary>All the sender still has for it lies there: it waits for the vehicle ("Toplandı").</summary>
    public bool AllPicked { get; init; }
}

/// <summary>
/// A product of an <see cref="OrderFetch"/>, in base units: what was asked for, and what of it is still to come (set aside or
/// picked at the sender, or on the way).
/// </summary>
public sealed record OrderFetchLine(Guid ProductId, decimal Quantity, decimal Coming)
{
    /// <summary>What of it was taken over at the order's location.</summary>
    public decimal Arrived { get; init; }
}

/// <summary>The shelf a product goes back to; without one it goes to the suggested shelf.</summary>
public sealed record OrderReturnShelf(Guid ProductId, Guid ToBinId);

/// <summary>Cancels an order: its allocation is freed and what lies in Ayrılanlar and Gidecekler goes back to shelves in the same operation.</summary>
public sealed record CancelOrderRequest(
    string? IdempotencyKey, byte[]? Version, string? Reason = null, IReadOnlyList<OrderReturnShelf>? Shelves = null);

/// <summary>
/// The price of a product on an open document from now on, per <see cref="OrderLine.PriceUnitName"/>; an empty price removes it.
/// </summary>
public sealed record OrderPrice(Guid ProductId, decimal? UnitPrice, string? Currency = null, decimal? Rate = null);

/// <summary>
/// Changes the prices of an open order or reservation by themselves (T2-04, K20). Only deliveries written after it take the new
/// price; a sale already written is corrected on its slip or in the movement history.
/// </summary>
public sealed record ChangeOrderPricesRequest(string? IdempotencyKey, byte[]? Version, IReadOnlyList<OrderPrice>? Lines);

/// <summary>Changes the header: the priority, the delivery date (an order only) and the note, all as they should be.</summary>
public sealed record UpdateOrderRequest(
    string? IdempotencyKey, byte[]? Version, OrderPriority Priority, DateOnly? DeliveryDate, string? Note);

/// <summary>An entry of an order's history: what happened to which product, from how much to how much, and who did it.</summary>
public sealed record OrderHistoryEntry(
    OrderEventKind Kind,
    DateTimeOffset At,
    string? UserName,
    Guid? ProductId,
    string? InternalCode,
    string? Designation,
    decimal? Previous,
    decimal? Quantity,
    Guid? MovementId,
    string? Note);

/// <summary>The screen words of customer orders, shared by the lists and Excel.</summary>
public static class OrderTexts
{
    public const string Open = "Açık";

    public const string Expired = "Süresi geçti";

    public const string Overdue = "Teslim tarihi geçti";

    public const string Closed = "Kapandı";

    public const string Cancelled = "İptal edildi";

    public const string RaiseForbidden = "Sipariş miktarını artırma yetkiniz yok.";

    public const string LowerForbidden = "Sipariş miktarını azaltma yetkiniz yok.";

    /// <summary>What left the location already stays wanted; <paramref name="delivered"/> is the amount as written.</summary>
    public static string BelowDelivered(string delivered) => $"{delivered} teslim edildi; miktar bunun altına inemez.";

    /// <summary>Where the goods an order holds lie: Ayrılanlar, Gidecekler or both, "-de" form.</summary>
    public static string HeldAt(decimal held, decimal inOutgoing) =>
        inOutgoing <= 0 ? "Ayrılanlar'da" : inOutgoing >= held ? "Gidecekler'de" : "Ayrılanlar ve Gidecekler'de";

    public static string TypeName(CustomerOrderType type) => type == CustomerOrderType.Reservation ? "Ayırma" : "Sipariş";

    public static string PriorityName(OrderPriority priority) => priority == OrderPriority.Urgent ? "Acil" : "Normal";

    /// <summary>Where a document stands: cancelled, closed, past its last day or its delivery date, or open.</summary>
    public static string State(OrderListItem order) =>
        order.CancelledAt is not null ? Cancelled
        : !order.IsOpen ? Closed
        : order.IsExpired ? Expired
        : order.IsOverdue ? Overdue
        : Open;
}
