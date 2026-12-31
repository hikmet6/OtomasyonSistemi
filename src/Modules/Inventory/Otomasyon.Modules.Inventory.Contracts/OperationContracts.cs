using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// One line of a stock operation form (issue 11). The source (<c>From*</c>) is filled by the smart pick when left empty;
/// the target (<c>To*</c>) is what the operation puts goods into. <see cref="LotNo"/> and <see cref="ReceiptDate"/> belong
/// to an entry only; the price only to a purchase (Alış girişi) or a sale (Sat, İç kullanım, Teslim), and is ignored
/// without the price (or cost) permission. <see cref="Quantity"/> is in <see cref="UnitId"/> (the base unit when null).
/// </summary>
public sealed record OperationLine(
    Guid ProductId,
    decimal Quantity,
    Guid? UnitId = null,
    Guid? FromBinId = null,
    Guid? FromBatchId = null,
    Guid? FromConditionId = null,
    Guid? ToBinId = null,
    Guid? ToConditionId = null,
    string? LotNo = null,
    DateOnly? ReceiptDate = null,
    decimal? UnitPrice = null,
    string? Currency = null,
    decimal? Rate = null);

/// <summary>
/// A stock operation form: one <see cref="IdempotencyKey"/> per form (a new one when the body changes and after success),
/// its lines, and the header fields the operation asks for: the location (when no line names a bin), the customer
/// (<see cref="PartyId"/>), the supplier of a purchase, the reason and a note. <see cref="OverrideAllocation"/>
/// takes goods allocated to orders all the same (T2-03); it needs <see cref="InventoryPermissions.AllocationOverride"/>.
/// </summary>
public sealed record StockOperationRequest(
    string? IdempotencyKey,
    IReadOnlyList<OperationLine> Lines,
    Guid? BranchId = null,
    Guid? PartyId = null,
    Guid? SupplierId = null,
    Guid? ReasonId = null,
    string? Note = null,
    bool OverrideAllocation = false)
{
    /// <summary>"Teslim alan", for the slip of a sale only (T2-04, K15); a delivery has its own on <see cref="DeliverOrderRequest"/>.</summary>
    public string? ReceivedBy { get; init; }
}

/// <summary>One ledger line as written, in base units; a request line may become several (the smart pick splits it). No price.</summary>
public sealed record OperationResultLine(
    int LineNo, Guid ProductId, decimal Quantity, Guid? FromBinId, Guid? ToBinId, Guid BatchId, Guid? FromConditionId, Guid? ToConditionId);

/// <summary>What a stock operation wrote; <see cref="AlreadyPosted"/> when the same form was sent before. Never carries a price or cost.</summary>
public sealed record StockOperationResult(Guid MovementId, bool AlreadyPosted, IReadOnlyList<OperationResultLine> Lines)
{
    /// <summary>The delivery slip of a sale or a delivery (T2-04, K13); null for any other operation and for one written before slips.</summary>
    public Guid? DeliveryNoteId { get; init; }

    /// <summary><c>TF-000001</c>; the same for the same form sent again.</summary>
    public string? DeliveryNoteCode { get; init; }
}

/// <summary>
/// Which operation a reason (Gerekçe) is offered for. The numbers are stored; never renumber them. <see cref="Reversal"/>
/// is seeded by issue 15 and <see cref="CountDifference"/> by issue 12.
/// </summary>
public enum StockReasonScope
{
    /// <summary>Fire.</summary>
    Waste = 1,

    /// <summary>Raf Düzelt.</summary>
    Correction = 2,

    /// <summary>Hasarlıya Al.</summary>
    Damage = 3,

    /// <summary>Düzeltme girişi (sayım fazlası).</summary>
    Adjustment = 4,

    /// <summary>Ters hareket (issue 15).</summary>
    Reversal = 5,

    /// <summary>Sayım farkı (issue 12).</summary>
    CountDifference = 6,
}

