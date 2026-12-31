using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Contracts;

/// <summary>
/// What a stock movement (Hareket) does. The numbers are stored in the ledger; never renumber them.
/// </summary>
public enum MovementKind
{
    /// <summary>Stok Giriş: goods come in (to a shelf or Gelenler) with a new or matching batch.</summary>
    Receipt = 1,

    /// <summary>Açılış stoğu (issue 14): the stock the business starts with.</summary>
    OpeningBalance = 2,

    /// <summary>Satış.</summary>
    Sale = 3,

    /// <summary>Fire.</summary>
    Waste = 4,

    /// <summary>İç kullanım.</summary>
    InternalUse = 5,

    /// <summary>Raf Taşı.</summary>
    Move = 6,

    /// <summary>Raf Düzelt: the goods were on another shelf than the system said.</summary>
    Correction = 7,

    /// <summary>Muhafaza Değiştir: same bin, another storage condition.</summary>
    ConditionChange = 8,

    /// <summary>Hasarlıya Al.</summary>
    MarkDamaged = 9,

    /// <summary>Hasarlıdan rafa dönüş.</summary>
    RestoreFromDamaged = 10,

    /// <summary>Ayır: into Ayrılanlar, tied to a reservation.</summary>
    Reserve = 11,

    /// <summary>Rafa geri al: out of Ayrılanlar or Gidecekler back onto a shelf.</summary>
    Unreserve = 12,

    /// <summary>Teslim.</summary>
    Deliver = 13,

    /// <summary>Sayım farkı (issue 12): a surplus comes in, a shortage goes out.</summary>
    CountAdjustment = 14,

    /// <summary>Ters hareket: undoes another movement line by line.</summary>
    Reversal = 15,

    /// <summary>
    /// Mal kabul (T2-01): the finished control of a goods receipt. Sound goods go into Gelenler; damaged goods and the
    /// excess are held in Hasarlı under the receipt until a decision.
    /// </summary>
    GoodsReceipt = 16,

    /// <summary>Mal kabul kararı (T2-01): held goods leave their receipt, into Gelenler or into Hasarlı without a document.</summary>
    ReceiptRelease = 17,

    /// <summary>Tedarikçiye iade (T2-01): held goods are handed back to the supplier.</summary>
    SupplierReturn = 18,

    /// <summary>
    /// Toplama (T2-04): goods an order asked for go from a shelf or Gelenler into Gidecekler, tied to the order. They come
    /// back with <see cref="Unreserve"/> and leave with <see cref="Deliver"/>. A transfer's goods are picked the same way
    /// (T2-06) and leave with <see cref="TransferDispatch"/>.
    /// </summary>
    Pick = 19,

    /// <summary>
    /// Araç çıktı (T2-06): the goods picked for a transfer leave Gidecekler and lie in Yoldaki, both at the sending location,
    /// tied to the transfer.
    /// </summary>
    TransferDispatch = 20,

    /// <summary>
    /// Transfer teslim alma (T2-06): goods on the way go from the sender's Yoldaki into Gelenler of the receiving location.
    /// The one kind that touches two locations.
    /// </summary>
    TransferReceipt = 21,

    /// <summary>
    /// Transfer: gönderende kalan (T2-06, K17): goods that never left, or came back with the vehicle, go from Yoldaki to a shelf
    /// or Gelenler of the sending location.
    /// </summary>
    TransferReturn = 22,

    /// <summary>Transfer kaybı (T2-06, K17): goods that were lost on the way leave the stock, out of the sender's Yoldaki.</summary>
    TransferLoss = 23,
}

/// <summary>
/// The kind of document a movement or a balance is tied to. The documents themselves belong to later work (11, 12, 14,
/// T2); stock keeps only the reference. The numbers are stored; never renumber them.
/// </summary>
public enum DocumentKind
{
    None = 0,
    Reservation = 1,
    CustomerOrder = 2,
    Transfer = 3,
    GoodsReceipt = 4,
    CountSession = 5,
    OpeningImport = 6,

    /// <summary>A putaway list (T2-02): the shelving movements from Gelenler carry it, under its RL- code.</summary>
    PutawayList = 7,
}

