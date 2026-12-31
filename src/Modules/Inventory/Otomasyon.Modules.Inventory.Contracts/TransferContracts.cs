namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>Where a transfer (T2-06) stands. The numbers are stored; never renumber them.</summary>
public enum TransferStatus
{
    /// <summary>Hazırlanıyor: it is picked at the sending location; nothing has left.</summary>
    Preparing = 1,

    /// <summary>Yolda: the vehicle left; what is not taken over yet lies in the sender's Yoldaki.</summary>
    OnTheWay = 2,

    /// <summary>Teslim alındı: nothing of it is on the way any more.</summary>
    Received = 3,

    /// <summary>İptal edildi: given up before anything left.</summary>
    Cancelled = 4,
}

/// <summary>Where a transfer stands in words, the same on the screens and in Excel.</summary>
public static class TransferStatusTexts
{
    public static string Name(TransferStatus status) => status switch
    {
        TransferStatus.Preparing => "Hazırlanıyor",
        TransferStatus.OnTheWay => "Yolda",
        TransferStatus.Received => "Teslim alındı",
        TransferStatus.Cancelled => "İptal edildi",
        _ => status.ToString(),
    };
}

/// <summary>Where a report of surplus goods (T2-06, K18) stands. The numbers are stored; never renumber them.</summary>
public enum TransferSurplusState
{
    /// <summary>The sender has not decided yet.</summary>
    Open = 1,

    /// <summary>Sevke eklendi: the goods joined the transfer.</summary>
    Added = 2,

    /// <summary>Reddedildi, with a reason.</summary>
    Rejected = 3,
}

/// <summary>Permission keys of the transfers (Stok › Transfer, T2-06 K16). Picking for one is <see cref="PickListPermissions.Execute"/>.</summary>
public static class TransferPermissions
{
    /// <summary>The transfers from and to the locations the user may see, and their detail.</summary>
    public const string View = "Inventory.Transfers.View";

    /// <summary>Opens and cancels a transfer, takes its goods back to a shelf, sends the vehicle (İşlem access at the sending location).</summary>
    public const string Create = "Inventory.Transfers.Create";

    /// <summary>Takes the goods over and reports surplus ones (İşlem access at the receiving location).</summary>
    public const string Receive = "Inventory.Transfers.Receive";

    /// <summary>Decides on goods that did not arrive (they stayed at the sender, or are lost) and on surplus ones (İşlem access at the sending location).</summary>
    public const string Resolve = "Inventory.Transfers.Resolve";

    /// <summary>The transfers and their products as Excel files (with <see cref="View"/>).</summary>
    public const string Export = "Inventory.Transfers.Export";
}

/// <summary>Limits of a transfer's texts and lines.</summary>
public static class TransferLimits
{
    public const int NoteLength = 500;

    public const int ReasonLength = 200;

    public const int MaxLines = 500;
}

/// <summary>A product to send: how much, in the unit named or in the card's base unit.</summary>
public sealed record TransferProduct(Guid ProductId, decimal Quantity, Guid? UnitId = null);

/// <summary>
/// Opens a transfer (T2-06, K9): it asks for goods and neither holds nor allocates any. The key is required: the transfer's id
/// is made from it, so the same form sent again finds the same transfer.
/// </summary>
public sealed record OpenTransferRequest(
    string? IdempotencyKey, Guid SourceBranchId, Guid TargetBranchId, IReadOnlyList<TransferProduct>? Lines, string? Note = null);

/// <summary>Goods in Gelenler of the sending location to send on: how much, in the unit named or the card's base unit, in one condition or any.</summary>
public sealed record TransferIncomingLine(Guid ProductId, decimal Quantity, Guid? UnitId = null, Guid? ConditionId = null);

/// <summary>
/// Depoya gönder (T2-06, K19): opens a transfer and writes its goods from Gelenler to Gidecekler, together and without a pick
/// list. Goods allocated to orders need <see cref="OverrideAllocation"/> and its permission. With a
/// <see cref="SourceDocument"/> only the goods it brought are taken, as a putaway list for it does. Refused, it opens nothing.
/// </summary>
public sealed record SendIncomingRequest(
    string? IdempotencyKey, Guid SourceBranchId, Guid TargetBranchId, IReadOnlyList<TransferIncomingLine>? Lines, string? Note = null, bool OverrideAllocation = false,
    DocumentRef? SourceDocument = null);

/// <summary>Cancels a transfer nothing of which has left; its goods in Gidecekler go back to a shelf first (K13b).</summary>
public sealed record CancelTransferRequest(string? Reason);

