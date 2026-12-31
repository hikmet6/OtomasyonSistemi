namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Where a count (Sayım, issue 12) stands. Counting and PendingApproval are open: the shelf stays locked, an
/// area (Gelenler, Hasarlı) only while it is counted (T2-10). The numbers are stored; never renumber them.
/// </summary>
public enum CountStatus
{
    /// <summary>Sayılıyor: lines are entered; nothing of the system's quantity is shown.</summary>
    Counting = 1,

    /// <summary>Onay bekliyor: the count found a difference; an approver writes it or sends the count back.</summary>
    PendingApproval = 2,

    /// <summary>Onaylandı: the difference was written (or there was none) and the lock is gone.</summary>
    Approved = 3,

    /// <summary>İptal: nothing was written and the lock is gone.</summary>
    Cancelled = 4,
}

/// <summary>The words of a count's state, for the screens and the Excel export.</summary>
public static class CountStatusTexts
{
    public static string Name(CountStatus status) => status switch
    {
        CountStatus.Counting => "Sayılıyor",
        CountStatus.PendingApproval => "Onay bekliyor",
        CountStatus.Approved => "Onaylandı",
        CountStatus.Cancelled => "İptal",
        _ => status.ToString(),
    };
}

/// <summary>How a count task (Sayım görevi, T2-05) closed. The numbers are stored; never renumber them.</summary>
public enum CountTaskCloseKind
{
    /// <summary>A count of the shelf was approved, or finished without a difference.</summary>
    Counted = 1,

    /// <summary>Its last "Bulunamadı" mark was withdrawn.</summary>
    Withdrawn = 2,

    /// <summary>The shelf was made inactive or deleted.</summary>
    BinClosed = 3,
}

/// <summary>Opens a shelf count: the key makes the count's id, so the same form sent twice is one count.</summary>
public sealed record StartCountRequest(string? IdempotencyKey, Guid BinId, string? Note = null);

/// <summary>
/// One counted pile: the client makes <see cref="LineId"/>, so the same line sent again is one line. <see cref="Quantity"/>
/// is in <see cref="UnitId"/> (the base unit when null); <see cref="ConditionId"/> only on a card that tracks it.
/// </summary>
public sealed record CountLineInput(Guid LineId, Guid ProductId, decimal Quantity, Guid? UnitId = null, Guid? ConditionId = null);

public sealed record AddCountLinesRequest(IReadOnlyList<CountLineInput> Lines);

public sealed record ChangeCountLineRequest(decimal Quantity, Guid? UnitId = null, Guid? ConditionId = null);

/// <summary>A line as the counter entered it (base units, and the unit it was typed in); never the system's quantity.</summary>
public sealed record CountLineInfo(
    Guid LineId,
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid ConditionId,
    string ConditionName,
    decimal Quantity,
    Guid BaseUnitId,
    string BaseUnitName,
    Guid? EnteredUnitId,
    decimal? EnteredQuantity);

/// <summary>
/// A count in a list: who started it, how many lines it has, whether it is open for too long, and when it was approved or
/// cancelled (<see cref="ReviewedAt"/>). No system quantity, no difference.
/// </summary>
public sealed record CountListItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    Guid BinId,
    string BinCode,
    CountStatus Status,
    DateTimeOffset StartedAt,
    Guid? StartedBy,
    string? StartedByName,
    int LineCount,
    bool IsStale,
    string? Note,
    DateTimeOffset? ReviewedAt = null)
{
    /// <summary>What is counted: a shelf, Gelenler or Hasarlı (T2-10); an area is locked only while it is counted.</summary>
    public BinKind BinKind { get; init; } = BinKind.Shelf;
}

public sealed record CountList(int Total, IReadOnlyList<CountListItem> Items);

/// <summary>A count as the counter sees it: blind (the lines entered, the note of a send-back).</summary>
public sealed record CountDetail(CountListItem Header, string? ReturnNote, IReadOnlyList<CountLineInfo> Lines);

/// <summary>Finishes counting; a count with no line needs <see cref="ConfirmEmpty"/> ("Raf boş").</summary>
public sealed record SubmitCountRequest(bool ConfirmEmpty = false);

/// <summary>Approved: there was no difference and the lock is gone. PendingApproval: an approver decides.</summary>
public sealed record SubmitCountResult(CountStatus Status);

/// <summary>A key of the review (product and storage condition): counted, the system's quantity and the difference (counted − system), base units.</summary>
public sealed record CountReviewRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid ConditionId,
    string ConditionName,
    Guid BaseUnitId,
    string BaseUnitName,
    decimal System,
    decimal Counted,
    decimal Difference)
{
    /// <summary>Of a surplus: where else the location has the product (T2-10, K13), in any storage condition; the goods may only lie on the wrong shelf.</summary>
    public IReadOnlyList<CountElsewhere> Elsewhere { get; init; } = [];
}

/// <summary>Goods of no document the system has in another place of the counted one's location, in base units.</summary>
public sealed record CountElsewhere(string BinCode, decimal Quantity);