/// <summary>What the kinds of document have in common.</summary>
public static class DocumentKinds
{
    /// <summary>
    /// Whether this kind is a customer order (T2-03, K2): the AYR- papers of the first reservations live on beside the MS- ones. For
    /// values in memory only: a query cannot translate the call, so expressions name the same two kinds.
    /// </summary>
    public static bool IsOrder(DocumentKind kind) => kind is DocumentKind.Reservation or DocumentKind.CustomerOrder;
}

/// <summary>
/// An opaque reference to a document. "No document" is <see cref="None"/> (kind 0 and an empty id), never null, so the
/// balance key and its equality stay simple.
/// </summary>
public readonly record struct DocumentRef(DocumentKind Kind, Guid Id)
{
    public static readonly DocumentRef None = new(DocumentKind.None, Guid.Empty);

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsNone => Kind == DocumentKind.None && Id == Guid.Empty;
}

/// <summary>
/// A storage condition (Muhafaza Durumu): how the goods are packed. A smaller <see cref="Priority"/> is consumed first.
/// <see cref="IsDefault"/> is what a new entry gets when none is chosen; <see cref="IsUnspecified"/> is the system row
/// ("Belirtilmemiş") of goods whose category does not track the condition.
/// </summary>
public sealed record StorageConditionInfo(
    Guid Id, string Name, int Priority, bool IsDefault, bool IsUnspecified, bool IsActive, byte[]? RowVersion = null)
{
    private readonly VersionBytes version = new(RowVersion);

    /// <summary>What an edit window sends back as the version it opened.</summary>
    public byte[]? RowVersion { get => version.Bytes; init => version = new(value); }
}

/// <summary>
/// Creates or changes a storage condition; the default and the unspecified row cannot be made inactive.
/// <see cref="RowVersion"/> is the version the editor opened; when the condition has changed since, or lost the default to
/// another one, the update is refused with 409.
/// </summary>
public sealed record SaveStorageConditionRequest(
    string Name, int Priority, bool IsDefault = false, bool IsActive = true, byte[]? RowVersion = null);

/// <summary>One storage condition's share of a location's goods on shelves and in Gelenler.</summary>
public sealed record ConditionQuantity(Guid ConditionId, string Name, int Priority, decimal Quantity);

/// <summary>
/// A product's stock at one location, in its base unit. <see cref="Available"/> (Satılabilir Stok) is <see cref="AvailableStock"/>:
/// shelves plus Gelenler less <see cref="Allocated"/> (what the open orders hold there, T2-03). <see cref="Incoming"/> is
/// what stands in Gelenler, allocated or not. The areas are apart. <see cref="AvailableByCondition"/> splits the goods
/// themselves in priority order: an allocation names no condition, so its sum is Available + Allocated ("elde … ·
/// tahsisli …").
/// </summary>
public sealed record BranchStockLevels(
    Guid BranchId,
    decimal Available,
    decimal Incoming,
    decimal Reserved,
    decimal Outgoing,
    decimal InTransit,
    decimal Damaged,
    IReadOnlyList<ConditionQuantity> AvailableByCondition)
{
    /// <summary>How much of the goods on shelves and in Gelenler is allocated to open orders (Tahsisli).</summary>
    public decimal Allocated { get; init; }
}

/// <summary>
/// Satılabilir Stok (T2-03, K7), the one place it is worked out: the goods on shelves and in Gelenler less what is allocated
/// to open orders there. The engine keeps the allocation within the goods, so it is never below zero; a read that
/// catches the two between commits is held at zero.
/// </summary>
public static class AvailableStock
{
    public static decimal Of(decimal shelvesAndIncoming, decimal allocated) => Math.Max(0m, shelvesAndIncoming - allocated);
}

/// <summary>A product's stock at the locations that hold any.</summary>
public sealed record ProductStockLevels(Guid ProductId, IReadOnlyList<BranchStockLevels> Branches);

/// <summary>Stock levels for search (issue 08) and the screens.</summary>
public interface IStockAvailability
{
    /// <summary>
    /// The stock of the given products at the locations the calling user may see. Without the stock view permission, or
    /// without stock, a product is not in the answer; without a calling user (background work) the answer is empty.
    /// Quantities are in base units.
    /// </summary>
    Task<IReadOnlyDictionary<Guid, ProductStockLevels>> GetAsync(
        IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);

