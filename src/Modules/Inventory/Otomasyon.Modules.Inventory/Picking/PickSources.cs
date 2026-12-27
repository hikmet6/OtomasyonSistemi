using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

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
    IReadOnlyDictionary<Guid, decimal> Takeable);

/// <summary>
/// The one place that tells the kinds of source documents apart (T2-04, K3): today customer orders under their two ledger
/// kinds; a transfer adds its case in each switch (issue 06).
/// </summary>
internal static class PickSources
{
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
            _ => throw Unknown(source.Kind),
        };

    /// <summary>The lists whose own code or whose source's code contains <paramref name="code"/>.</summary>
    public static IQueryable<PickList> WithCode(InventoryDbContext db, IQueryable<PickList> lists, string code)
    {
        IQueryable<CustomerOrder> orders = db.CustomerOrders;
        return lists.Where(l => l.Code.Contains(code)
            || ((l.SourceDocumentKind == DocumentKind.Reservation || l.SourceDocumentKind == DocumentKind.CustomerOrder)
                && orders.Any(o => o.Id == l.SourceDocumentId && o.Code.Contains(code))));
    }

    /// <summary>
    /// Closes the open list of an order in the transaction that cancels it (K19): it is the system's closing, so it names no
    /// user, and a picking that waits for the order finds both closed.
    /// </summary>
    public static Task CloseListsAsync(InventoryDbContext db, CustomerOrder order, DateTimeOffset now, CancellationToken cancellationToken) =>
        db.PickLists
            .Where(l => l.ClosedAt == null && l.SourceDocumentId == order.Id
                && (l.SourceDocumentKind == DocumentKind.Reservation || l.SourceDocumentKind == DocumentKind.CustomerOrder))
            .ExecuteUpdateAsync(
                set => set.SetProperty(l => l.ClosedAt, now).SetProperty(l => l.CloseKind, PickCloseKind.SourceDone)
                    .SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, (Guid?)null),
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
                    return OrderRules.Takeable(l.Quantity, there.Delivered, there.Held, !open);
                }));
        })];
    }

    private static NotSupportedException Unknown(DocumentKind kind) => new($"No pick list is opened for {kind}.");
}