/// <summary>
/// The customer order a transfer fetches goods for (Bağlı transfer, T2-08), as both ends see it: its code, how urgent it is
/// and whether it was cancelled since; never whose it is.
/// </summary>
public sealed record TransferOrder(Guid Id, string Code, OrderPriority Priority, bool IsCancelled)
{
    /// <summary>The caller may see the order's location, so with the right to see orders its code is a link.</summary>
    public bool CanOpen { get; init; }

    /// <summary>The order takes no goods any more: it was cancelled, or delivered. What still comes for it is its location's.</summary>
    public bool IsClosed { get; init; }

    /// <summary>Goods of the transfer lie in the sender's Gidecekler: picked, and neither sent nor put back.</summary>
    public bool AnyPicked { get; init; }
}

/// <summary>A transfer in a list: from where, to where and where it stands.</summary>
public sealed record TransferItem(
    Guid Id,
    string Code,
    Guid SourceBranchId,
    string SourceBranchCode,
    Guid TargetBranchId,
    string TargetBranchCode,
    TransferStatus Status,
    string? Note,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    DateTimeOffset? DispatchedAt,
    DateTimeOffset? ReceivedAt,
    int LineCount)
{
    /// <summary>
    /// Goods did not come with the rest and wait for the sender's decision (K17). Goods added to the transfer afterwards that
    /// are only on their way are not missing.
    /// </summary>
    public bool HasMissing { get; init; }

    /// <summary>The order it fetches goods for; null for any other transfer.</summary>
    public TransferOrder? Order { get; init; }
}

public sealed record TransferPage(int Total, IReadOnlyList<TransferItem> Items);

/// <summary>
/// A product of a transfer, in base units: asked for, picked and waiting in the sender's Gidecekler (null for who does not see
/// the sending location, K15), sent, taken over, and still on the way.
/// </summary>
public sealed record TransferLineInfo(
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid BaseUnitId,
    string BaseUnitName,
    decimal Quantity,
    decimal? InOutgoing,
    decimal Sent,
    decimal Received,
    decimal OnTheWay)
{
    /// <summary>What was sent and, as was decided, never left the sender or came back to it.</summary>
    public decimal Kept { get; init; }

    /// <summary>What was sent and, as was decided, is lost.</summary>
    public decimal Lost { get; init; }

    /// <summary>The part of <see cref="Sent"/> that was not picked: surplus goods added after the vehicle left (K18).</summary>
    public decimal Added { get; init; }

    /// <summary>
    /// What a transfer that fetches goods for an order has set aside at the sender and can still pick (T2-08); null for who does
    /// not see that location, and zero for any other transfer.
    /// </summary>
    public decimal? Allocated { get; init; }
}

public sealed record TransferDetail(
    TransferItem Header,
    IReadOnlyList<TransferLineInfo> Lines,
    DateTimeOffset? CancelledAt,
    string? CancelledByName,
    string? CancelReason)
{
    /// <summary>Its open pick list; null when it has none and for who may not see the sender's pick lists (K15).</summary>
    public OpenPickList? OpenPickList { get; init; }

    /// <summary>What waits in Gidecekler, was sent, came and is on the way, by product and condition: what "Araç çıktı" and "Teslim al" name.</summary>
    public IReadOnlyList<TransferGoods> Goods { get; init; } = [];

    /// <summary>
    /// Its dispatch slips, the newest first; both sides see them. Empty before a vehicle left, and for one that left before
    /// slips were written.
    /// </summary>
    public IReadOnlyList<DispatchSlipItem> Slips { get; init; } = [];

    /// <summary>The caller may do the sender's steps (permission and İşlem access at the sending location).</summary>
    public bool CanSend { get; init; }

    /// <summary>The caller may open its pick list ("Topla" and İşlem access at the sending location); sending is another permission.</summary>
    public bool CanPick { get; init; }

    /// <summary>The caller may take the goods over (permission and İşlem access at the receiving location).</summary>
    public bool CanReceive { get; init; }

    /// <summary>The caller may decide on goods that did not arrive and on surplus ones (permission and İşlem access at the sending location).</summary>
    public bool CanResolve { get; init; }

    /// <summary>Reports of surplus goods, the newest first; both sides see where each stands and why (K18).</summary>
    public IReadOnlyList<TransferSurplusInfo> Surpluses { get; init; } = [];

    /// <summary>Hareketler: every vehicle that left, every arrival and every decision, the newest first; both sides see them (K17).</summary>
    public IReadOnlyList<TransferStep> Steps { get; init; } = [];

    /// <summary>
    /// What lies in the sender's Gidecekler while it is being prepared, by batch, condition and the shelf it came from: what "Rafa geri
    /// al" names (T2-09, K6). Empty for who may not put it back.
    /// </summary>
    public IReadOnlyList<PutBackRow> Held { get; init; } = [];
}

