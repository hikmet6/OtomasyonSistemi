using System.Data.Common;
using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Purchasing;

/// <summary>
/// Adds up the figures of the purchase suggestion (T2-12). Goods under a document are told by the balances alone; whether they
/// are a customer's follows from what his order still needs, by the rules of the order screens (<see cref="OrderRules"/>).
/// </summary>
internal sealed class PurchaseStock : IPurchaseStock
{
    /// <summary>The figures of one product while they are added up.</summary>
    private struct Figures
    {
        public decimal Shelf;
        public decimal Allocated;
        public decimal OnTheWay;
        public decimal Outgoing;
        public decimal PutBack;
        public decimal Waiting;

        public readonly bool Any => Shelf != 0 || Allocated != 0 || OnTheWay != 0 || Outgoing != 0 || PutBack != 0 || Waiting != 0;
    }

    /// <summary>What transfers bound to one order have of one product: on its way, in the sender's Gidecekler, and allocated on its shelves.</summary>
    private readonly record struct BoundGoods(decimal OnTheWay, decimal Outgoing, decimal Unpicked);

    public async Task<IReadOnlyList<ProductPurchaseStock>> ReadAsync(DbTransaction transaction, CancellationToken cancellationToken = default)
    {
        // A context of its own on the caller's connection: the scoped one has another connection and would read another moment.
        var options = new DbContextOptionsBuilder<InventoryDbContext>().UseSqlServer(transaction.Connection!).Options;
        await using var db = new InventoryDbContext(options);
        await db.Database.UseTransactionAsync(transaction, cancellationToken);

        var figures = new Dictionary<Guid, Figures>();
        await AddShelvesAsync(db, figures, cancellationToken);
        await AddTransfersAsync(db, figures, cancellationToken);
        await AddPutBackAsync(db, figures, cancellationToken);
        foreach (var waiting in await OrderWaiting.ReadAsync(db, db.CustomerOrders.AsNoTracking(), arrivedOnly: false, cancellationToken))
        {
            Of(figures, waiting.ProductId).Waiting += waiting.Waiting;
        }

        return [.. figures.Where(f => f.Value.Any).Select(f => new ProductPurchaseStock(
            f.Key, f.Value.Shelf, f.Value.Allocated, f.Value.OnTheWay, f.Value.Outgoing, f.Value.PutBack, f.Value.Waiting))];
    }

    private static ref Figures Of(Dictionary<Guid, Figures> figures, Guid productId) =>
        ref CollectionsMarshal.GetValueRefOrAddDefault(figures, productId, out _);

    /// <summary>Raf + Gelenler and what is allocated of it; at no location more than it holds, or it would eat up another's goods.</summary>
    private static async Task AddShelvesAsync(InventoryDbContext db, Dictionary<Guid, Figures> figures, CancellationToken cancellationToken)
    {
        var allocated = await db.ProductAllocations.AsNoTracking().Where(a => a.Quantity > 0)
            .ToDictionaryAsync(a => (a.ProductId, a.BranchId), a => a.Quantity, cancellationToken);
        var held = await db.StockQuants.AsNoTracking()
            .Where(q => q.Quantity > 0 && (q.BinKind == BinKind.Shelf || q.BinKind == BinKind.Incoming))
            .GroupBy(q => new { q.ProductId, q.BranchId })
            .Select(g => new { g.Key.ProductId, g.Key.BranchId, Quantity = g.Sum(q => q.Quantity) })
            .ToListAsync(cancellationToken);
        foreach (var row in held)
        {
            ref var product = ref Of(figures, row.ProductId);
            product.Shelf += row.Quantity;
            product.Allocated += Math.Min(row.Quantity, allocated.GetValueOrDefault((row.ProductId, row.BranchId)));
        }
    }

