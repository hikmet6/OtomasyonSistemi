using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// What a stock place is: a shelf bin (Raf) the owner codes freely, or one of the five special areas (Alan) every
/// location has (GLOSSARY: Raf, Alan). The numbers are stored; never renumber them.
/// </summary>
public enum BinKind
{
    Shelf = 1,

    /// <summary>Gelenler.</summary>
    Incoming = 2,

    /// <summary>Gidecekler.</summary>
    Outgoing = 3,

    /// <summary>Ayrılanlar; usable only where the location keeps a reserved area.</summary>
    Reserved = 4,

    /// <summary>Hasarlı.</summary>
    Damaged = 5,

    /// <summary>Yoldaki: virtual, the goods are on the road between locations; it gets no label.</summary>
    InTransit = 6,
}

/// <summary>What the kinds of stock place have in common.</summary>
public static class BinKinds
{
    /// <summary>
    /// Whether goods that stand here count as available, allocated or not: on a shelf or in Gelenler (T2-03, K8). For values in
    /// memory only: a query cannot translate the call, so expressions name the same two kinds.
    /// </summary>
    public static bool IsAvailable(BinKind kind) => kind is BinKind.Shelf or BinKind.Incoming;
}

/// <summary>
/// A bin or special area as other modules and the screens see it. <see cref="Enabled"/> is false only for the
/// Ayrılanlar area of a location that keeps no reserved area; stock must not move into a bin that is inactive or
/// not enabled (issue 10). <see cref="CountLocked"/>: a count (issue 12) holds the shelf; no goods go out (nor, by default, in) until it ends.
/// <see cref="EntryLocked"/>: the count also keeps goods from coming in, because the server's count lock setting says so;
/// the screens' "Sayımda" hints read it here, so they need no right to see counts (re-review 12, m-1).
/// </summary>
public sealed record BinInfo(
    Guid Id,
    Guid BranchId,
    string BranchCode,
    BinKind Kind,
    string Code,
    string? Note,
    bool IsActive,
    bool Enabled,
    bool CountLocked = false,
    bool EntryLocked = false,
    byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

public sealed record CreateBinRequest(string Code, string? Note = null);

/// <summary>
/// Changes a shelf bin; special areas cannot be changed. <see cref="RowVersion"/> is the version the editor opened; when the
/// shelf has been edited since, the update is refused with 409. A count that locks or frees the shelf does not change it.
/// </summary>
public sealed record UpdateBinRequest(string Code, string? Note, bool IsActive, byte[]? RowVersion = null);

/// <summary>
/// Opens many shelf bins from pasted text: each entry of <see cref="Codes"/> is a line, which may itself hold codes
/// separated by commas, semicolons or tabs. <see cref="DryRun"/> only reports what would happen.
/// </summary>
public sealed record BinBatchRequest(IReadOnlyList<string> Codes, string? Note = null, bool DryRun = true);

/// <summary>What happens to one pasted code.</summary>
public enum BinBatchOutcome
{
    /// <summary>A new bin is (or would be) opened.</summary>
    Create = 1,

    /// <summary>The location already has a bin with this code; it is skipped, which is not an error.</summary>
    Exists = 2,

    /// <summary>The code breaks the rules; <see cref="BinBatchItem.Message"/> says why.</summary>
    Invalid = 3,
}

/// <summary>One pasted code: its line (from 1), the code as it would be stored (or as typed when invalid), and the outcome.</summary>
public sealed record BinBatchItem(int Line, string Code, BinBatchOutcome Outcome, string? Message);

/// <summary>
/// The report of a paste. <see cref="Applied"/> is true when the bins were written: never on a dry run, and never
/// when a single line is invalid (then nothing is written).
/// </summary>
public sealed record BinBatchResult(IReadOnlyList<BinBatchItem> Items, int CreatedCount, bool Applied);

/// <summary>
/// A location the caller may see, with its shelf counts (special areas are not counted). <see cref="CanOperate"/> says
/// whether the caller may open and change bins there (if the permission allows it too).
/// </summary>
public sealed record BinBranchSummary(
    Guid BranchId,
    string Code,
    string Name,
    bool CanOperate,
    int ShelfCount,
    int ActiveShelfCount);

public sealed record BinLabelRequest(IReadOnlyList<Guid> BinIds);

/// <summary>
/// The content of one label: <see cref="Payload"/> is the QR text (<c>B:MAGAZA:AB01</c>) and <see cref="Svg"/> the QR
/// code drawn as a scalable SVG. How many copies, which sheet and where they go is the screen's business.
/// </summary>
public sealed record BinLabelInfo(Guid BinId, string BranchCode, string BranchName, BinKind Kind, string Code, string Payload, string Svg);

/// <summary>
/// Reads bins for other modules (ADR 0001): stock (issue 10) checks a bin before moving goods, search (issue 08)
/// opens the bin a label names. It does not check the caller's access to the location; the calling endpoint does.
/// </summary>
public interface IBinDirectory
{
    Task<BinInfo?> FindAsync(Guid binId, CancellationToken cancellationToken = default);

    /// <summary>The bin with this code at the location with this code (both compared in capitals); null if either is unknown.</summary>
    Task<BinInfo?> FindByCodeAsync(string branchCode, string binCode, CancellationToken cancellationToken = default);

    /// <summary>A location's bins: special areas first, then shelves in natural code order.</summary>
    Task<IReadOnlyList<BinInfo>> ListAsync(
        Guid branchId, IReadOnlyCollection<BinKind>? kinds = null, bool includeInactive = true, CancellationToken cancellationToken = default);
}

/// <summary>The fixed codes of the special areas; a shelf bin can never take one of them.</summary>
public static class BinAreas
{
    public const string IncomingCode = "GELENLER";
    public const string OutgoingCode = "GIDECEKLER";
    public const string ReservedCode = "AYRILANLAR";
    public const string DamagedCode = "HASARLI";
    public const string InTransitCode = "YOLDAKI";

    /// <summary>The special areas every location has, in the order the screens list them.</summary>
    public static readonly IReadOnlyList<BinKind> Kinds = [BinKind.Incoming, BinKind.Outgoing, BinKind.Reserved, BinKind.Damaged, BinKind.InTransit];

    public static bool IsArea(BinKind kind) => kind is not BinKind.Shelf;

    /// <summary>The fixed code of a special area.</summary>
    public static string CodeOf(BinKind kind) => kind switch
    {
        BinKind.Incoming => IncomingCode,
        BinKind.Outgoing => OutgoingCode,
        BinKind.Reserved => ReservedCode,
        BinKind.Damaged => DamagedCode,
        BinKind.InTransit => InTransitCode,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "A shelf bin has no fixed code."),
    };
}

