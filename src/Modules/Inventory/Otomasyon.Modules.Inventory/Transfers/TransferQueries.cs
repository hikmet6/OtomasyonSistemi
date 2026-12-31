using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// The conditions of transfers that wait for someone, as queries: the states of the list and Bekleyen İşler (T2-06) and the
/// notifications that are done when their transfer leaves such a state (T2-13) ask the same ones.
/// </summary>
internal static class TransferQueries
{
    /// <summary>The movements that took goods of a transfer over.</summary>
    public static IQueryable<StockMovement> Receipts(InventoryDbContext db) =>
        db.StockMovements.Where(m => m.DocumentKind == DocumentKind.Transfer && m.Kind == MovementKind.TransferReceipt);

    /// <summary>The vehicles that left after the goods were last taken over: the first one, and goods added to the transfer since (K18).</summary>
    public static IQueryable<StockMovement> Untouched(InventoryDbContext db)
    {
        var receipts = Receipts(db);
        return db.StockMovements.Where(m => m.DocumentKind == DocumentKind.Transfer && m.Kind == MovementKind.TransferDispatch
            && !receipts.Any(r => r.DocumentId == m.DocumentId && r.CreatedAt > m.CreatedAt));
    }

    /// <summary>What lies under transfers. The document kind and "Quantity > 0" stay literals: the filtered index matches constants only.</summary>
    public static IQueryable<StockQuant> Goods(InventoryDbContext db) => db.StockQuants.Where(q => q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0);

    /// <summary>
    /// The transfers of <paramref name="query"/> of which something that was asked for is not in Gidecekler yet. A bound one is picked as far as it has goods allocated
    /// (T2-08, K10): what was cut from it nobody can pick.
    /// </summary>
    public static IQueryable<Transfer> ToPick(InventoryDbContext db, IQueryable<Transfer> query)
    {
        IQueryable<TransferLine> lines = db.TransferLines;
        var goods = Goods(db);
        return query.Where(t => t.Status == TransferStatus.Preparing
            && lines.Any(l => l.TransferId == t.Id && (t.OrderId != null
                ? l.AllocatedQuantity > 0
                : l.Quantity > goods.Where(q => q.DocumentId == t.Id && q.ProductId == l.ProductId && q.BinKind == BinKind.Outgoing).Sum(q => q.Quantity))));
    }

    /// <summary>The transfers of <paramref name="query"/> with a vehicle on its way that nothing was taken over from yet.</summary>
    public static IQueryable<Transfer> Incoming(InventoryDbContext db, IQueryable<Transfer> query)
    {
        var untouched = Untouched(db);
        return query.Where(t => t.Status == TransferStatus.OnTheWay && untouched.Any(m => m.DocumentId == t.Id));
    }
}
