using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Transfers;

/// <summary>
/// The transfers that wait for someone (Bekleyen İşler, T2-06 step 12). Each kind of work is a state of the list too, so a
/// count and the list it opens are always the same transfers.
/// </summary>
internal sealed partial class TransferService
{
    private const string ToPickState = "topick";

    private const string AwaitingVehicleState = "awaitingvehicle";

    private const string IncomingState = "incoming";

    private const string DifferenceState = "difference";

    /// <summary>What waits at the locations the caller works at, or at one of them; nothing where the caller only looks.</summary>
    public async Task<(TransferSummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var (places, problem) = await PlacesAsync(branchId, cancellationToken);
        if (problem is not null)
        {
            return (null, problem);
        }

        var working = Working(places!);
        if (working.Count == 0)
        {
            return (new TransferSummary(0, 0, 0, 0), null);
        }

        Task<int> CountAsync(string state) => InState(db.Transfers.AsNoTracking(), state, working).CountAsync(cancellationToken);
        Task<List<Guid>> IdsAsync(string state) => InState(db.Transfers.AsNoTracking(), state, working).Select(t => t.Id).ToListAsync(cancellationToken);
        var (toPick, awaiting) = (await IdsAsync(ToPickState), await IdsAsync(AwaitingVehicleState));
        return (new TransferSummary(
            toPick.Count, awaiting.Count, await CountAsync(IncomingState), await CountAsync(DifferenceState), await RepeatedAsync(toPick, awaiting)), null);
    }

    /// <summary>The half-picked transfers, one job in two rows, when the caller sees both rows (T2-13, R9).</summary>
    private async Task<int> RepeatedAsync(List<Guid> toPick, List<Guid> awaiting)
    {
        var both = toPick.Intersect(awaiting).Count();
        return both > 0 && await PendingRows.TransfersToPick.IsShownAsync(operations) && await PendingRows.TransfersAwaitingVehicle.IsShownAsync(operations) ? both : 0;
    }

    /// <summary>The locations the caller may see, or the one asked for; 403 when that is not among them.</summary>
    private async Task<(IReadOnlyList<UserBranchAccessEntry>? Places, OperationProblem? Problem)> PlacesAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var places = await access.ListAsync(cancellationToken);
        if (branchId is not { } only)
        {
            return (places, null);
        }