/// <summary>
/// Goods that came into the shelf after the count started (only possible while the count lock lets entries in, a
/// setting): the approver sees them next to the difference. Empty while entries are locked.
/// </summary>
public sealed record CountEntrySinceStart(Guid ProductId, string InternalCode, string Designation, decimal Quantity, string BaseUnitName, DateTimeOffset At);

/// <summary>
/// What an approver sees (Counts.Approve): the lines, the system's quantity per key and the difference; <see cref="Stamp"/>
/// is sent back with the approval so a shelf that changed meanwhile is not approved blind.
/// </summary>
public sealed record CountReview(
    CountListItem Header,
    IReadOnlyList<CountLineInfo> Lines,
    IReadOnlyList<CountReviewRow> Rows,
    string Stamp,
    IReadOnlyList<CountEntrySinceStart> EntriesSinceStart)
{
    /// <summary>Goods of receipts that wait for a decision in Hasarlı (T2-10, K5): counted with the rest, but no shortage is written off them.</summary>
    public IReadOnlyList<CountHeldGoods> Held { get; init; } = [];

    /// <summary>
    /// Of every product an area's count found too many or too few of (T2-10): its goods that are in a document or on their way at
    /// the location. They may have been counted, or hide a shortage; nothing in the book tells which. Empty for a shelf.
    /// </summary>
    public IReadOnlyList<CountDocumentGoods> InDocuments { get; init; } = [];

    /// <summary>
    /// What moved through an area since its finish in the direction of a difference, the oldest first: goods that left of a
    /// product counted short, goods that came of one counted over (T2-10). The difference may have been recorded with it. Empty for a shelf.
    /// </summary>
    public IReadOnlyList<CountMovedSince> MovedSinceFinish { get; init; } = [];
}

/// <summary>Where goods stand that an area's count may have met without the book having them there free (T2-10).</summary>
public enum CountDocumentState
{
    /// <summary>On a receipt whose control is not finished.</summary>
    AwaitingControl = 1,

    /// <summary>In Hasarlı until the receipt's discrepancy is settled.</summary>
    HeldInDamaged = 2,

    /// <summary>In Gidecekler for an order or a transfer.</summary>
    InOutgoing = 3,

    /// <summary>In Ayrılanlar for an order.</summary>
    InReserved = 4,

    /// <summary>On the way here, not taken over.</summary>
    ComingHere = 5,

    /// <summary>Sent from here, not taken over; some of it may have stayed behind.</summary>
    SentFromHere = 6,

    /// <summary>More came with a transfer than was sent, and the sender has not answered yet.</summary>
    SurplusHere = 7,

    /// <summary>The same, reported about a transfer this location sent.</summary>
    SurplusFromHere = 8,

    /// <summary>Picked at the sender for a transfer to here and not marked as sent. Only for a product counted over.</summary>
    NotDispatched = 9,

    /// <summary>The rest of an open putaway list. Only for a product counted short: it may stand on its shelf already.</summary>
    NotShelved = 10,

    /// <summary>The rest of an open pick list's line that takes from Gelenler; the document is the one it picks for. Only for a product counted short.</summary>
    NotPicked = 11,
}

/// <summary>
/// Goods of one product in one document and one state, in base units. <see cref="Quantity"/> is zero for a receipt line of which
/// nothing was entered yet.
/// </summary>
public sealed record CountDocumentGoods(
    DocumentRef Document, string DocumentCode, CountDocumentState State, Guid ProductId, string InternalCode, string Designation, decimal Quantity,
    string BaseUnitName);

/// <summary>Goods of one movement that left the area (<see cref="CameIn"/> false) or came into it; <see cref="DocumentCode"/> is null for a movement without a document.</summary>
public sealed record CountMovedSince(
    Guid ProductId, string InternalCode, string Designation, MovementKind Kind, DocumentRef Document, string? DocumentCode, bool CameIn, decimal Quantity,
    string BaseUnitName, DateTimeOffset At);

/// <summary>Goods of one receipt lying in Hasarlı until its discrepancy is settled.</summary>
public sealed record CountHeldGoods(
    Guid ReceiptId, string ReceiptCode, Guid ProductId, string InternalCode, string Designation, string ConditionName, decimal Quantity, string BaseUnitName);

/// <summary>Writes the difference: the stamp of the review shown, and the reason (scope CountDifference) with its note.</summary>
public sealed record ApproveCountRequest(string? IdempotencyKey, string Stamp, Guid ReasonId, string? Note = null);

/// <summary>The movement written (none when the approval came again under the same key and nothing new was posted).</summary>
public sealed record ApproveCountResult(Guid? MovementId, bool AlreadyPosted, int ShortageCount, int SurplusCount);

/// <summary>Sends a count back to counting ("Yeniden say"); the note is required and shown to the counter.</summary>
public sealed record ReturnCountRequest(string Note);

public sealed record CancelCountRequest(string? Note = null);

/// <summary>
/// A shelf of the uncounted list: whether it holds goods (never how many), when it was last counted (an approved count) and
/// the code of a count open on it.
/// </summary>
public sealed record UncountedBin(Guid BinId, string Code, bool HasStock, DateTimeOffset? LastCountedAt, string? LastCountCode, string? OpenCountCode);

