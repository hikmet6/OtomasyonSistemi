namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Why a pick list (Toplama listesi, T2-04) closed; an open list has none. The numbers are stored; never renumber them.
/// </summary>
public enum PickCloseKind
{
    /// <summary>Every line was picked. A reversal of a picking opens it again.</summary>
    Completed = 1,

    /// <summary>"Listeyi kapat" with a reason; what was picked stays in Gidecekler.</summary>
    Manual = 2,

    /// <summary>The source document closed or was cancelled, or takes none of the goods left on the list.</summary>
    SourceDone = 3,
}

/// <summary>The state of a pick list in words, the same on the screens and in Excel.</summary>
public static class PickStateTexts
{
    public static string Of(bool isOpen, PickCloseKind? kind) => isOpen
        ? "Açık"
        : kind switch
        {
            PickCloseKind.Completed => "Tamamlandı",
            PickCloseKind.Manual => "Kapatıldı",
            PickCloseKind.SourceDone => "Alınacak mal kalmadı",
            _ => "Kapalı",
        };
}

/// <summary>Permission keys of the pick lists (Stok › Toplama).</summary>
public static class PickListPermissions
{
    /// <summary>The lists and their detail, on screen and on paper, at the locations the user may see.</summary>
    public const string View = "Inventory.PickList.View";

    /// <summary>Opens a list for an order or a transfer, picks its lines, closes it (İşlem access at the location).</summary>
    public const string Execute = "Inventory.PickList.Execute";

    /// <summary>The lists (Liste and Ayrıntılı Liste) and Gidecekler as Excel; with the right to see them.</summary>
    public const string Export = "Inventory.PickList.Export";
}

/// <summary>
/// Opens a pick list for what an order has allocated (T2-04, K4) or for what a transfer still asks for (T2-06, K10): exactly
/// one of the two is named. The key is required: the list's id is made from it, so the same form sent again finds the same
/// list.
/// </summary>
public sealed record OpenPickListRequest(string? IdempotencyKey, Guid? OrderId = null, string? Note = null, Guid? TransferId = null);

/// <summary>
/// A pick list in a list: open while <see cref="CloseKind"/> is empty; the totals are in base units. The source is the document
/// the goods are picked for, a customer order or a transfer; <see cref="PartyName"/> is the customer, or "→ code" of the
/// location a transfer goes to.
/// </summary>
public sealed record PickListItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    DocumentRef SourceDocument,
    string SourceCode,
    string PartyName,
    DateOnly? DeliveryDate,
    OrderPriority Priority,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    bool IsOpen,
    PickCloseKind? CloseKind,
    DateTimeOffset? ClosedAt,
    string? CloseReason,
    int LineCount,
    decimal Planned,
    decimal Picked,
    decimal Remaining,
    string? Note)
{
    /// <summary>The location a transfer's goods go to; null for an order.</summary>
    public Guid? TargetBranchId { get; init; }

    /// <summary>The order a transfer fetches goods for (T2-08); null for any other list. <see cref="Priority"/> is this order's.</summary>
    public TransferOrder? Order { get; init; }
}

public sealed record PickListPage(int Total, IReadOnlyList<PickListItem> Items);

/// <summary>A place a line may be picked from now: the shelf, the batch, the condition, how much to take and how much is there.</summary>
public sealed record PickPlace(
    Guid BinId, string BinCode, Guid BatchId, DateOnly ReceiptDate, string? LotNo, Guid ConditionId, string ConditionName, decimal Take, decimal Available);

/// <summary>
/// What a picking took for a line, as the ledger has it: the shelf, batch and condition really taken. One that was undone
/// (<see cref="IsReversed"/>) stays to be seen and counts nothing.
/// </summary>
public sealed record PickedPart(
    Guid MovementId, Guid BinId, string BinCode, DateOnly ReceiptDate, string? LotNo, string ConditionName, decimal Quantity, DateTimeOffset At, string? ByName, bool IsReversed);

/// <summary>
/// A line of a pick list (base units). Planned and the suggested place are what the list stored when it opened and never
/// change; picked is the ledger's; remaining is what is left, no more than the order still takes. <see cref="OnSuggested"/> is
/// what lies at the suggested place now. When that does not cover what is left, <see cref="Current"/> names the places that
/// do now, best first ("Öneri değişti").
/// </summary>
public sealed record PickListLineInfo(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BrandName,
    Guid BaseUnitId,
    string BaseUnitName,
    Guid ConditionId,
    string ConditionName,
    Guid? BatchId,
    DateOnly? ReceiptDate,
    string? LotNo,
    Guid? SuggestedBinId,
    string? SuggestedBinCode,
    string? SuggestedBinSortKey,
    decimal Planned,
    decimal Picked,
    decimal Remaining,
    decimal OnSuggested,
    IReadOnlyList<PickPlace> Current,
    IReadOnlyList<PickedPart> Parts)
{
    /// <summary>Whether a quantity in the base unit may have decimals, for the box it is typed in.</summary>
    public bool BaseUnitAllowsFraction { get; init; }

    /// <summary>The "Bulunamadı" marks of the line that stand (T2-05), the oldest first; withdrawn ones are only in the report.</summary>
    public IReadOnlyList<ShelfMissInfo> Misses { get; init; } = [];

    /// <summary>The suggested shelf waits for a count (T2-05, K8): other shelves go before it, and it stays only when none has the goods.</summary>
    public bool SuggestedCountPending { get; init; }

    /// <summary>This line marked its suggested shelf and the count is still to come: it is not sent there again.</summary>
    public bool SuggestedSetAside { get; init; }
}

