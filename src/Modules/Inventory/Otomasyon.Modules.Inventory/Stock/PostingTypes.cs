using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// Who posts and what the calling endpoint lets them record. The function permission (may this user sell?) is the
/// endpoint's check; the flags say whether a price or cost sent with the lines is kept (without the permission it is
/// ignored, like the catalog's list price) and whether they may take goods allocated to orders (T2-03, K10).
/// </summary>
internal sealed record PostingActor(Guid UserId, bool MayRecordPrice = false, bool MayRecordCost = false, bool MayOverrideAllocation = false);

/// <summary>
/// One stock operation: a kind and its lines, posted in one transaction (ADR 0003, 0007). <see cref="IdempotencyKey"/>
/// is the form's one-time key: the same key with the same body returns the first result. <see cref="Fingerprint"/> is
/// what else the form said that the movement does not keep (a reservation's last day, "all that is left"); it counts
/// in the body's hash only. <see cref="NewDocument"/> is the document step written in the same transaction: the header
/// of a document the posting opens (a reservation), or the closing of the document whose difference it writes (a count).
/// It is not part of the body's hash. Nor is <see cref="OverrideAllocation"/>: the user, told that the goods are allocated to orders,
/// sends the same form again and takes them (T2-03, K10).
/// </summary>
internal sealed record PostingRequest(
    MovementKind Kind,
    IReadOnlyList<PostingLine> Lines,
    string? IdempotencyKey = null,
    string? Reason = null,
    Guid? PartyId = null,
    DocumentRef Document = default,
    string? Note = null,
    string? Fingerprint = null,
    PostingDocumentHeader? NewDocument = null,
    bool OverrideAllocation = false);

/// <summary>
/// A document step of a posting (ADR 0009, generalized in issue 12 / ADR 0010): it runs in the posting's own transaction
/// just before the movement, so the two commit or roll back together: an exception, a cancelled request, a refusal of the
/// engine or of the step itself leaves nothing behind. <see cref="WriteAsync"/> changes the context (its added rows are
/// saved after it) and runs again on every attempt; a failure it returns ends the posting with that failure.
/// <see cref="UniqueIndex"/> is the constraint a concurrent send of the same key breaks, answered like a key taken.
/// A replay of the key answers from the first movement and does not run the step again.
/// </summary>
internal sealed record PostingDocumentHeader(Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>> WriteAsync, string? UniqueIndex = null)
{
    /// <summary>
    /// A step that also records the id of the movement it stands with (T2-01: a discrepancy keeps the movement of its
    /// decision). The id is fixed before the step runs and is the movement's.
    /// </summary>
    public Func<InventoryDbContext, Guid, CancellationToken, Task<PostingFailure?>>? WithMovementAsync { get; init; }

    /// <summary>
    /// What the posting writes last, with the movement's id: after the movement, its order and every check that can refuse it.
    /// A document with a number of a series belongs here, so a refusal uses up no number (T2-04, B-10). It adds rows of its own;
    /// the one row it may wait for is the distribution list of its order (T2-09), the last of the lock order (<c>AllocationStore</c>).
    /// </summary>
    public Func<InventoryDbContext, Guid, CancellationToken, Task>? FinishAsync { get; init; }

    /// <summary>
    /// Allocation rows the step changes besides those of the movement: what an order's transfers have allocated at their senders
    /// (T2-08, K6). The posting locks them together with its own, before anything else.
    /// </summary>
    public IReadOnlyCollection<(Guid BranchId, Guid ProductId)> Elsewhere { get; init; } = [];

    /// <summary>A step given the id of the movement it stands with.</summary>
    public static PostingDocumentHeader ForMovement(
        Func<InventoryDbContext, Guid, CancellationToken, Task<PostingFailure?>> writeAsync, string? uniqueIndex = null) =>
        new((_, _) => Task.FromResult<PostingFailure?>(null), uniqueIndex) { WithMovementAsync = writeAsync };

    /// <summary>Runs the step for the movement about to be written.</summary>
    public Task<PostingFailure?> RunAsync(InventoryDbContext db, Guid movementId, CancellationToken cancellationToken) =>
        WithMovementAsync is { } withMovement ? withMovement(db, movementId, cancellationToken) : WriteAsync(db, cancellationToken);

    /// <summary>This step after another one, in the same transaction: a failure of the first ends the posting.</summary>
    public PostingDocumentHeader After(Func<InventoryDbContext, CancellationToken, Task<PostingFailure?>> first) =>
        ForMovement(async (db, movementId, cancellationToken) => await first(db, cancellationToken) ?? await RunAsync(db, movementId, cancellationToken), UniqueIndex) with { FinishAsync = FinishAsync, Elsewhere = Elsewhere };

    /// <summary>A step that only adds a document, numbered when nothing can refuse the posting any more (a slip, a reservation).</summary>
    public static PostingDocumentHeader Adding(Func<InventoryDbContext, Guid, CancellationToken, Task> addAsync, string? uniqueIndex = null) =>
        new((_, _) => Task.FromResult<PostingFailure?>(null), uniqueIndex) { FinishAsync = addAsync };
}

/// <summary>
/// One line: <see cref="Quantity"/> is in <see cref="UnitId"/> (the base unit when null). <see cref="From"/> is the
/// source (an empty dimension is chosen by the smart pick), <see cref="To"/> the target; which of them a kind takes is
/// <see cref="MovementRules"/>. <see cref="Batch"/> describes the batch of goods that come in; <see cref="Price"/> is the
/// purchase price of an entry or the sale price of a sale.
/// </summary>
internal sealed record PostingLine(
    Guid ProductId,
    decimal Quantity,
    Guid? UnitId = null,
    StockSource? From = null,
    StockTarget? To = null,
    NewBatch? Batch = null,
    LinePrice? Price = null);

