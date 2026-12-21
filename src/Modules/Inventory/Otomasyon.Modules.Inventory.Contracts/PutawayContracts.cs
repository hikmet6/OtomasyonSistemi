namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// Why a putaway list (Raflama listesi, T2-02) closed; an open list has none. The numbers are stored; never renumber them.
/// </summary>
public enum PutawayCloseKind
{
    /// <summary>Every line was shelved. A reversal of a shelving opens it again.</summary>
    Completed = 1,

    /// <summary>"Listeyi kapat" with a reason; what was left stays in Gelenler.</summary>
    ByUser = 2,

    /// <summary>The lines left have no goods in Gelenler any more (sold, reserved or moved another way).</summary>
    NothingLeft = 3,
}

/// <summary>
/// Whether the goods a document (a goods receipt) brought into Gelenler are on the shelves (Raflandı, T2-02 K7). Derived
/// from the ledger and the balances, never stored.
/// </summary>
public enum ShelvingState
{
    /// <summary>No goods of the document's batches ever came into Gelenler.</summary>
    NothingToShelve = 0,

    /// <summary>Goods of the document's batches are in Gelenler.</summary>
    Waiting = 1,

    /// <summary>They came into Gelenler and none are left there.</summary>
    Shelved = 2,
}

/// <summary>
/// The numbers T2-02 takes for its document and its live topic. Until the shared enums gain their members (step 6) the
/// code names them only here; the values are stored (the ledger's document kind) and sent (the topic), never renumbered.
/// </summary>
public static class PutawayNumbers
{
    /// <summary>The document kind of a putaway list (the shelving movements carry it as their document).</summary>
    public const DocumentKind Document = (DocumentKind)7;

    /// <summary>The live topic of the putaway lists (opened, closed).</summary>
    public const Otomasyon.SharedKernel.Live.LiveTopic Topic = (Otomasyon.SharedKernel.Live.LiveTopic)8;
}

/// <summary>Permission keys of the putaway lists (Stok › Raflama).</summary>
public static class PutawayPermissions
{
    /// <summary>The lists, their detail and the "Raflanacak" count, at the locations the user may see.</summary>
    public const string View = "Inventory.Putaway.View";

    /// <summary>Opens a list, shelves its lines, closes it (İşlem access at the location).</summary>
    public const string Perform = "Inventory.Putaway.Perform";

    /// <summary>The lists (Liste and Ayrıntılı Liste) as Excel; with <see cref="View"/>.</summary>
    public const string Export = "Inventory.Putaway.Export";
}

/// <summary>A product and condition to put on a new list, in base units (no more than is available).</summary>
public sealed record PutawayLineRequest(Guid ProductId, Guid ConditionId, decimal Quantity);

/// <summary>
/// Opens a putaway list from a location's Gelenler. The key is required (the list's id is made from it).
/// <see cref="SourceDocument"/> limits it to the goods that document brought (a goods receipt). <see cref="Lines"/> empty
/// puts everything available on the list.
/// </summary>
public sealed record OpenPutawayRequest(
    string? IdempotencyKey, Guid BranchId, DocumentRef? SourceDocument = null, string? Note = null, IReadOnlyList<PutawayLineRequest>? Lines = null);

/// <summary>
/// A product and condition in a location's Gelenler (base units): what is there, what open lists already plan, what may
/// still go on a list, and the shelf a new list would suggest.
/// </summary>
public sealed record IncomingItem(
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid BaseUnitId,
    string BaseUnitName,
    Guid ConditionId,
    string ConditionName,
    decimal InIncoming,
    decimal InOpenLists,
    decimal Available,
    Guid? SuggestedBinId,
    string? SuggestedBinCode);

/// <summary>What a location's Gelenler holds for a new list (<c>GET /api/putaway/incoming</c>).</summary>
public sealed record IncomingGoods(Guid BranchId, string BranchCode, DocumentRef SourceDocument, IReadOnlyList<IncomingItem> Items);

/// <summary>A putaway list in a list: open while <see cref="CloseKind"/> is empty; the totals are in base units.</summary>
public sealed record PutawayListItem(
    Guid Id,
    string Code,
    Guid BranchId,
    string BranchCode,
    DocumentRef SourceDocument,
    DateTimeOffset CreatedAt,
    string? CreatedByName,
    bool IsOpen,
    PutawayCloseKind? CloseKind,
    DateTimeOffset? ClosedAt,
    string? CloseReason,
    int LineCount,
    decimal Planned,
    decimal Shelved,
    decimal Remaining,
    string? Note);

public sealed record PutawayListPage(int Total, IReadOnlyList<PutawayListItem> Items);

/// <summary>A shelf a line may go to: its code and how much of the product it holds now.</summary>
public sealed record PutawayShelf(Guid BinId, string Code, decimal Quantity);

/// <summary>A shelving of a line as the ledger has it: where, how much, who and when; a reversal counts negative.</summary>
public sealed record PutawayPlacement(Guid MovementId, Guid BinId, string BinCode, decimal Quantity, DateTimeOffset At, string? ByName, bool IsReversal);

/// <summary>
/// A line of a putaway list (base units). Planned and the suggested shelf are what the list stored when it opened (K3,
/// K4); shelved is read from the ledger; remaining is what is left, no more than Gelenler holds. When the stored shelf
/// is no longer usable (inactive, in a count) <see cref="SuggestionUsable"/> is false and <see cref="Alternatives"/>
/// offers the current ones, best first.
/// </summary>
public sealed record PutawayLine(
    Guid Id,
    int LineNo,
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid BaseUnitId,
    string BaseUnitName,
    Guid ConditionId,
    string ConditionName,
    decimal Planned,
    decimal Shelved,
    decimal Remaining,
    decimal InIncoming,
    Guid? SuggestedBinId,
    string? SuggestedBinCode,
    string? SuggestedBinSortKey,
    bool SuggestionUsable,
    IReadOnlyList<PutawayShelf> Alternatives,
    IReadOnlyList<PutawayPlacement> Placements);

public sealed record PutawayDetail(PutawayListItem Header, IReadOnlyList<PutawayLine> Lines);

/// <summary>A line of a list as Ayrıntılı Liste shows it, with its list's code and state.</summary>
public sealed record PutawayLineRow(
    Guid ListId,
    string Code,
    Guid BranchId,
    string BranchCode,
    bool IsOpen,
    DateTimeOffset CreatedAt,
    Guid ProductId,
    string InternalCode,
    string Designation,
    string ConditionName,
    decimal Planned,
    decimal Shelved,
    decimal Remaining,
    string? SuggestedBinCode);

public sealed record PutawayLinePage(int Total, IReadOnlyList<PutawayLineRow> Items);

/// <summary>
/// Rafla: puts a quantity of a line (in <see cref="UnitId"/>, the base unit when empty) from Gelenler onto a shelf of the
/// list's location. One key per confirmation.
/// </summary>
public sealed record ShelveRequest(string? IdempotencyKey, Guid ToBinId, decimal Quantity, Guid? UnitId = null);

/// <summary>What a shelving wrote and the list as it now stands.</summary>
public sealed record ShelveResult(PutawayDetail List, StockOperationResult Operation);

/// <summary>Listeyi kapat: what is left stays in Gelenler; the reason is required.</summary>
public sealed record ClosePutawayRequest(string? Reason);

/// <summary>"Raflanacak" (Bekleyen İşler): how many products lie in Gelenler at the locations the user may see.</summary>
public sealed record PutawaySummary(int Waiting);
