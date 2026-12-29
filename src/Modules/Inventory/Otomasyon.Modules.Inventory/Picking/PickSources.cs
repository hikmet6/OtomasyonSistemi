using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Picking;

/// <summary>
/// What a pick list needs to know of the document it picks for: whether it still takes goods, what it is called and for whom,
/// what a new list plans per product (<see cref="Allocated"/>) and what it still takes (<see cref="Takeable"/>).
/// </summary>
internal sealed record PickSource(
    DocumentRef Document,
    Guid BranchId,
    Guid? PartyId,
    string Code,
    bool IsOpen,
    DateOnly? DeliveryDate,
    OrderPriority Priority,
    IReadOnlyDictionary<Guid, decimal> Allocated,
    IReadOnlyDictionary<Guid, decimal> Takeable)
{
    /// <summary>Where the goods go, for a transfer; it has no customer.</summary>
    public Guid? TargetBranchId { get; init; }

    /// <summary>The order at that location the transfer fetches the goods for (T2-08), as urgent as it is.</summary>
    public TransferOrder? Order { get; init; }

    /// <summary>What is said when there is nothing to open a list for.</summary>
    public string NothingMessage { get; init; } = PickRules.NothingAllocatedMessage;
}

/// <summary>
/// The one place that tells the kinds of source documents apart (T2-04, K3): customer orders under their two ledger kinds,
/// and transfers (T2-06, K10).
/// </summary>
internal static class PickSources
{
    public const string TransferClosedMessage = "Bu transfer artık hazırlanmıyor; malı toplanmaz.";

    public const string TransferPickedMessage = "Bu transferin istediği malın hepsi Gidecekler'de; toplanacak mal yok.";

    /// <summary>A bound transfer picks what is set aside for it (T2-08); a count found none of it.</summary>
    public const string NothingLeftMessage = "Bu transfer için ayrılmış mal kalmadı; toplanacak bir şey yok. Depo transferi iptal edebilir ya da mağaza isteği geri çekebilir.";

    public const string NothingLeftPickedMessage = "Bu transfer için ayrılmış mal kalmadı; toplanacak bir şey yok. Gidecekler'deki malı gönderin ya da rafa geri alın.";

    public const string TransferOverMessage = "Transferin istediğinden fazlası toplanmaz.";

    public const string NotInTransferMessage = "Bu ürün bu transferde yok.";

    /// <summary>Why a list was closed whose picked goods went back to a shelf.</summary>
    public const string ReturnedReason = "Mal rafa geri alındı.";

    /// <summary>The documents as they stand now; one that does not exist is left out. A fixed number of queries per kind.</summary>
    public static async Task<Dictionary<DocumentRef, PickSource>> ReadAsync(
        InventoryDbContext db, IReadOnlyCollection<DocumentRef> documents, CancellationToken cancellationToken)
    {
        var sources = new Dictionary<DocumentRef, PickSource>();
        foreach (var kind in documents.Distinct().GroupBy(d => d.Kind))
        {
            var ids = kind.Select(d => d.Id).ToList();
            var found = kind.Key switch
            {
                DocumentKind.Reservation or DocumentKind.CustomerOrder => await OrdersAsync(db, ids, cancellationToken),
                DocumentKind.Transfer => await TransfersAsync(db, ids, cancellationToken),
                _ => throw Unknown(kind.Key),
            };
            foreach (var source in found)
            {
                sources[new DocumentRef(kind.Key, source.Document.Id)] = source;
            }
        }

        return sources;
    }

    /// <summary>
    /// Holds a picking against its source inside the posting, under the source's lock (K7): it is open, it wants the products
    /// and gets no more of them than it wants.
    /// </summary>
    public static Task<PostingFailure?> CheckAsync(
        InventoryDbContext db, DocumentRef source, IReadOnlyList<OrderTakeLine> lines, CancellationToken cancellationToken) => source.Kind switch
        {
            DocumentKind.Reservation or DocumentKind.CustomerOrder => OrderTake.CheckAsync(db, source.Id, lines, delivers: false, cancellationToken),
            DocumentKind.Transfer => CheckTransferAsync(db, source.Id, lines, cancellationToken),
            _ => throw Unknown(source.Kind),
        };

    /// <summary>The lists whose own code, whose source's code or the code of the order their transfer fetches for contains <paramref name="code"/>.</summary>
    public static IQueryable<PickList> WithCode(InventoryDbContext db, IQueryable<PickList> lists, string code)
    {
        IQueryable<CustomerOrder> orders = db.CustomerOrders;
        IQueryable<Transfer> transfers = db.Transfers;
        return lists.Where(l => l.Code.Contains(code)
            || ((l.SourceDocumentKind == DocumentKind.Reservation || l.SourceDocumentKind == DocumentKind.CustomerOrder)
                && orders.Any(o => o.Id == l.SourceDocumentId && o.Code.Contains(code)))
            || (l.SourceDocumentKind == DocumentKind.Transfer && transfers.Any(t => t.Id == l.SourceDocumentId
                && (t.Code.Contains(code) || orders.Any(o => o.Id == t.OrderId && o.Code.Contains(code))))));
    }

