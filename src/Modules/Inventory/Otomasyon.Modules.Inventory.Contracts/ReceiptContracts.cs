using System.Text.Json.Serialization;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// The state of a goods receipt (Mal kabul, T2-01 K2). The numbers are stored; never renumber them. Closing is not a state
/// but <see cref="ReceiptDetail.ClosedAt"/>: a controlled receipt with no open or return-pending discrepancy.
/// </summary>
public enum ReceiptStatus
{
    /// <summary>Geldi – kontrol bekliyor: lines are entered and counted; no stock yet.</summary>
    AwaitingControl = 1,

    /// <summary>Kontrol tamamlandı: the control posted the stock.</summary>
    Controlled = 2,

    /// <summary>İptal edildi.</summary>
    Cancelled = 3,
}

/// <summary>What a discrepancy (Uyuşmazlık) is (K8). The numbers are stored; never renumber them.</summary>
public enum DiscrepancyType
{
    /// <summary>Eksik: less came than the document says.</summary>
    Short = 1,

    /// <summary>Fazla: more came than the document says; held in Hasarlı until a decision.</summary>
    Excess = 2,

    /// <summary>Hasarlı: damaged goods; held in Hasarlı until a decision.</summary>
    Damaged = 3,
}

/// <summary>Where a discrepancy stands (K8). The numbers are stored; never renumber them.</summary>
public enum DiscrepancyStatus
{
    /// <summary>Karar bekliyor.</summary>
    Open = 1,

    /// <summary>İade edilecek: the goods wait in Hasarlı until they are handed to the supplier.</summary>
    ReturnPending = 2,

    /// <summary>Onaylandı: accepted (a shortage) or released (excess, damaged goods).</summary>
    Accepted = 3,

    /// <summary>Tedarikçiye verildi.</summary>
    Returned = 4,

    /// <summary>Geçersiz: the receipt was cancelled.</summary>
    Void = 5,
}

/// <summary>Field limits of a goods receipt.</summary>
public static class ReceiptLimits
{
    public const int ExternalNoLength = 50;

    public const int NoteLength = 500;

    public const int CancelReasonLength = 200;

    public const int MaxLines = 500;
}

/// <summary>
/// Opens a goods receipt at a location from a supplier. <see cref="IdempotencyKey"/> makes the id: the same form sent twice
/// opens one receipt. <see cref="ArrivalDate"/> is the day the goods came (today when empty; never ahead): the batches'
/// Giriş Tarihi (owner ruling S1).
/// </summary>
public sealed record OpenReceiptRequest(
    string? IdempotencyKey,
    Guid BranchId,
    Guid? SupplierId,
    DateOnly? ArrivalDate = null,
    string? ExternalNo = null,
    string? Note = null);

/// <summary>
/// Changes the header of a receipt that waits for its control. <see cref="Version"/> is <see cref="ReceiptDetail.Version"/>
/// as the form read it: a receipt changed meanwhile is a conflict, so an old form never puts back an old supplier or day.
/// </summary>
public sealed record ChangeReceiptRequest(string? Version, Guid? SupplierId, DateOnly? ArrivalDate = null, string? ExternalNo = null, string? Note = null);

/// <summary>
/// Adds or changes one line (<c>PUT /api/receipts/{id}/lines/{lineId}</c>; the client makes the line id). Quantities are
/// in the card's base unit. An empty <see cref="CountedSound"/> or <see cref="CountedDamaged"/> is "not counted yet"; 0 is
/// a count. <see cref="Version"/> is the line's version as read (empty for a new line): a line changed on another device
/// meanwhile is a conflict. The price is kept only with <c>Inventory.Cost.View</c>; without it the stored price stays. An empty
/// <see cref="UnitPrice"/> leaves the stored price as it is; <see cref="ClearPrice"/> says that it was emptied on purpose, and
/// empties it on every line of the same product and lot, which carry one price.
/// </summary>
public sealed record SaveReceiptLineRequest(
    Guid ProductId,
    decimal DocumentQuantity,
    Guid? ConditionId = null,
    string? LotNo = null,
    decimal? CountedSound = null,
    decimal? CountedDamaged = null,
    decimal? UnitPrice = null,
    string? Currency = null,
    decimal? Rate = null,
    string? Version = null,
    bool ClearPrice = false);

/// <summary>
/// Finishes the control (K5) of the receipt as read: <see cref="Version"/> is <see cref="ReceiptDetail.Version"/>; a line
/// changed since is a conflict. Sent again it answers with the controlled receipt and writes nothing more.
/// </summary>
public sealed record FinishControlRequest(string? Version);