/// <summary>
/// Where goods go out from. Empty dimensions are filled by the smart pick (location, condition, receipt date, bin).
/// <see cref="Document"/> is the document that holds the goods now; <see cref="BroughtBy"/> keeps to the batches one brought.
/// </summary>
internal sealed record StockSource(
    Guid? BranchId = null,
    Guid? BinId = null,
    Guid? BatchId = null,
    Guid? ConditionId = null,
    DocumentRef Document = default,
    DocumentRef BroughtBy = default);

/// <summary>Where goods go to: a bin, the condition (an entry's default when empty; a move keeps the source's) and the document of a document area.</summary>
internal sealed record StockTarget(Guid BinId, Guid? ConditionId = null, DocumentRef Document = default);

/// <summary>What the batch of incoming goods carries: the receipt date (today in Istanbul when empty), an optional lot, the supplier and the source document.</summary>
internal sealed record NewBatch(DateOnly? ReceiptDate = null, string? LotNo = null, Guid? SupplierId = null, DocumentRef SourceDocument = default);

/// <summary>
/// A unit price; the currency defaults to TRY. <see cref="Derived"/>: the program worked it out per base unit from a price
/// per another unit (a document's, at its delivery), so it has the decimals of <see cref="BasePrice"/> and not those of a typed one.
/// </summary>
internal sealed record LinePrice(decimal UnitPrice, string? Currency = null, decimal? Rate = null, bool Derived = false);

internal enum PostingFailureCode
{
    Invalid = 1,
    NotFound = 2,
    Forbidden = 3,
    InsufficientStock = 4,
    Conflict = 5,

    /// <summary>The goods are there but allocated to orders (T2-03, K10).</summary>
    Allocated = 6,
}

/// <summary>
/// Why nothing was posted. <see cref="LineIndex"/> is the request line (from 0), <see cref="Field"/> the field a screen
/// marks, <see cref="Available"/> the quantity there was when stock was short.
/// </summary>
internal sealed record PostingFailure(
    PostingFailureCode Code, string Message, int? LineIndex = null, string? Field = null, decimal? Available = null)
{
    /// <summary>The orders that hold the goods, when they are allocated.</summary>
    public IReadOnlyList<AllocatedOrder>? Orders { get; init; }

    public static PostingFailure Invalid(string field, string message, int? line = null) => new(PostingFailureCode.Invalid, message, line, field);

    public static PostingFailure NotFound(string field, string message, int? line = null) => new(PostingFailureCode.NotFound, message, line, field);

    /// <summary>The error field of a line: <c>lines[2].quantity</c>.</summary>
    public static string LineField(int line, string field) => $"lines[{line}].{field}";
}

/// <summary>A ledger line as written; <see cref="RequestLineIndex"/> is the request line it came from (one line may become several).</summary>
internal sealed record PostedLine(
    int LineNo,
    int RequestLineIndex,
    Guid ProductId,
    decimal Quantity,
    Guid? FromBinId,
    Guid? ToBinId,
    Guid BatchId,
    Guid? FromConditionId,
    Guid? ToConditionId);

internal sealed record PostedMovement(Guid MovementId, bool AlreadyPosted, IReadOnlyList<PostedLine> Lines);

/// <summary>Either the posted movement or why nothing was posted.</summary>
internal sealed record PostingOutcome(PostedMovement? Posted, PostingFailure? Failure)
{
    public bool Succeeded => Posted is not null;

    public static implicit operator PostingOutcome(PostedMovement posted) => new(posted, null);

    public static implicit operator PostingOutcome(PostingFailure failure) => new(null, failure);
}

/// <summary>Writes stock (ADR 0003): every change of a balance goes through here, in one transaction with its ledger lines.</summary>
internal interface IStockPosting
{
    Task<PostingOutcome> PostAsync(PostingRequest request, PostingActor actor, CancellationToken cancellationToken = default);

    /// <summary>
    /// Posts the reverse of a movement, line by line; a movement is reversed once, a reversal never. <paramref name="document"/>
    /// is the document step written in the same transaction (a goods receipt cancelled or a decision undone, T2-01 K9).
    /// </summary>
    Task<PostingOutcome> ReverseAsync(
        Guid movementId, string? reason, PostingActor actor, CancellationToken cancellationToken = default, PostingDocumentHeader? document = null);
}

/// <summary>
/// What happened, for the hooks run after a posting commits (17: live updates). <see cref="AllocationsChanged"/>: it also
/// changed what orders have allocated or their state (T2-03, K19).
/// </summary>
internal sealed record StockPostedEvent(
    Guid MovementId, IReadOnlyList<Guid> ProductIds, IReadOnlyList<Guid> BinIds, IReadOnlyList<Guid> BranchIds, MovementKind Kind,
    bool AllocationsChanged = false)
{
    /// <summary>Where the orders lie whose goods it changed through a transfer that fetches them (T2-08, K10); other locations than its own.</summary>
    public IReadOnlyList<Guid> OrderBranchIds { get; init; } = [];

    /// <summary>
    /// Where it changed what lies in Gelenler, which "Raflanacak" counts (T2-13); not said of a movement under a putaway list, whose
    /// own step tells the screens of putaway.
    /// </summary>
    public IReadOnlyList<Guid> IncomingBranchIds { get; init; } = [];
}

/// <summary>Runs after a posting commits; a failure is logged and the posting stays done.</summary>
internal interface IStockPostedHandler
{
    Task HandleAsync(StockPostedEvent posted, CancellationToken cancellationToken);
}