/// <summary>Permission keys owned by the Inventory module.</summary>
public static class InventoryPermissions
{
    public const string BinsView = "Inventory.Bins.View";
    public const string BinsManage = "Inventory.Bins.Manage";
    public const string BinsPrintLabels = "Inventory.Bins.PrintLabels";

    /// <summary>Issue 13: the Raflar Excel template (opening shelves from a file); on its own the right to write with it.</summary>
    public const string BinsImport = "Inventory.Bins.Import";

    /// <summary>Issue 13: the shelf list as Excel; the list's own view permission is needed too.</summary>
    public const string BinsExport = "Inventory.Bins.Export";

    /// <summary>Issue 14: the Açılış stoğu Excel template (opening stock, with the cards and shelves it lacks); on its own the right to write with it.</summary>
    public const string OpeningStockImport = "Inventory.OpeningStock.Import";

    /// <summary>Balances, bin contents, the storage condition list and the stock columns of search.</summary>
    public const string StockView = "Inventory.Stock.View";

    /// <summary>Adding, renaming, re-ordering and deactivating storage conditions.</summary>
    public const string StorageConditionsManage = "Inventory.StorageConditions.Manage";

    /// <summary>The purchase cost of batches and entry lines; without it a cost sent with an entry is ignored.</summary>
    public const string CostView = "Inventory.Cost.View";

    /// <summary>
    /// T2-01, K10 (owner ruling S2): changes a batch's purchase price that was already written; no starting role, so the
    /// administrator only. Filling an empty price once needs only <see cref="CostView"/>.
    /// </summary>
    public const string CostChange = "Inventory.Cost.Change";

    /// <summary>The sale price (list price and line price); the same key the catalog checks for the list price.</summary>
    public const string PriceView = "Inventory.Price.View";

    /// <summary>
    /// T2-04, K26 (owner answer S29): changes or removes a sale price that was already written, on an open order and on a
    /// written sale; <see cref="PriceView"/> is needed too. Filling an empty price needs only the view permission.
    /// </summary>
    public const string PriceChange = "Inventory.Price.Change";