/// <summary>The decision on a discrepancy (K8). Not stored: the discrepancy's status is.</summary>
public enum DiscrepancyDecision
{
    /// <summary>Onayla: a shortage is accepted; held goods are released (excess into Gelenler, damaged goods into Hasarlı without the receipt).</summary>
    Accept = 1,

    /// <summary>İade edilecek: held goods wait in Hasarlı to be handed to the supplier; no movement yet.</summary>
    Return = 2,
}

/// <summary>
/// Decides a discrepancy for its whole quantity. <see cref="Version"/> is <see cref="ReceiptDiscrepancyDetail.Version"/>: a
/// discrepancy decided meanwhile is a conflict; the same decision sent again answers with the receipt and writes nothing more.
/// </summary>
public sealed record DecideDiscrepancyRequest(DiscrepancyDecision Decision, string? Version, string? Note = null);

/// <summary>A step on a discrepancy that waits for its return: handed to the supplier (Tedarikçiye verildi), or not returned after all (Vazgeç).</summary>
public sealed record DiscrepancyStepRequest(string? Version, string? Note = null);

/// <summary>Undoes a decision (Kararı geri al) with a reason of the reversal list: its movement is reversed and the discrepancy opens again.</summary>
public sealed record UndoDiscrepancyRequest(string? Version, Guid? ReasonId, string? Note = null);

/// <summary>Cancels a receipt with a reason of the reversal list (and a note where the reason asks for one).</summary>
public sealed record CancelReceiptRequest(Guid? ReasonId, string? Note = null);