        places = [.. places.Where(p => p.BranchId == only)];
        return places.Count > 0 ? (places, null) : (null, new OperationProblem(StatusCodes.Status403Forbidden, NoAccessMessage));
    }

    private static List<Guid> Working(IReadOnlyList<UserBranchAccessEntry> places) =>
        PendingRows.TransfersToPick.Counted(places);

    private static IQueryable<StockMovement> Receipts(InventoryDbContext db) =>
        db.StockMovements.Where(m => m.DocumentKind == DocumentKind.Transfer && m.Kind == MovementKind.TransferReceipt);

    /// <summary>The vehicles that left after the goods were last taken over: the first one, and goods added to the transfer since (K18).</summary>
    internal static IQueryable<StockMovement> Untouched(InventoryDbContext db)
    {
        var receipts = Receipts(db);
        return db.StockMovements.Where(m => m.DocumentKind == DocumentKind.Transfer && m.Kind == MovementKind.TransferDispatch
            && !receipts.Any(r => r.DocumentId == m.DocumentId && r.CreatedAt > m.CreatedAt));
    }

    // The document kind and "Quantity > 0" stay literals: the filtered index matches constants only.
    private static IQueryable<StockQuant> Goods(InventoryDbContext db) => db.StockQuants.Where(q => q.DocumentKind == DocumentKind.Transfer && q.Quantity > 0);

    /// <summary>
    /// The transfers with goods that did not come with the rest: more of a product is on the way than left since the last receipt.
    /// The one rule for the work that waits (<see cref="DifferenceState"/>) and for what a transfer says of itself
    /// (<see cref="TransferItem.HasMissing"/>).
    /// </summary>
    private IQueryable<Transfer> WithMissing()
    {
        var (receipts, untouched, goods) = (Receipts(db), Untouched(db), Goods(db));
        return db.Transfers.Where(t => t.Status == TransferStatus.OnTheWay && receipts.Any(r => r.DocumentId == t.Id)
            && goods.Any(q => q.DocumentId == t.Id && q.BinKind == BinKind.InTransit
                && goods.Where(o => o.DocumentId == t.Id && o.BinKind == BinKind.InTransit && o.ProductId == q.ProductId).Sum(o => o.Quantity)
                    > untouched.Where(m => m.DocumentId == t.Id).SelectMany(m => m.Lines).Where(l => l.ProductId == q.ProductId).Sum(l => l.Quantity)));
    }

    /// <summary>
    /// Those of which something that was asked for is not in Gidecekler yet. A bound one is picked as far as it has goods allocated
    /// (T2-08, K10): what was cut from it nobody can pick.
    /// </summary>
    internal static IQueryable<Transfer> ToPick(InventoryDbContext db, IQueryable<Transfer> query)
    {
        IQueryable<TransferLine> lines = db.TransferLines;
        var goods = Goods(db);
        return query.Where(t => t.Status == TransferStatus.Preparing
            && lines.Any(l => l.TransferId == t.Id && (t.OrderId != null
                ? l.AllocatedQuantity > 0
                : l.Quantity > goods.Where(q => q.DocumentId == t.Id && q.ProductId == l.ProductId && q.BinKind == BinKind.Outgoing).Sum(q => q.Quantity))));
    }

    /// <summary>Those with a vehicle on its way that nothing was taken over from yet.</summary>
    internal static IQueryable<Transfer> Incoming(InventoryDbContext db, IQueryable<Transfer> query)
    {
        var untouched = Untouched(db);
        return query.Where(t => t.Status == TransferStatus.OnTheWay && untouched.Any(m => m.DocumentId == t.Id));
    }

    /// <summary>
    /// The transfers of a state. The kinds of work are the end's that does it: to pick, to send and to decide on at the sender,
    /// to take over at the receiver, and only where the caller works (<paramref name="working"/>): a transfer's other end is
    /// often a location one only looks at.
    /// </summary>
    private IQueryable<Transfer> InState(IQueryable<Transfer> query, string state, List<Guid> working)
    {
        // Named here: an expression cannot use the context's own names for the transfer tables.
        IQueryable<TransferSurplus> surpluses = db.TransferSurpluses;
        IQueryable<CustomerOrder> cancelled = db.CustomerOrders.Where(o => o.CancelledAt != null);
        var (goods, missing) = (Goods(db), WithMissing());
        return state switch
        {
            "open" => query.Where(t => t.Status == TransferStatus.Preparing || t.Status == TransferStatus.OnTheWay),
            "preparing" => query.Where(t => t.Status == TransferStatus.Preparing),
            "ontheway" => query.Where(t => t.Status == TransferStatus.OnTheWay),
            "closed" => query.Where(t => t.Status == TransferStatus.Received || t.Status == TransferStatus.Cancelled),

            // Something of it is still to be picked, or something is in Gidecekler: a half-picked transfer is both.
            ToPickState => ToPick(db, query.Where(t => working.Contains(t.SourceBranchId))),
            // What was picked for a cancelled order goes back to a shelf (T2-09, K4): "Araç çıktı" refuses it.
            AwaitingVehicleState => query.Where(t => t.Status == TransferStatus.Preparing && working.Contains(t.SourceBranchId)
                && !cancelled.Any(o => o.Id == t.OrderId)
                && goods.Any(q => q.DocumentId == t.Id && q.BinKind == BinKind.Outgoing)),

            IncomingState => Incoming(db, query.Where(t => working.Contains(t.TargetBranchId))),

            // Goods that did not come with the rest, or a report of surplus goods nobody answered.
            DifferenceState => query.Where(t => working.Contains(t.SourceBranchId)
                && (surpluses.Any(s => s.TransferId == t.Id && s.State == TransferSurplusState.Open) || missing.Any(m => m.Id == t.Id))),
            _ => query,
        };
    }
}