    /// <summary>
    /// The goods under transfers, in Gidecekler and Yoldaki. Those of a transfer for no order are the business's. Of what all
    /// transfers of one order bring, the order's own is what it still needs: first its allocations, which left the shelves' figure
    /// already, then what moves. The rest is the business's too: added on the way, or not wanted any more.
    /// </summary>
    private static async Task AddTransfersAsync(InventoryDbContext db, Dictionary<Guid, Figures> figures, CancellationToken cancellationToken)
    {
        // Named here: an expression cannot use the context's own names for the transfer and order tables.
        IQueryable<Transfer> transfers = db.Transfers.AsNoTracking();
        IQueryable<TransferLine> transferLines = db.TransferLines.AsNoTracking();
        IQueryable<CustomerOrderLine> orderLines = db.OrderLines.AsNoTracking();
        var moving = await (
            from q in db.StockQuants.AsNoTracking()
            where q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0 && (q.BinKind == BinKind.Outgoing || q.BinKind == BinKind.InTransit)
            join t in transfers on q.DocumentId equals t.Id into documents
            from t in documents.DefaultIfEmpty()
            group q.Quantity by new { t.OrderId, q.ProductId, OnTheWay = q.BinKind == BinKind.InTransit } into g
            select new { g.Key.OrderId, g.Key.ProductId, g.Key.OnTheWay, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);
        var unpicked = await (
            from l in transferLines
            join t in transfers on l.TransferId equals t.Id
            where l.AllocatedQuantity > 0 && t.OrderId != null
            group l.AllocatedQuantity by new { OrderId = t.OrderId!.Value, l.ProductId } into g
            select new { g.Key.OrderId, g.Key.ProductId, Quantity = g.Sum() })
            .ToListAsync(cancellationToken);

        var bound = new Dictionary<(Guid OrderId, Guid ProductId), BoundGoods>();
        foreach (var row in moving)
        {
            if (row.OrderId is { } orderId)
            {
                var goods = bound.GetValueOrDefault((orderId, row.ProductId));
                bound[(orderId, row.ProductId)] = row.OnTheWay ? goods with { OnTheWay = row.Quantity } : goods with { Outgoing = row.Quantity };
                continue;
            }

            ref var product = ref Of(figures, row.ProductId);
            product.OnTheWay += row.OnTheWay ? row.Quantity : 0m;
            product.Outgoing += row.OnTheWay ? 0m : row.Quantity;
        }

        foreach (var row in unpicked)
        {
            bound[(row.OrderId, row.ProductId)] = bound.GetValueOrDefault((row.OrderId, row.ProductId)) with { Unpicked = row.Quantity };
        }

        foreach (var orderIds in bound.Keys.Select(k => k.OrderId).Distinct().Chunk(1000))
        {
            var over = await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id))
                .ToDictionaryAsync(o => o.Id, o => o.CancelledAt != null || o.ClosedAt != null, cancellationToken);
            var lines = await orderLines.Where(l => orderIds.Contains(l.OrderId))
                .ToDictionaryAsync(l => (l.OrderId, l.ProductId), l => (l.Quantity, l.AllocatedQuantity), cancellationToken);
            var goods = await OrderGoods.ReadAsync(db, orderIds, cancellationToken);
            foreach (var ((orderId, productId), coming) in bound.Where(b => over.ContainsKey(b.Key.OrderId)))
            {
                var (wanted, onShelf) = lines.GetValueOrDefault((orderId, productId));
                var there = goods.GetValueOrDefault((orderId, productId));
                var need = OrderRules.Takeable(wanted, there.Delivered, there.Held, over[orderId]);
                var allocated = onShelf + coming.Unpicked;
                var needed = Math.Max(0m, need - allocated);
                // What left arrives first, so the order's part is taken from it first.
                var onTheWay = Math.Min(coming.OnTheWay, needed);
                ref var product = ref Of(figures, productId);
                // Allocated at a sender for an order that got the goods another way (ADR 0021): nobody needs them, so they are free.
                product.Allocated -= Math.Min(product.Allocated, Math.Max(0m, allocated - need));
                product.OnTheWay += coming.OnTheWay - onTheWay;
                product.Outgoing += coming.Outgoing - Math.Min(coming.Outgoing, needed - onTheWay);
            }
        }
    }

    /// <summary>What lies in the areas of orders and is not wanted any more (Rafa geri alınacak); a reservation wants all it holds.</summary>
    private static async Task AddPutBackAsync(InventoryDbContext db, Dictionary<Guid, Figures> figures, CancellationToken cancellationToken)
    {
        var holding = db.StockQuants
            .Where(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder) && q.Quantity > 0)
            .Select(q => q.DocumentId);
        var orders = await db.CustomerOrders.AsNoTracking().Where(o => o.Type == CustomerOrderType.Order && holding.Contains(o.Id)).ToListAsync(cancellationToken);
        foreach (var ((_, productId), goods) in await OrderPutBack.ReadAsync(db, orders, cancellationToken))
        {
            Of(figures, productId).PutBack += goods.PutBack;
        }
    }
}