/// <summary>
/// Goods the receiver reported that nobody sent (K18), in base units, with what the sender decided: the slip of the goods it
/// added, or why it rejected the report.
/// </summary>
public sealed record TransferSurplusInfo(
    Guid Id,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BaseUnitName,
    decimal Quantity,
    string? Note,
    DateTimeOffset ReportedAt,
    string? ReportedByName,
    TransferSurplusState State,
    DateTimeOffset? ResolvedAt,
    string? ResolvedByName,
    string? Reason,
    string? SlipCode);

/// <summary>A movement of a transfer after its goods were picked: what was done, by whom, when and why. Never undone.</summary>
public sealed record TransferStep(
    MovementKind Kind, DateTimeOffset At, string? ByName, string? Reason, string? SlipCode, IReadOnlyList<TransferStepLine> Lines);

/// <summary>
/// A product and condition of a <see cref="TransferStep"/>, in base units. <see cref="Place"/> is the sender's shelf or area
/// goods that stayed there were put on, or surplus goods were taken from; null for who does not see the sending location (K15).
/// </summary>
public sealed record TransferStepLine(
    string InternalCode, string Designation, string BaseUnitName, string ConditionName, decimal Quantity, string? Place);

/// <summary>
/// The goods of a transfer in one storage condition, in base units; <see cref="InOutgoing"/> is null for who does not see the
/// sending location (K15).
/// </summary>
public sealed record TransferGoods(
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BaseUnitName,
    bool BaseUnitAllowsFraction,
    Guid ConditionId,
    string ConditionName,
    decimal? InOutgoing,
    decimal Sent,
    decimal Received,
    decimal OnTheWay);

/// <summary>How much of a product in one storage condition leaves or is taken over, in base units.</summary>
public sealed record TransferGoodsLine(Guid ProductId, Guid ConditionId, decimal Quantity);

/// <summary>
/// Araç çıktı (T2-06, K12): all of the transfer's goods in Gidecekler leave. The lines are what the screen showed; when
/// Gidecekler holds anything else by then, nothing is sent (409) and the screen reads it again.
/// </summary>
public sealed record DispatchTransferRequest(string? IdempotencyKey, IReadOnlyList<TransferGoodsLine>? Lines);

/// <summary>Teslim al (T2-06, K13): what came, all of it or a part; the rest stays on the way and may be taken over later.</summary>
public sealed record ReceiveTransferRequest(string? IdempotencyKey, IReadOnlyList<TransferGoodsLine>? Lines);

/// <summary>
/// Gönderende kalmış (T2-06, K17): goods on the way that never left the sender, or came back to it; each goes to a shelf or
/// Gelenler there. Never undone, so it says why.
/// </summary>
public sealed record KeepTransferRequest(string? IdempotencyKey, IReadOnlyList<TransferKeptLine>? Lines, string? Reason);

/// <summary>How much of a product in one storage condition (base units) stayed at the sender, and where it lies.</summary>
public sealed record TransferKeptLine(Guid ProductId, Guid ConditionId, decimal Quantity, Guid ToBinId);

/// <summary>Kayıp (T2-06, K17): goods on the way that will not be found leave the stock. Never undone, so it says why.</summary>
public sealed record LoseTransferRequest(string? IdempotencyKey, IReadOnlyList<TransferGoodsLine>? Lines, string? Reason);

/// <summary>
/// Fazla mal bildir (T2-06, K18): the receiver has more of a product than was sent, or a product nobody sent, in the unit named
/// or in the card's base unit. It moves nothing; the sender decides.
/// </summary>
public sealed record ReportSurplusRequest(string? IdempotencyKey, Guid ProductId, decimal Quantity, Guid? UnitId = null, string? Note = null);

/// <summary>
/// Sevke ekle (T2-06, K18): all of the reported quantity leaves the sender's shelf named, or whichever the smart pick chooses.
/// Goods allocated to orders need <see cref="OverrideAllocation"/> and its permission.
/// </summary>
public sealed record AddSurplusRequest(string? IdempotencyKey, Guid? FromBinId = null, bool OverrideAllocation = false);