/// <summary>
/// A "Bulunamadı" mark of a line (T2-05): the shelf, what the line still had to pick then, and what became of the count it
/// asked for. <see cref="IsShort"/>: the line had taken some of its goods from the shelf ("Eksik"). It can be withdrawn while
/// <see cref="IsTaskOpen"/>; closed by a count, <see cref="CountCode"/> names it.
/// </summary>
public sealed record ShelfMissInfo(
    Guid Id,
    Guid BinId,
    string BinCode,
    bool IsShort,
    decimal Missing,
    DateTimeOffset At,
    string? ByName,
    bool IsTaskOpen,
    CountTaskCloseKind? CloseKind = null,
    string? CountCode = null);

/// <summary>
/// Bulunamadı (T2-05): the line's goods, in this condition, are not on this shelf of the list's location, or not enough of
/// them. No quantity is sent: the server writes what the line has left. It moves no stock; the shelf gets a count task.
/// </summary>
public sealed record MarkMissingRequest(string? IdempotencyKey, Guid LineId, Guid BinId, Guid ConditionId, Guid? BatchId = null);

/// <summary>A pick list with its lines in shelf order. <see cref="CanPick"/>: the caller may pick and close (permission and İşlem access).</summary>
public sealed record PickListDetail(PickListItem Header, IReadOnlyList<PickListLineInfo> Lines, bool CanPick);

/// <summary>A line of a list as Ayrıntılı Liste shows it, with its list's code and state.</summary>
public sealed record PickListLineRow(
    Guid ListId,
    string Code,
    Guid BranchId,
    string BranchCode,
    bool IsOpen,
    PickCloseKind? CloseKind,
    DateTimeOffset CreatedAt,
    string SourceCode,
    string PartyName,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string ConditionName,
    string? SuggestedBinCode,
    decimal Planned,
    decimal Picked,
    decimal Remaining)
{
    /// <summary>The order or transfer the list was opened for; <see cref="SourceCode"/> is its number.</summary>
    public DocumentRef SourceDocument { get; init; }

    /// <summary>The order a transfer fetches goods for (T2-08); null for any other list.</summary>
    public TransferOrder? Order { get; init; }

    public OrderPriority Priority { get; init; } = OrderPriority.Normal;
}

public sealed record PickListLinePage(int Total, IReadOnlyList<PickListLineRow> Items);

/// <summary>
/// What was taken for a line: the shelf (or Gelenler) it came from, which need not be the suggested one, and how much in
/// <see cref="UnitId"/> (the base unit when empty). An empty batch or condition is chosen in the smart pick's order. A line
/// may come twice, from two shelves.
/// </summary>
public sealed record PickLineRequest(
    Guid LineId, Guid FromBinId, decimal Quantity, Guid? BatchId = null, Guid? ConditionId = null, Guid? UnitId = null);

/// <summary>
/// Topla: one movement from the shelves into Gidecekler under the list's document. The phone sends one line, the paper list many. With
/// <see cref="OverrideAllocation"/> goods allocated to other orders are taken too (its own permission).
/// </summary>
public sealed record PickRequest(string? IdempotencyKey, IReadOnlyList<PickLineRequest>? Lines, bool OverrideAllocation = false);

/// <summary>What a picking wrote and the list as it now stands.</summary>
public sealed record PickResult(PickListDetail List, StockOperationResult Operation);

/// <summary>Listeyi kapat: what was picked stays in Gidecekler, the rest stays on the shelves; the reason is required.</summary>
public sealed record ClosePickListRequest(string? Reason);

/// <summary>The open pick list of an order or a transfer, for its screen.</summary>
public sealed record OpenPickList(Guid Id, string Code);

/// <summary>A product of a document that waits for delivery: how much was picked into Gidecekler and how much lies in Ayrılanlar.</summary>
public sealed record OutgoingLine(
    Guid ProductId, string InternalCode, string Designation, string BaseUnitName, decimal Outgoing, decimal Reserved)
{
    /// <summary>What transfers are still to bring of it for the document (T2-08).</summary>
    public decimal Coming { get; init; }

    /// <summary>What of the goods in both areas the customer does not get and goes back to a shelf (T2-09).</summary>
    public decimal PutBack { get; init; }
}

/// <summary>An open order or reservation with goods that wait for delivery at its location (Gidecekler ve Teslim, T2-04).</summary>
public sealed record OutgoingOrder(
    Guid OrderId,
    string Code,
    CustomerOrderType Type,
    Guid BranchId,
    string BranchCode,
    Guid PartyId,
    string PartyName,
    OrderPriority Priority,
    DateOnly? DeliveryDate,
    decimal Outgoing,
    decimal Reserved,
    IReadOnlyList<OutgoingLine> Lines)
{
    /// <summary>The order was cancelled: nothing of it is delivered, all of it goes back to a shelf (T2-09).</summary>
    public bool IsCancelled { get; init; }

    /// <summary>What of its goods goes back to a shelf ("Rafa geri alınacak").</summary>
    public decimal PutBack => Lines.Sum(l => l.PutBack);

    /// <summary>What of its goods the customer still gets.</summary>
    public decimal Deliverable => Outgoing + Reserved - PutBack;

    /// <summary>The open distribution list the order is on (T2-09, K7); null when it is on none.</summary>
    public Guid? ListId { get; init; }

    public string? ListCode { get; init; }
}

public sealed record OutgoingOrderPage(int Total, IReadOnlyList<OutgoingOrder> Items);