    /// <summary>The documents goods are picked for that are urgent (T2-08, K10): orders, and the transfers that fetch for one. Nobody waits for a cancelled order (T2-09).</summary>
    public static IQueryable<Guid> Urgent(InventoryDbContext db)
    {
        IQueryable<CustomerOrder> orders = db.CustomerOrders.Where(o => o.Priority == OrderPriority.Urgent && o.CancelledAt == null);
        IQueryable<Transfer> transfers = db.Transfers;
        return orders.Select(o => o.Id).Concat(from t in transfers join o in orders on t.OrderId equals o.Id select t.Id);
    }

    /// <summary>The lists of one document; an order's under either of its kinds.</summary>
    public static IQueryable<PickList> Of(IQueryable<PickList> lists, DocumentRef source)
    {
        var id = source.Id;
        return source.Kind switch
        {
            DocumentKind.Reservation or DocumentKind.CustomerOrder => lists.Where(l => l.SourceDocumentId == id
                && (l.SourceDocumentKind == DocumentKind.Reservation || l.SourceDocumentKind == DocumentKind.CustomerOrder)),
            DocumentKind.Transfer => lists.Where(l => l.SourceDocumentId == id && l.SourceDocumentKind == DocumentKind.Transfer),
            _ => throw Unknown(source.Kind),
        };
    }