/// <summary>Reddet (T2-06, K18): the reported goods are not the sender's to add; the receiver reads why.</summary>
public sealed record RejectSurplusRequest(string? Reason);

/// <summary>How much of a product (base units) goes back to which shelf or Gelenler of the sending location.</summary>
public sealed record TransferReturnLine(Guid ProductId, decimal Quantity, Guid ToBinId)
{
    /// <summary>The batch the goods have in Gidecekler; empty, the pick order chooses (T2-09, K5).</summary>
    public Guid? FromBatchId { get; init; }

    public Guid? FromConditionId { get; init; }

    /// <summary>The condition the goods came back in, when it is another one; empty keeps it.</summary>
    public Guid? ToConditionId { get; init; }
}

/// <summary>Rafa geri al (T2-06, K11): goods of a transfer that has not left go from Gidecekler back to a shelf.</summary>
public sealed record ReturnTransferRequest(string? IdempotencyKey, IReadOnlyList<TransferReturnLine>? Lines, string? Note = null);

/// <summary>What a stock step of a transfer wrote and the transfer as it now stands.</summary>
public sealed record TransferOperationResult(TransferDetail Transfer, StockOperationResult Operation)
{
    /// <summary>The dispatch slip "Araç çıktı" or "Sevke ekle" wrote; null for the other steps.</summary>
    public DispatchSlipItem? Slip { get; init; }

    /// <summary>
    /// What a "Teslim al" put straight into the Gidecekler of the order the transfer fetches goods for (T2-08, K5), per product;
    /// the rest of it lies free in Gelenler. Empty for any other step and any other transfer.
    /// </summary>
    public IReadOnlyList<OrderQuantity> ForOrder { get; init; } = [];
}

/// <summary>A dispatch slip (Sevk fişi, S31) by its number, <c>SF-000001</c>.</summary>
public sealed record DispatchSlipItem(Guid Id, string Code, DateTimeOffset CreatedAt);

/// <summary>
/// A dispatch slip as it is printed: what left with one vehicle, from where to where. Both sides may read it, so it names
/// neither a shelf of the sender nor a price, cost or supplier (K15).
/// </summary>
public sealed record DispatchSlip(
    Guid Id,
    string Code,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    string TransferCode,
    string CompanyName,
    string SourceBranchCode,
    string SourceBranchName,
    string TargetBranchCode,
    string TargetBranchName,
    IReadOnlyList<DispatchSlipLine> Lines)
{
    /// <summary>The number of the customer order the goods are for (T2-08); null without one. Never whose order it is.</summary>
    public string? OrderCode { get; init; }
}

/// <summary>What left of a product in one lot and storage condition, in base units.</summary>
public sealed record DispatchSlipLine(
    string InternalCode,
    string Designation,
    string Name,
    string BrandName,
    string? LotNo,
    string ConditionName,
    decimal Quantity,
    string BaseUnitName);

/// <summary>
/// The transfers that wait for someone where the caller has İşlem access (Bekleyen İşler, T2-06): <paramref name="ToPick"/>,
/// <paramref name="AwaitingVehicle"/> (a half-picked one is in both) and <paramref name="Differences"/> (goods that did not come
/// with the rest, a report of surplus goods without an answer) at the sender, <paramref name="Incoming"/> (a vehicle nothing
/// was taken over from yet) at the receiver. <paramref name="Repeated"/> (T2-13) is how many are both to pick and waiting for the
/// vehicle when the caller sees both rows: it is taken off the badge, no other number is less for it.
/// </summary>
public sealed record TransferSummary(int ToPick, int AwaitingVehicle, int Incoming, int Differences, int Repeated = 0);

/// <summary>A product and condition of a transfer in Gidecekler, in base units.</summary>
public sealed record OutgoingTransferLine(
    Guid ProductId, string InternalCode, string Designation, string BaseUnitName, Guid ConditionId, string ConditionName, decimal Quantity);

/// <summary>A transfer whose picked goods wait for the vehicle in the sender's Gidecekler (Gidecekler ve Teslim, T2-06 K11).</summary>
public sealed record OutgoingTransfer(
    Guid TransferId,
    string Code,
    Guid SourceBranchId,
    string SourceBranchCode,
    Guid TargetBranchId,
    string TargetBranchCode,
    decimal Outgoing,
    IReadOnlyList<OutgoingTransferLine> Lines)
{
    /// <summary>The order it fetches goods for (T2-08); null for any other transfer.</summary>
    public TransferOrder? Order { get; init; }
}

public sealed record OutgoingTransferPage(int Total, IReadOnlyList<OutgoingTransfer> Items);