/// <summary>
/// One line as read. The price fields are written only for a reader with <c>Inventory.Cost.View</c>; for anyone else they
/// are left out of the answer, not sent empty.
/// </summary>
public sealed record ReceiptLineDetail(
    Guid LineId,
    int LineNo,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BaseUnit,
    bool AllowsFraction,
    Guid? ConditionId,
    string? ConditionName,
    string? LotNo,
    decimal DocumentQuantity,
    decimal? CountedSound,
    decimal? CountedDamaged,
    string Version)
{
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? UnitPrice { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Currency { get; init; }

    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public decimal? Rate { get; init; }

    /// <summary>The batch the control opened for this line (its price is corrected there, K10); empty before the control.</summary>
    public Guid? BatchId { get; init; }
}

/// <summary>A discrepancy of a controlled receipt (K8): what, how much, where it stands, who decided and returned it.</summary>
public sealed record ReceiptDiscrepancyDetail(
    Guid Id,
    Guid LineId,
    Guid ProductId,
    string InternalCode,
    string Designation,
    DiscrepancyType Type,
    decimal Quantity,
    DiscrepancyStatus Status,
    DateTimeOffset? DecidedAt,
    string? DecidedByName,
    DateTimeOffset? ReturnedAt,
    string? ReturnedByName,
    string? Note,
    Guid? MovementId,
    string Version);

/// <summary>
/// A receipt as read: the header, its lines and discrepancies. <see cref="StateText"/> is the screen's word for where it
/// stands (<see cref="ReceiptTexts.State"/>). <see cref="Version"/> is the receipt's version: every line change moves it,
/// so finishing the control from an older read is a conflict. <see cref="CanPerform"/>, <see cref="CanApprove"/> and
/// <see cref="ShowsPrice"/> say what the reader may do here.
/// </summary>
public sealed record ReceiptDetail(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    Guid SupplierId,
    string SupplierName,
    string? ExternalNo,
    DateOnly ArrivalDate,
    string? Note,
    ReceiptStatus Status,
    string StateText,
    DateTimeOffset? ControlledAt,
    string? ControlledByName,
    DateTimeOffset? ClosedAt,
    DateTimeOffset? CancelledAt,
    string? CancelledByName,
    string? CancelReason,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    string Version,
    bool CanPerform,
    bool CanApprove,
    bool ShowsPrice,
    IReadOnlyList<ReceiptLineDetail> Lines,
    IReadOnlyList<ReceiptDiscrepancyDetail> Discrepancies)
{
    /// <summary>The GoodsReceipt movement the control wrote; empty before it, and when nothing came.</summary>
    public Guid? ControlMovementId { get; init; }

    /// <summary>Raflandı (T2-02 K7), derived from what Gelenler still holds of the receipt's batches; never stored.</summary>
    public ShelvingState Shelving { get; init; }

    /// <summary>The open orders at the location that wait for a product of this receipt (T2-03, K17); only for a reader who may see orders.</summary>
    public IReadOnlyList<ReceiptWaitingOrder> WaitingOrders { get; init; } = [];
}

/// <summary>An order waiting for goods of a receipt.</summary>
public sealed record ReceiptWaitingOrder(Guid Id, string Code, OrderPriority Priority);

/// <summary>A receipt in the list.</summary>
public sealed record ReceiptRow(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    Guid SupplierId,
    string SupplierName,
    string? ExternalNo,
    DateOnly ArrivalDate,
    ReceiptStatus Status,
    string StateText,
    int LineCount,
    int OpenDiscrepancies,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ClosedAt)
{
    /// <summary>Raflandı (T2-02 K7), as on the detail.</summary>
    public ShelvingState Shelving { get; init; }
}

/// <summary>A page of receipts; the total is exact.</summary>
public sealed record ReceiptList(IReadOnlyList<ReceiptRow> Items, int Total);

/// <summary>Mal Kabul, Ayrıntılı Liste: one line of a receipt with its header (K16). No price: that is the detail's, with the cost permission.</summary>
public sealed record ReceiptLineRow(
    Guid ReceiptId,
    string ReceiptCode,
    Guid BranchId,
    string BranchCode,
    string SupplierName,
    string? ExternalNo,
    DateOnly ArrivalDate,
    string StateText,
    int LineNo,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string? BaseUnit,
    string? ConditionName,
    string? LotNo,
    decimal DocumentQuantity,
    decimal? CountedSound,
    decimal? CountedDamaged);

/// <summary>A page of receipt lines; the total is exact.</summary>
public sealed record ReceiptLineList(IReadOnlyList<ReceiptLineRow> Items, int Total);

/// <summary>Uyuşmazlıklar: one discrepancy with its receipt (K16), the latest receipt first.</summary>
public sealed record DiscrepancyRow(
    Guid Id,
    Guid ReceiptId,
    string ReceiptCode,
    Guid BranchId,
    string BranchCode,
    Guid SupplierId,
    string SupplierName,
    DateOnly ArrivalDate,
    Guid ProductId,
    string InternalCode,
    string Designation,
    DiscrepancyType Type,
    string TypeName,
    decimal Quantity,
    DiscrepancyStatus Status,
    string StatusName,
    DateTimeOffset? DecidedAt,
    string? DecidedByName,
    DateTimeOffset? ReturnedAt,
    string? Note);

/// <summary>A page of discrepancies; the total is exact.</summary>
public sealed record DiscrepancyList(IReadOnlyList<DiscrepancyRow> Items, int Total);

/// <summary>
/// What waits at the locations the caller may see (K15, Bekleyen İşler): receipts waiting for their control, and
/// discrepancies open or waiting to be returned.
/// </summary>
public sealed record ReceiptSummary(int AwaitingControl, int OpenDiscrepancies);

/// <summary>The screen words of a receipt's state (K2), derived from its fields.</summary>
public static class ReceiptTexts
{
    public const string AwaitingControl = "Geldi – kontrol bekliyor";

    public const string Controlled = "Kontrol tamamlandı";

    public const string HasDiscrepancy = "Uyuşmazlık var";

    public const string ReturnPending = "İade bekliyor";

    public const string Closed = "Kapandı";

    public const string Cancelled = "İptal edildi";

    /// <summary>
    /// Where a receipt stands: cancelled, waiting for its control, closed, with an open discrepancy, with goods waiting to be
    /// returned, or controlled (closed by then unless one of those holds it open).
    /// </summary>
    public static string State(ReceiptStatus status, DateTimeOffset? closedAt, bool hasOpen, bool hasReturnPending) => status switch
    {
        ReceiptStatus.Cancelled => Cancelled,
        ReceiptStatus.AwaitingControl => AwaitingControl,
        _ when closedAt is not null => Closed,
        _ when hasOpen => HasDiscrepancy,
        _ when hasReturnPending => ReturnPending,
        _ => Controlled,
    };

    public static string TypeName(DiscrepancyType type) => type switch
    {
        DiscrepancyType.Short => "Eksik",
        DiscrepancyType.Excess => "Fazla",
        DiscrepancyType.Damaged => "Hasarlı",
        _ => type.ToString(),
    };

    public static string StatusName(DiscrepancyStatus status) => status switch
    {
        DiscrepancyStatus.Open => "Karar bekliyor",
        DiscrepancyStatus.ReturnPending => "İade edilecek",
        DiscrepancyStatus.Accepted => "Onaylandı",
        DiscrepancyStatus.Returned => "Tedarikçiye verildi",
        DiscrepancyStatus.Void => "Geçersiz",
        _ => status.ToString(),
    };
}