    /// <summary>
    /// Closes the open list of a document in the transaction that cancels it (K19; T2-06, K13b): it is the system's closing, so
    /// it names no user, and a picking that waits for the document finds both closed.
    /// </summary>
    public static Task CloseListsAsync(InventoryDbContext db, DocumentRef source, DateTimeOffset now, CancellationToken cancellationToken) =>
        Of(db.PickLists, source)
            .Where(l => l.ClosedAt == null)
            .ExecuteUpdateAsync(
                set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.CloseKind, PickCloseKind.SourceDone)
                    .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
                cancellationToken);

    /// <summary>
    /// Closes the open list of a document in the transaction that takes its picked goods back to a shelf (T2-06): a line counts
    /// what it picked, so left open the list would never offer those goods again. It is "Listeyi kapat" of who took them back,
    /// which nothing opens again; what is still wanted gets a new list.
    /// </summary>
    public static Task CloseReturnedAsync(InventoryDbContext db, DocumentRef source, Guid? userId, DateTimeOffset now, CancellationToken cancellationToken) =>
        Of(db.PickLists, source)
            .Where(l => l.ClosedAt == null)
            .ExecuteUpdateAsync(
                set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.ClosedBy, userId)
                    .SetProperty(l => l.CloseKind, PickCloseKind.Manual).SetProperty(l => l.CloseReason, ReturnedReason)
                    .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, userId),
                cancellationToken);

    private static async Task<List<PickSource>> OrdersAsync(InventoryDbContext db, List<Guid> ids, CancellationToken cancellationToken)
    {
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => ids.Contains(o.Id)).ToListAsync(cancellationToken);
        var lines = (await db.OrderLines.AsNoTracking().Where(l => ids.Contains(l.OrderId)).ToListAsync(cancellationToken)).ToLookup(l => l.OrderId);
        var goods = await OrderGoods.ReadAsync(db, ids, cancellationToken);
        return [.. orders.Select(order =>
        {
            var open = order is { Type: CustomerOrderType.Order, ClosedAt: null, CancelledAt: null };
            return new PickSource(
                order.Document,
                order.BranchId,
                order.PartyId,
                order.Code,
                open,
                order.DeliveryDate,
                order.Priority,
                lines[order.Id].OrderBy(l => l.LineNo).Where(l => open && l.AllocatedQuantity > 0).ToDictionary(l => l.ProductId, l => l.AllocatedQuantity),
                lines[order.Id].ToDictionary(l => l.ProductId, l =>
                {
                    var there = goods.GetValueOrDefault((order.Id, l.ProductId));
                    return OrderRules.Takeable(l.Quantity, there.Delivered, there.Held, !open, there.Coming);
                }));
        })];
    }

    /// <summary>
    /// A transfer has nothing allocated: what a list plans and what it still takes is what was asked for less what lies in
    /// Gidecekler for it, while it is being prepared. Nothing has left it then. One that fetches goods for an order (T2-08) has:
    /// that is what is picked, as urgent as the order is.
    /// </summary>
    private static async Task<List<PickSource>> TransfersAsync(InventoryDbContext db, List<Guid> ids, CancellationToken cancellationToken)
    {
        var transfers = await db.Transfers.AsNoTracking().Where(t => ids.Contains(t.Id)).ToListAsync(cancellationToken);
        var lines = (await db.TransferLines.AsNoTracking().Where(l => ids.Contains(l.TransferId)).ToListAsync(cancellationToken)).ToLookup(l => l.TransferId);
        var outgoing = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && ids.Contains(q.DocumentId) && q.BinKind == BinKind.Outgoing && q.Quantity > 0)
            .GroupBy(q => new { q.DocumentId, q.ProductId })
            .Select(g => new { g.Key.DocumentId, g.Key.ProductId, Quantity = g.Sum(q => q.Quantity) })
            .ToDictionaryAsync(g => (g.DocumentId, g.ProductId), g => g.Quantity, cancellationToken);
        var orderIds = transfers.Select(t => t.OrderId).OfType<Guid>().Distinct().ToList();
        var orders = orderIds.Count == 0 ? [] : await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
            .Select(o => new { o.Id, o.DeliveryDate, Named = new TransferOrder(o.Id, o.Code, o.Priority, o.CancelledAt != null) { IsClosed = o.ClosedAt != null } })
            .ToDictionaryAsync(o => o.Id, cancellationToken);
        return [.. transfers.Select(transfer =>
        {
            var open = transfer.Status == TransferStatus.Preparing;
            var order = transfer.OrderId is { } orderId ? orders[orderId] : null;
            var left = lines[transfer.Id].OrderBy(l => l.LineNo)
                .Select(l => (l.ProductId, Quantity: !open ? 0m
                    : order is not null ? l.AllocatedQuantity
                    : TransferRules.Unpicked(l.Quantity, outgoing.GetValueOrDefault((transfer.Id, l.ProductId))))).ToList();
            return new PickSource(
                new DocumentRef(DocumentKind.Transfer, transfer.Id),
                transfer.SourceBranchId,
                PartyId: null,
                transfer.Code,
                open,
                order?.DeliveryDate,
                order?.Named.Priority ?? OrderPriority.Normal,
                left.Where(l => l.Quantity > 0).ToDictionary(l => l.ProductId, l => l.Quantity),
                left.ToDictionary(l => l.ProductId, l => l.Quantity))
            {
                TargetBranchId = transfer.TargetBranchId,
                Order = order is null ? null : order.Named with { AnyPicked = lines[transfer.Id].Any(l => outgoing.ContainsKey((transfer.Id, l.ProductId))) },
                NothingMessage = order is null || lines[transfer.Id].All(l => outgoing.GetValueOrDefault((transfer.Id, l.ProductId)) >= l.Quantity) ? TransferPickedMessage
                    : lines[transfer.Id].Any(l => outgoing.ContainsKey((transfer.Id, l.ProductId))) ? NothingLeftPickedMessage
                    : NothingLeftMessage,
            };
        })];
    }

    /// <summary>
    /// Holds a picking against a transfer (T2-06, K10), as <see cref="OrderTake.CheckAsync"/> does against an order: the
    /// transfer is locked while it is being prepared; what lies in Gidecekler for it already counts this movement. How much a
    /// bound transfer still takes is what it has allocated, and the engine holds the picking to that (T2-08, K3).
    /// </summary>
    private static async Task<PostingFailure?> CheckTransferAsync(
        InventoryDbContext db, Guid transferId, IReadOnlyList<OrderTakeLine> lines, CancellationToken cancellationToken)
    {
        if (!await TransferRules.LockPreparingAsync(db, transferId, cancellationToken))
        {
            return new PostingFailure(PostingFailureCode.Conflict, TransferClosedMessage);
        }

        var bound = await TransferRules.BoundToAsync(db, transferId, cancellationToken) is not null;
        var wanted = await db.TransferLines.AsNoTracking().Where(l => l.TransferId == transferId)
            .ToDictionaryAsync(l => l.ProductId, l => l.Quantity, cancellationToken);
        var outgoing = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == transferId && q.BinKind == BinKind.Outgoing && q.Quantity > 0)
            .GroupBy(q => q.ProductId)
            .Select(g => new { g.Key, Quantity = g.Sum(q => q.Quantity) })
            .ToDictionaryAsync(g => g.Key, g => g.Quantity, cancellationToken);
        var asked = lines.GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity));
        for (var i = 0; i < lines.Count; i++)
        {
            var productId = lines[i].ProductId;
            if (!wanted.TryGetValue(productId, out var quantity))
            {
                return PostingFailure.Invalid(PostingFailure.LineField(i, "productId"), NotInTransferMessage, i);
            }

            var over = outgoing.GetValueOrDefault(productId) - quantity;
            if (over > 0 && !bound)
            {
                return new PostingFailure(
                    PostingFailureCode.Conflict, TransferOverMessage, i, PostingFailure.LineField(i, "quantity"), Math.Max(0m, asked[productId] - over));
            }
        }

        return null;
    }

    private static NotSupportedException Unknown(DocumentKind kind) => new($"No pick list is opened for {kind}.");
}