    /// <summary>Stok Giriş › Alış girişi (Receipt, with a supplier).</summary>
    public const string StockEntryCreate = "Inventory.StockEntry.Create";

    /// <summary>Stok Giriş › Düzeltme girişi: goods found on a shelf that the system does not know (CountAdjustment, reasoned).</summary>
    public const string StockEntryAdjust = "Inventory.StockEntry.Adjust";

    public const string StockExitSell = "Inventory.StockExit.Sell";

    public const string StockExitWaste = "Inventory.StockExit.Waste";

    public const string StockExitInternalUse = "Inventory.StockExit.InternalUse";

    public const string StockMoveMove = "Inventory.StockMove.Move";

    public const string StockMoveCorrect = "Inventory.StockMove.Correct";

    public const string StockConditionChange = "Inventory.StockCondition.Change";

    public const string DamagedMark = "Inventory.Damaged.Mark";

    public const string DamagedRestore = "Inventory.Damaged.Restore";

    public const string ReservationsView = "Inventory.Reservations.View";

    public const string ReservationsCreate = "Inventory.Reservations.Create";

    public const string ReservationsDeliver = "Inventory.Reservations.Deliver";

    public const string ReservationsCancel = "Inventory.Reservations.Cancel";

    public const string ReservationsExtend = "Inventory.Reservations.Extend";

    /// <summary>Stok › Tahsis › Aşma: take goods allocated to customer orders in a sale, an internal use or a reservation (T2-03, S9).</summary>
    public const string AllocationOverride = "Inventory.Allocation.Override";

    public const string ReasonsManage = "Inventory.Reasons.Manage";

    /// <summary>Raf Sayımı › Görüntüle: the count list, the uncounted shelves and a count's blind detail.</summary>
    public const string CountsView = "Inventory.Counts.View";

    /// <summary>Raf Sayımı › Say: start a count, enter lines, finish, cancel a count still being counted.</summary>
    public const string CountsPerform = "Inventory.Counts.Perform";

    /// <summary>Raf Sayımı › Farkı onayla: sees the system's quantity, writes the difference, sends back, cancels.</summary>
    public const string CountsApprove = "Inventory.Counts.Approve";

    /// <summary>Raf Sayımı › Sayım farkları raporu.</summary>
    public const string CountsDifferences = "Inventory.Counts.Differences";

    /// <summary>Hareket Geçmişi › Görüntüle (issue 15): the movement history, at the locations the user may see.</summary>
    public const string MovementsView = "Inventory.Movements.View";

    /// <summary>Hareket Geçmişi › Excel'e aktar (issue 15); with <see cref="MovementsView"/>.</summary>
    public const string MovementsExport = "Inventory.Movements.Export";

    /// <summary>Hareket Geçmişi › Hareketi geri al (issue 15): posts a movement's reversal where the user may operate.</summary>
    public const string MovementsReverse = "Inventory.Movements.Reverse";

    /// <summary>Stok Durumu and Raf İçeriği › Excel'e aktar (issue 15); with <see cref="StockView"/>.</summary>
    public const string StockExport = "Inventory.Stock.Export";

    /// <summary>Mal Kabul › Görüntüle (T2-01, K14): the receipts, their detail and the discrepancies.</summary>
    public const string ReceivingView = "Inventory.Receiving.View";

    /// <summary>Mal Kabul › Kabul et: open a receipt, enter and count its lines, finish the control, cancel one still waiting.</summary>
    public const string ReceivingPerform = "Inventory.Receiving.Perform";

    /// <summary>Mal Kabul › Onayla (the person in charge): discrepancy decisions, returns, undoing them, cancelling a controlled receipt.</summary>
    public const string ReceivingApprove = "Inventory.Receiving.Approve";

    /// <summary>Mal Kabul › Excel'e aktar; with <see cref="ReceivingView"/>.</summary>
    public const string ReceivingExport = "Inventory.Receiving.Export";

    /// <summary>
    /// Alım Önerisi › Görüntüle (T2-12): sales speed, stock and the suggestion over all locations, whichever the user may see; no
    /// other permission gives it.
    /// </summary>
    public const string PurchaseSuggestionView = "Inventory.PurchaseSuggestion.View";

    /// <summary>Alım Önerisi › Excel'e aktar; with <see cref="PurchaseSuggestionView"/>.</summary>
    public const string PurchaseSuggestionExport = "Inventory.PurchaseSuggestion.Export";
}