/// <summary>
/// A reason (Gerekçe) a form offers. Its name is what the movement records (with the note when one is written:
/// "Diğer: kırık kutu"), so renaming or retiring it later never changes the ledger.
/// </summary>
public sealed record StockReasonInfo(
    Guid Id, string Name, StockReasonScope Scope, bool RequiresNote, int SortOrder, bool IsActive, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// Creates or changes a reason; reasons are never deleted, only made inactive. <see cref="RowVersion"/> is the version the
/// editor opened; when the reason has changed since, the update is refused with 409.
/// </summary>
public sealed record SaveStockReasonRequest(
    string Name, StockReasonScope Scope, bool RequiresNote = false, int SortOrder = 0, bool IsActive = true, byte[]? RowVersion = null);

/// <summary>What a stock form needs to know about a card: its units (with factors), whether a fraction, a condition and a lot apply.</summary>
public sealed record ProductStockForm(
    Guid ProductId,
    string InternalCode,
    string Designation,
    bool IsActive,
    Guid BaseUnitId,
    string BaseUnitName,
    bool BaseUnitAllowsFraction,
    IReadOnlyList<ProductFormUnit> Units,
    bool TracksStorageCondition,
    bool AllowsLotNumber);

/// <summary>An additional unit of a card: <see cref="Factor"/> base units make one.</summary>
public sealed record ProductFormUnit(Guid UnitId, string Name, decimal Factor);

/// <summary>A suggested place to take goods from, in the smart pick's order: how much to take of how much is there (base units).</summary>
public sealed record PickSuggestionInfo(
    Guid BinId, string BinCode, Guid BranchId, Guid BatchId, Guid ConditionId, DateOnly ReceiptDate, decimal Take, decimal Available);

/// <summary>
/// The last sale price of a product to a customer: per <see cref="UnitId"/>, the unit the line was entered in (the base
/// unit when it was entered in base units), so a screen writes "125,00 TL / kutu".
/// </summary>
public sealed record LastSalePrice(decimal UnitPrice, string Currency, decimal? Rate, Guid? UnitId, DateOnly Date, decimal Quantity);

/// <summary>The answer of <c>GET /api/stock/last-sale-price</c>: <see cref="Price"/> is null when there is no priced sale yet.</summary>
public sealed record LastSalePriceResult(LastSalePrice? Price);

/// <summary>
/// Opens a customer order. A reservation (Ayırma, the default <see cref="Type"/>): the goods of the lines go from shelves or
/// Gelenler into Ayrılanlar, tied to the new document; <see cref="ExpiresAt"/> empty means today + 7 days. An order
/// (Sipariş, T2-03): nothing moves, what is free is allocated to it and the rest waits; it has a <see cref="DeliveryDate"/>
/// or none, and no last day. The key is required (the document's id is made from it). A line's price is the one agreed,
/// kept with the document for a user who may see prices; the sale price is written at delivery.
/// </summary>
public sealed record CreateOrderRequest(
    string? IdempotencyKey, Guid BranchId, Guid PartyId, DateOnly? ExpiresAt, string? Note, IReadOnlyList<OperationLine> Lines,
    bool OverrideAllocation = false)
{
    public CustomerOrderType Type { get; init; } = CustomerOrderType.Reservation;

    public OrderPriority Priority { get; init; } = OrderPriority.Normal;

    /// <summary>The day the customer wants the goods; an order only.</summary>
    public DateOnly? DeliveryDate { get; init; }

    /// <summary>
    /// "Depodan getir" at the counter (T2-08, K9), an order only: all of every line is asked from this location, by a transfer
    /// opened with the order or not at all; nothing is taken from the order's own shelves.
    /// </summary>
    public Guid? SourceBranchId { get; init; }
}

/// <summary>
/// Adds products to an open reservation (their goods move into Ayrılanlar) or order (what is free is allocated). A product
/// already there wants that much more. An order needs its <see cref="Version"/> as the form read it.
/// </summary>
public sealed record AddOrderLinesRequest(string? IdempotencyKey, IReadOnlyList<OperationLine> Lines, bool OverrideAllocation = false)
{
    public byte[]? Version { get; init; }
}

/// <summary>
/// How much of a product to deliver (base units). No price: the sale is written with the one of the document (T2-04, K16).
/// Without <see cref="FromBinId"/> the goods come from what the document holds in Gidecekler and Ayrılanlar; with it from
/// that shelf or Gelenler, which only an order (Sipariş) may (K17).
/// </summary>
public sealed record DeliverLine(Guid ProductId, decimal Quantity)
{
    public Guid? FromBinId { get; init; }

    public Guid? BatchId { get; init; }

    public Guid? ConditionId { get; init; }
}

/// <summary>Delivers goods of a document: <see cref="Lines"/> null delivers everything that is left in its areas, nothing from a shelf.</summary>
public sealed record DeliverOrderRequest(string? IdempotencyKey, IReadOnlyList<DeliverLine>? Lines = null, string? Note = null)
{
    /// <summary>Takes goods of a shelf that are allocated to other orders all the same; needs <see cref="InventoryPermissions.AllocationOverride"/>.</summary>
    public bool OverrideAllocation { get; init; }

    /// <summary>"Teslim alan", when it is written; it stands on the slip and does not change later (T2-04, K15).</summary>
    public string? ReceivedBy { get; init; }

    /// <summary>
    /// The distribution list it is delivered from (T2-09, K8): refused unless the list is open, has the order, and has as much of
    /// each product left. Not stored: a list reads its deliveries from the slips.
    /// </summary>
    public Guid? DistributionListId { get; init; }
}

/// <summary>
/// How much of a product goes back to a shelf (base units); <see cref="ToBinId"/> empty means the suggested shelf. The batch and
/// condition the goods have in the document's areas may be named (T2-09, K5); empty, the pick order chooses.
/// </summary>
public sealed record ReturnLine(Guid ProductId, decimal Quantity, Guid? ToBinId = null)
{
    public Guid? FromBatchId { get; init; }

    public Guid? FromConditionId { get; init; }

    /// <summary>The condition the goods came back in, when it is another one ("Kutulu" picked, "Açık" back); empty keeps it.</summary>
    public Guid? ToConditionId { get; init; }
}

/// <summary>Takes goods in Gidecekler and Ayrılanlar back to shelves (they are allocated to an order again): <see cref="Lines"/> null takes back everything left, to the suggested shelves.</summary>
public sealed record ReturnOrderRequest(string? IdempotencyKey, IReadOnlyList<ReturnLine>? Lines = null, string? Note = null)
{
    /// <summary>
    /// "Rafa Geri Al" sends it: only goods the order does not want any more go back (T2-09, K5). When it wants more again by the
    /// time the goods are written, the form is refused (409) and the list is read anew.
    /// </summary>
    public bool OnlyUnwanted { get; init; }
}

/// <summary>Moves a reservation's last day forward (never back).</summary>
public sealed record ExtendOrderRequest(DateOnly ExpiresAt, string? Note = null);

/// <summary>
/// A customer order in a list. A reservation is open while goods are left in it and expired after its last day (it never
/// ends by itself); an order until it is delivered in full or cancelled (T2-03). <see cref="DocumentKind"/> is the kind the
/// ledger names it by.
/// </summary>
public sealed record OrderListItem(
    Guid Id,
    string Code,
    CustomerOrderType Type,
    DocumentKind DocumentKind,
    Guid BranchId,
    string BranchCode,
    Guid PartyId,
    string PartyCode,
    string PartyName,
    DateTimeOffset CreatedAt,
    DateOnly? ExpiresAt,
    bool IsExpired,
    bool IsOpen,
    int ProductCount,
    string? Note)
{
    public OrderPriority Priority { get; init; } = OrderPriority.Normal;

    public DateOnly? DeliveryDate { get; init; }

    /// <summary>An open order past its delivery date ("Teslim tarihi geçti").</summary>
    public bool IsOverdue { get; init; }

    /// <summary>
    /// The order is open for its goods alone, which go back to a shelf (T2-09): it is cancelled, or all that is wanted of it is delivered.
    /// Nobody waits for it, so it is neither late nor urgent.
    /// </summary>
    public bool OnlyPutBack { get; init; }

    /// <summary>How many products of an open order wait for goods.</summary>
    public int WaitingCount { get; init; }

    /// <summary>How many of the waiting products have free goods at the location ("Mal geldi").</summary>
    public int ArrivedCount { get; init; }

    /// <summary>Goods for it are asked for from another location and did not arrive yet ("Depodan", T2-08).</summary>
    public bool IsFetching { get; init; }

    public DateTimeOffset? CancelledAt { get; init; }

    public string? CancelReason { get; init; }

    /// <summary>When a reservation was turned into this order.</summary>
    public DateTimeOffset? ConvertedAt { get; init; }

    /// <summary>Changes with every write; a form sends back the one it read.</summary>
    public byte[] Version { get; init; } = [];
}

public sealed record OrderList(int Total, IReadOnlyList<OrderListItem> Items);

/// <summary>
/// A product of a customer order, in base units: what was reserved, delivered and taken back, read from the ledger, and
/// what is left (<see cref="Remaining"/>, the balance in Ayrılanlar and Gidecekler). An order (T2-03) also has what it wants
/// (<see cref="Quantity"/>), what is allocated to it on the shelves and what waits. The suggested shelf is where
/// a return that names none goes: that of the first of its goods that are still there (<see cref="OrderDetail.Held"/>); null when nothing is.
/// </summary>
public sealed record OrderLine(
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid BaseUnitId,
    string BaseUnitName,
    decimal Reserved,
    decimal Delivered,
    decimal Returned,
    decimal Remaining,
    Guid? SuggestedReturnBinId,
    string? SuggestedReturnBinCode)
{
    /// <summary>What the order wants; null on a reservation.</summary>
    public decimal? Quantity { get; init; }

    /// <summary>The part of <see cref="Remaining"/> that was picked and lies in Gidecekler (T2-04); the rest lies in Ayrılanlar.</summary>
    public decimal InOutgoing { get; init; }

    /// <summary>The part of <see cref="Remaining"/> that lies in Ayrılanlar.</summary>
    public decimal InReserved => Remaining - InOutgoing;

    /// <summary>
    /// The part of <see cref="Remaining"/> the customer does not get, because the order was cancelled or lowered: it goes back to
    /// a shelf ("Rafa geri alınacak", T2-09). Always 0 on a reservation.
    /// </summary>
    public decimal PutBack { get; init; }

    /// <summary>The part of <see cref="Remaining"/> that can be delivered.</summary>
    public decimal Deliverable => Remaining - PutBack;

    /// <summary>What is set aside for it of the goods on shelves and in Gelenler (Tahsisli).</summary>
    public decimal Allocated { get; init; }

    /// <summary>
    /// What transfers from other locations are to bring for it (Bağlı, T2-08): set aside or picked there, or on the way. It does
    /// not wait and is not taken from this location's shelves too.
    /// </summary>
    public decimal Coming { get; init; }

    /// <summary>What it still wants and nobody has set aside (Bekleyen).</summary>
    public decimal Waiting { get; init; }

    /// <summary>What nobody has allocated of the product at the location, so what "Tahsis et" can take.</summary>
    public decimal Free { get; init; }

    /// <summary>The price agreed, per <see cref="PriceUnitName"/>; only for a user who may see prices.</summary>
    public decimal? UnitPrice { get; init; }

    public string? Currency { get; init; }

    public decimal? Rate { get; init; }

    /// <summary>The unit the price is for, or would be, when it is not the base unit; only for a user who may see prices.</summary>
    public Guid? PriceUnitId { get; init; }

    public string? PriceUnitName { get; init; }

    /// <summary>How many base units one <see cref="PriceUnitName"/> is; 1 for the base unit.</summary>
    public decimal PriceUnitFactor { get; init; } = 1m;
}

public sealed record OrderDetail(OrderListItem Header, IReadOnlyList<OrderLine> Lines)
{
    /// <summary>What happened to the document besides its stock movements, the newest first; empty for reservations opened before T2-03.</summary>
    public IReadOnlyList<OrderHistoryEntry> History { get; init; } = [];

    /// <summary>The delivery slips of the document, the newest first (T2-04); empty for a user who may not see slips.</summary>
    public IReadOnlyList<DeliveryNoteItem> DeliveryNotes { get; init; } = [];

    /// <summary>The open pick list of the order (T2-04); null when it has none, and for a user who may not see pick lists.</summary>
    public OpenPickList? OpenPickList { get; init; }

    /// <summary>The transfers that fetch or fetched goods for the order (T2-08), the newest first.</summary>
    public IReadOnlyList<OrderFetch> Fetches { get; init; } = [];

    /// <summary>What lies in the areas of the document, by batch, condition and the shelf it came from: what "Rafa geri al" names (T2-09, K6).</summary>
    public IReadOnlyList<PutBackRow> Held { get; init; } = [];
}

/// <summary>
/// Bekleyen İşler of the orders and reservations (issue 16, T2-03 K17): how many are open, the reservations past their last
/// day, the orders past their delivery date, and the orders that wait for goods which are there. T2-04 (K23) adds the orders with
/// goods to pick (something is allocated to them) and the documents whose goods wait in Gidecekler. Each counts documents.
/// <see cref="Repeated"/> (T2-13) is what the sum of the rows the caller sees counts more than once: a late order that is also picked,
/// delivered or allocated, and one that is half picked. It is taken off the badge; no number above is less for it.
/// </summary>
public sealed record OrderSummary(
    int Open, int Expired, int DeliveryOverdue = 0, int ArrivedWaiting = 0, int ToPick = 0, int AwaitingDelivery = 0, int Repeated = 0);

/// <summary>
/// What an operation on a customer order wrote, and the document as it now stands, so a screen shows it without asking
/// again. <see cref="Operation"/> is its stock movement; null when nothing moved. <see cref="Replayed"/> says the same
/// form was sent before.
/// </summary>
public sealed record OrderOperationResult(OrderDetail Order, StockOperationResult? Operation)
{
    public bool Replayed { get; init; }

    /// <summary>The transfer "Depodan getir" opened or "İsteği geri çek" gave up; null for the other operations.</summary>
    public Guid? TransferId { get; init; }
}

/// <summary>
/// How long a reservation may run (issue 11; defaults changeable later): it opens for <see cref="DefaultDays"/> unless the
/// user may extend reservations, and no last day lies more than <see cref="MaxDays"/> days ahead. Screens bound their
/// date pickers with these; the API enforces them.
/// </summary>
public static class ReservationLimits
{
    public const int DefaultDays = 7;

    public const int MaxDays = 365;
}

/// <summary>
/// How long the reason a movement records may be: the reason's name and, after ": ", the note written with it (Geri al
/// records its note there, issue 15). A screen bounds its note box with <see cref="NoteRoom"/>; the API enforces it.
/// </summary>
public static class MovementLimits
{
    public const int ReasonLength = 200;

    /// <summary>The characters left for the note after the reason's name and the ": " between them.</summary>
    public static int NoteRoom(string? reasonName) => reasonName is null ? ReasonLength : Math.Max(0, ReasonLength - reasonName.Trim().Length - 2);

    /// <summary>
    /// Whether the note, trimmed as the server stores it, fits after this reason's name. A note written under a short reason
    /// may not fit a longer one chosen afterwards; the reversal dialog keeps "Geri al" off until it does.
    /// </summary>
    public static bool NoteFits(string? reasonName, string? note) => (note?.Trim().Length ?? 0) <= NoteRoom(reasonName);
}

/// <summary>
/// Geri al (issue 15): reverses a movement with a reason of the <see cref="StockReasonScope.Reversal"/> list (a note when
/// the reason asks for one). No key: a movement is reversed once at most, so a second send is refused as already done.
/// </summary>
public sealed record ReverseMovementRequest(Guid? ReasonId, string? Note);

/// <summary>The reversal written: its movement id.</summary>
public sealed record ReverseMovementResult(Guid MovementId);
