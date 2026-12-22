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
    bool OverrideAllocation = false);

/// <summary>One ledger line as written, in base units; a request line may become several (the smart pick splits it). No price.</summary>
public sealed record OperationResultLine(
    int LineNo, Guid ProductId, decimal Quantity, Guid? FromBinId, Guid? ToBinId, Guid BatchId, Guid? FromConditionId, Guid? ToConditionId);

/// <summary>What a stock operation wrote; <see cref="AlreadyPosted"/> when the same form was sent before. Never carries a price or cost.</summary>
public sealed record StockOperationResult(Guid MovementId, bool AlreadyPosted, IReadOnlyList<OperationResultLine> Lines);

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
public sealed record StockReasonInfo(Guid Id, string Name, StockReasonScope Scope, bool RequiresNote, int SortOrder, bool IsActive);

/// <summary>Creates or changes a reason; reasons are never deleted, only made inactive.</summary>
public sealed record SaveStockReasonRequest(
    string Name, StockReasonScope Scope, bool RequiresNote = false, int SortOrder = 0, bool IsActive = true);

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
/// Opens a reservation (Ayırma): the goods of the lines go from shelves or Gelenler into Ayrılanlar, tied to the new
/// document. The key is required (the document's id is made from it). No price: it is written at delivery.
/// <see cref="ExpiresAt"/> empty means today + 7 days.
/// </summary>
public sealed record CreateOrderRequest(
    string? IdempotencyKey, Guid BranchId, Guid PartyId, DateOnly? ExpiresAt, string? Note, IReadOnlyList<OperationLine> Lines,
    bool OverrideAllocation = false);

/// <summary>Adds products to an open reservation.</summary>
public sealed record AddOrderLinesRequest(string? IdempotencyKey, IReadOnlyList<OperationLine> Lines, bool OverrideAllocation = false);

/// <summary>How much of a product to deliver (base units), with the sale price when the user may record it.</summary>
public sealed record DeliverLine(Guid ProductId, decimal Quantity, decimal? UnitPrice = null, string? Currency = null, decimal? Rate = null);

/// <summary>Delivers a reservation: <see cref="Lines"/> null delivers everything that is left.</summary>
public sealed record DeliverOrderRequest(string? IdempotencyKey, IReadOnlyList<DeliverLine>? Lines = null, string? Note = null);

/// <summary>How much of a product goes back to a shelf (base units); <see cref="ToBinId"/> empty means the suggested shelf.</summary>
public sealed record ReturnLine(Guid ProductId, decimal Quantity, Guid? ToBinId = null);

/// <summary>Cancels a reservation and takes its goods back: <see cref="Lines"/> null takes back everything left, to the suggested shelves.</summary>
public sealed record ReturnOrderRequest(string? IdempotencyKey, IReadOnlyList<ReturnLine>? Lines = null, string? Note = null);

/// <summary>Moves a reservation's last day forward (never back).</summary>
public sealed record ExtendOrderRequest(DateOnly ExpiresAt, string? Note = null);

/// <summary>
/// A customer order in a list. A reservation is open while goods are left in it and expired after its last day (it never
/// ends by itself); <see cref="DocumentKind"/> is the kind the ledger names it by.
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
    string? Note);

public sealed record OrderList(int Total, IReadOnlyList<OrderListItem> Items);

/// <summary>
/// A product of a reservation, in base units: what was reserved, delivered and taken back, read from the ledger, and
/// what is left (the balance in Ayrılanlar). The suggested shelf is where the goods were last taken from.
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
    string? SuggestedReturnBinCode);

public sealed record OrderDetail(OrderListItem Header, IReadOnlyList<OrderLine> Lines);

/// <summary>How many reservations are open, and how many of them are past their last day (issue 16's Bekleyen İşler).</summary>
public sealed record OrderSummary(int Open, int Expired);

/// <summary>
/// What a reservation operation (open, add, deliver, cancel) wrote, and the reservation as it now stands, so a screen
/// shows it without asking again. <see cref="StockOperationResult.AlreadyPosted"/> says the same form was sent before.
/// </summary>
public sealed record OrderOperationResult(OrderDetail Order, StockOperationResult Operation);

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