/// <summary>The uncounted shelves; <see cref="ShelfTotal"/> and <see cref="CountedTotal"/> are the progress over the stocked shelves, whatever the filter.</summary>
public sealed record UncountedBinList(int ShelfTotal, int CountedTotal, IReadOnlyList<UncountedBin> Items);

/// <summary>A row of the Sayım Farkları report: one key of an approved count whose difference is not zero. No price or cost.</summary>
public sealed record CountDifferenceRow(
    Guid SessionId,
    string SessionCode,
    DateTimeOffset ApprovedAt,
    string BranchCode,
    string BinCode,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string ConditionName,
    string BaseUnitName,
    decimal System,
    decimal Counted,
    decimal Difference,
    string? Reason,
    string? ApprovedByName);

public sealed record CountDifferenceList(int Total, IReadOnlyList<CountDifferenceRow> Items);

/// <summary>
/// The counts that need someone (issue 16's Bekleyen İşler): open, waiting for approval, open for too long.
/// <see cref="LocksEntry"/> says whether a count also keeps goods from coming into its shelf (a setting).
/// <see cref="OpenTasks"/> are the shelves with a count task (T2-05); <see cref="TasksToCount"/> leaves out those that are
/// being counted, which <see cref="Open"/> has already. <see cref="OpenRounds"/> are the full counts that go on (T2-10).
/// </summary>
public sealed record CountSummary(int Open, int PendingApproval, int Stale, bool LocksEntry = true, int OpenTasks = 0, int TasksToCount = 0, int OpenRounds = 0);

/// <summary>
/// An open count task (Sayım görevi, T2-05): a shelf where goods were not found while picking. <see cref="Products"/> are
/// the cards marked there; no quantity is named, since the count is blind. A count that runs on the shelf is named.
/// </summary>
public sealed record CountTaskItem(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    Guid BinId,
    string BinCode,
    DateTimeOffset OpenedAt,
    string? OpenedByName,
    int MissCount,
    IReadOnlyList<string> Products,
    Guid? OpenCountId = null,
    string? OpenCountCode = null,
    CountStatus? OpenCountStatus = null)
{
    /// <summary>A shelf, or Gelenler (T2-10, K6).</summary>
    public BinKind BinKind { get; init; } = BinKind.Shelf;
}

public sealed record CountTaskList(int Total, IReadOnlyList<CountTaskItem> Items);

/// <summary>What became of a "Bulunamadı" mark (T2-05, K14), as the report shows and filters it.</summary>
public enum ShelfMissState
{
    /// <summary>The shelf still waits for its count.</summary>
    Open,

    /// <summary>An approved count closed the shelf's task.</summary>
    Counted,

    /// <summary>The shelf was made inactive before it was counted.</summary>
    BinClosed,

    /// <summary>The mark was taken back ("Geri al").</summary>
    Withdrawn,
}

/// <summary>The state of a mark in words, the same on the screen and in Excel.</summary>
public static class ShelfMissTexts
{
    public static string Of(ShelfMissState state) => state switch
    {
        ShelfMissState.Open => "Sayım bekliyor",
        ShelfMissState.Counted => "Sayıldı",
        ShelfMissState.BinClosed => "Raf pasife alındı",
        _ => "Geri alındı",
    };

    /// <summary>"Eksik" when the line had taken some of its goods from the shelf, "Bulunamadı" when it had taken none.</summary>
    public static string Name(bool isShort) => isShort ? "Eksik" : "Bulunamadı";
}

/// <summary>
/// A row of the Bulunamayanlar report (T2-05, K14): one mark with the quantities of that moment, in base units.
/// <see cref="Counted"/> and <see cref="CountSystem"/> are what the count that closed the task found of the same product and
/// condition; null while there is none. The source is the document the goods were picked for, an order or a transfer.
/// </summary>
public sealed record MissingRow(
    Guid Id,
    DateTimeOffset At,
    string BranchCode,
    string BinCode,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string BrandName,
    string ConditionName,
    string BaseUnitName,
    bool IsShort,
    decimal Missing,
    decimal Picked,
    decimal System,
    DocumentRef SourceDocument,
    string SourceCode,
    Guid ListId,
    string ListCode,
    string? ByName,
    ShelfMissState State,
    Guid? CountId = null,
    string? CountCode = null,
    decimal? Counted = null,
    decimal? CountSystem = null);

public sealed record MissingList(int Total, IReadOnlyList<MissingRow> Items);

/// <summary>The count's limits (issue 12; defaults changeable later in code).</summary>
public static class CountLimits
{
    /// <summary>The most lines one count holds.</summary>
    public const int MaxLines = 500;

    /// <summary>A count open longer than this gets the "24 saatten uzun süredir açık" chip and counts as stale.</summary>
    public const int StaleHours = 24;

    public const int NoteLength = 500;

    /// <summary>The "older than" choices of the uncounted list, in days.</summary>
    public static readonly IReadOnlyList<int> OlderThanDays = [30, 90, 180];
}