    /// <summary>
    /// Which products have stock for sale (Satılabilir &gt; 0, so none whose goods are all allocated) at the locations the calling user may see, without naming
    /// them first: the search asks it when a layer has more candidates than one <see cref="GetAsync"/> call reads, so a
    /// card in stock is never cut off (issue 08). Empty under the same rules as <see cref="GetAsync"/>.
    /// </summary>
    Task<StockedProducts> GetStockedAsync(Guid? branchId, CancellationToken cancellationToken = default);
}

/// <summary>
/// The products with stock for sale: <paramref name="Here"/> at the location asked about (empty when none was),
/// <paramref name="Anywhere"/> at any location the caller may see.
/// </summary>
public sealed record StockedProducts(IReadOnlySet<Guid> Here, IReadOnlySet<Guid> Anywhere)
{
    public static readonly StockedProducts None = new(new HashSet<Guid>(), new HashSet<Guid>());
}

/// <summary>Whether a stock card has stock or movements; the catalog asks it before changing a card's units or tracking.</summary>
public interface IStockUsage
{
    /// <summary>
    /// True when the card has a balance or ever had a movement (even if every balance is zero now), or is on a goods receipt
    /// still waiting for its control or on an open customer order.
    /// </summary>
    Task<bool> HasStockOrMovementsAsync(Guid productId, CancellationToken cancellationToken = default);

    /// <summary>
    /// True when any of the cards holds, or ever moved, a quantity that is not whole (a balance, a ledger line or a line of an open order); the catalog
    /// asks it before a unit stops taking fractions, since such stock could never leave whole.
    /// </summary>
    Task<bool> AnyHasFractionalQuantityAsync(IReadOnlyCollection<Guid> productIds, CancellationToken cancellationToken = default);
}

/// <summary>One balance in a bin: a product's batch in one storage condition (and document, in the document areas).</summary>
public sealed record BinContentRow(
    Guid ProductId,
    string InternalCode,
    string Designation,
    Guid BaseUnitId,
    Guid BatchId,
    DateOnly ReceiptDate,
    Guid ConditionId,
    decimal Quantity,
    DocumentRef Document)
{
    /// <summary>
    /// The code of the document the goods are held under: a goods receipt (T2-01, K7: "MK-000001 · karar bekliyor") or, in
    /// Ayrılanlar, a customer order (T2-03: "MS-000001"); empty otherwise.
    /// </summary>
    public string? DocumentCode { get; init; }

    /// <summary>The lot number of the goods, when their batch has one: who picks them has to name that batch.</summary>
    public string? LotNo { get; init; }

    /// <summary>
    /// How much of the product is allocated to orders in the whole location ("bu lokasyonda 3 tahsisli"), on rows of a shelf
    /// or Gelenler; an allocation names no shelf. Zero elsewhere.
    /// </summary>
    public decimal AllocatedAtBranch { get; init; }
}

/// <summary>A location whose stock the caller may see (<c>GET /api/stock/branches</c>): what Ürün Ara names locations by.</summary>
public sealed record StockBranchSummary(Guid BranchId, string Code, string Name)
{
    /// <summary>Whether the caller may work with its stock (İşlem), and so send goods from it.</summary>
    public bool CanOperate { get; init; }

    /// <summary>A warehouse rather than a store: where goods are usually sent from.</summary>
    public bool IsWarehouse { get; init; }
}

/// <summary>A page of what a bin or area holds, ordered by internal code and then receipt date; no cost or price.</summary>
public sealed record BinContents(BinInfo Bin, int Total, IReadOnlyList<BinContentRow> Rows);

/// <summary>One balance of a product at a location the caller may see.</summary>
public sealed record ProductStockRow(
    Guid BranchId,
    Guid BinId,
    string BinCode,
    BinKind BinKind,
    Guid BatchId,
    DateOnly ReceiptDate,
    Guid ConditionId,
    decimal Quantity,
    DocumentRef Document);

/// <summary>A product's stock: the totals per location and every balance behind them.</summary>
public sealed record ProductStockDetail(Guid ProductId, ProductStockLevels Levels, IReadOnlyList<ProductStockRow> Rows);
