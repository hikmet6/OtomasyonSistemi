using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>What an operation on a distribution list answers: the list as it stands, or why nothing was written.</summary>
internal sealed record DistributionListOutcome(DistributionListDetail? List, OperationProblem? Problem, bool Created = false)
{
    public static implicit operator DistributionListOutcome(OperationProblem problem) => new(null, problem);

    public IResult ToHttp() => Problem is { } problem ? problem.ToHttp()
        : Created ? Results.Created($"/api/distribution-lists/{List!.Header.Id}", List)
        : Results.Ok(List);
}

/// <summary>
/// The distribution lists (Dağıtım listesi, T2-09, K7): numbered documents over orders of one location, made from Gidecekler,
/// printed, and read again to see what became of each order. A list writes no stock and no sale and holds no goods: a delivery is
/// the order's own, wherever it is made.
/// <para>
/// Making one takes the headers of its orders, in id order (step 6 of <see cref="AllocationStore"/>), and nothing of step 9 but
/// rows of its own, which nobody can wait for. A delivery and a cancellation hold the same header, so what lies ready is
/// read as they left it.
/// </para>
/// </summary>
internal sealed partial class DistributionListService(
    InventoryDbContext db,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    ICompanyDirectory company,
    IUserDirectory users,
    BinAccess access,
    ICurrentUser user,
    TimeProvider clock)
{
    public const string NotFoundMessage = "Dağıtım listesi bulunamadı.";

    public const string NoAccessMessage = "Bu lokasyonun dağıtım listelerini görme yetkiniz yok.";

    public const string NoOperateMessage = "Bu lokasyonda dağıtım listesi yapma ve kapatma yetkiniz yok.";

    public const string NoOrdersMessage = "En az bir sipariş seçin.";

    public const string TwiceMessage = "Bir sipariş listeye bir kez girer.";

    public const string OrderMissingMessage = "Seçilen siparişlerden biri bu lokasyonda yok; listeyi yenileyin.";

    public static readonly string TooManyMessage = $"Bir listeye en çok {DistributionListLimits.MaxOrders} sipariş girer.";

    public static string ReservationMessage(string code) => $"{code} bir ayırma; dağıtım listesine yalnız sipariş girer.";

    public static string CancelledMessage(string code) => $"{code} iptal edilmiş; dağıtım listesine girmez.";

    public static string PassiveMessage(string code) => $"{code} siparişinin carisi pasif; dağıtım listesine girmez.";

    public static string NothingReadyMessage(string code) => $"{code} için Gidecekler'de teslim edilecek mal yok.";

    public static string OnListMessage(string code, string listCode) => $"{code} zaten açık {listCode} listesinde; önce o listeyi kapatın.";

    /// <summary>Makes a list; the same form sent again gets the list it made, as it stands.</summary>
    public async Task<DistributionListOutcome> CreateAsync(CreateDistributionListRequest request, CancellationToken cancellationToken)
    {
        if (PickListService.CheckKey(request.IdempotencyKey) is { } wrongKey)
        {
            return wrongKey;
        }

        if (request.OrderIds is not { Count: > 0 } orderIds)
        {
            return OperationProblem.Invalid("orderIds", NoOrdersMessage);
        }

        if (orderIds.Count > DistributionListLimits.MaxOrders)
        {
            return OperationProblem.Invalid("orderIds", TooManyMessage);
        }

        if (orderIds.Distinct().Count() != orderIds.Count)
        {
            return OperationProblem.Invalid("orderIds", TwiceMessage);
        }

        if (!await access.CanOperateAsync(request.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        var companyId = await company.GetCompanyIdAsync(cancellationToken);
        var list = new DistributionList
        {
            Id = DistributionListRules.IdFor(companyId, request.IdempotencyKey!),
            CompanyId = companyId,
            BranchId = request.BranchId,
            CreatedBy = user.UserId,
        };
        list.RequestHash = OrderRequestHash.Compute("distribute", list.Id, [request.BranchId, .. orderIds]);
        if (await ReplayAsync(list, cancellationToken) is { } replay)
        {
            return replay;
        }

        // The customer of an order never changes, so whether it may be delivered to is asked for before the locks.
        var customers = await db.CustomerOrders.AsNoTracking().Where(o => orderIds.Contains(o.Id)).Select(o => o.PartyId).Distinct().ToListAsync(cancellationToken);
        var active = (await parties.FindManyAsync(customers, cancellationToken)).Values.Where(p => p.IsActive).Select(p => p.Id).ToHashSet();

        // The same form may win at any point below, and then its orders are on a list: its own is looked for before any refusal.
        var refused = await WriteAsync(ct => AddAsync(list, orderIds, active, ct), cancellationToken);
        // Once written, a caller who hangs up stops nothing: the live signal of the answer goes out.
        return refused is null ? new DistributionListOutcome(await ReadDetailAsync(list, CancellationToken.None), null, Created: true)
            : await ReplayAsync(list, cancellationToken) is { } winner ? winner
            : refused;
    }

    /// <summary>
    /// "Listeyi kapat": what was not delivered stays in Gidecekler, free for another list. A closed list is answered as it is. Takes
    /// the list row alone; a delivery that waits for it finds the list closed.
    /// </summary>
    public async Task<DistributionListOutcome> CloseAsync(Guid id, CancellationToken cancellationToken)
    {
        var (list, problem) = await VisibleAsync(id, cancellationToken);
        if (problem is not null)
        {
            return problem;
        }

        if (!await access.CanOperateAsync(list!.BranchId, cancellationToken))
        {
            return new OperationProblem(StatusCodes.Status403Forbidden, NoOperateMessage);
        }

        var refused = await WriteAsync(async ct =>
        {
            if (await DistributionListCloser.LockAsync(db, id, ct) is { ClosedAt: null } open)
            {
                var orders = await DistributionProgress.ReadAsync(db, [open], ct);
                await DistributionListCloser.CloseAsync(db, open, orders[id], user.UserId, clock, ct);
            }

            return null;
        }, cancellationToken);
        return refused is not null ? refused : await ReadAsync(id, CancellationToken.None);
    }

    private async Task<DistributionListOutcome?> ReplayAsync(DistributionList sent, CancellationToken cancellationToken)
    {
        var made = await db.DistributionLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == sent.Id, cancellationToken);
        return made is null ? null
            : made.RequestHash.AsSpan().SequenceEqual(sent.RequestHash) ? new DistributionListOutcome(await ReadDetailAsync(made, cancellationToken), null)
            : new OperationProblem(StatusCodes.Status409Conflict, StockPosting.KeyReusedMessage, "idempotencyKey");
    }

    /// <summary>
    /// Under the locks of its orders: each one is checked, what of it lies ready is written with it, and the number is drawn last, so
    /// a refusal uses up none.
    /// </summary>
    private async Task<OperationProblem?> AddAsync(DistributionList list, IReadOnlyList<Guid> orderIds, HashSet<Guid> active, CancellationToken cancellationToken)
    {
        var orders = new Dictionary<Guid, CustomerOrder>(orderIds.Count);
        foreach (var orderId in orderIds.Order())
        {
            if (await AllocationStore.LockOrderAsync(db, orderId, cancellationToken) is { } order && order.BranchId == list.BranchId)
            {
                orders.Add(orderId, order);
            }
        }

        var onLists = await OpenListsAsync(orderIds, cancellationToken);
        var goods = (await OrderPutBack.ReadAsync(db, orders.Values, cancellationToken)).ToLookup(g => g.Key.OrderId);
        var lines = new List<DistributionListLine>();
        foreach (var orderId in orderIds)
        {
            if (!orders.TryGetValue(orderId, out var order))
            {
                return Conflict(OrderMissingMessage);
            }

            // Goods in Ayrılanlar are not picked yet, so they do not go with this vehicle.
            List<DistributionListLine> ready = [.. goods[orderId]
                .Select(g => new DistributionListLine
                {
                    ListId = list.Id, OrderId = orderId, ProductId = g.Key.ProductId, Quantity = Math.Min(g.Value.InOutgoing, g.Value.Deliverable),
                })
                .Where(l => l.Quantity > 0)];
            var wrong = order.Type != CustomerOrderType.Order ? ReservationMessage(order.Code)
                : order.CancelledAt is not null ? CancelledMessage(order.Code)
                : !active.Contains(order.PartyId) ? PassiveMessage(order.Code)
                : onLists.TryGetValue(orderId, out var other) ? OnListMessage(order.Code, other.Code)
                : ready.Count == 0 ? NothingReadyMessage(order.Code)
                : null;
            if (wrong is not null)
            {
                return Conflict(wrong);
            }

            lines.AddRange(ready);
        }

        // Slips and lists take their time from the one clock of the server, and under the same locks. A clock that was set back
        // meanwhile must not make a slip of before one of this list, nor one of this list one of an earlier list.
        var slip = await db.DeliveryNotes.Where(n => n.OrderId != null && orderIds.Contains(n.OrderId.Value))
            .MaxAsync(n => (DateTimeOffset?)n.CreatedAt, cancellationToken);
        IQueryable<DistributionListOrder> earlier = db.DistributionListOrders.Where(o => orderIds.Contains(o.OrderId));
        var closing = await db.DistributionLists.Where(l => earlier.Any(o => o.ListId == l.Id)).MaxAsync(l => l.ClosedAt, cancellationToken);
        list.CreatedAt = new[] { slip, closing, clock.GetUtcNow() }.Max()!.Value;
        if (list.Code.Length == 0)
        {
            list.Code = await db.NextDistributionListCodeAsync(cancellationToken);
        }

        db.DistributionLists.Add(list);
        db.DistributionListOrders.AddRange(orderIds.Select((orderId, i) => new DistributionListOrder { ListId = list.Id, OrderId = orderId, Position = i + 1 }));
        db.DistributionListLines.AddRange(lines);
        await db.SaveChangesAsync(cancellationToken);
        return null;
    }

    private Task<Dictionary<Guid, DistributionList>> OpenListsAsync(IReadOnlyCollection<Guid> orderIds, CancellationToken cancellationToken) =>
        DistributionListReader.OpenListsAsync(db, orderIds, cancellationToken);

    /// <summary>One transaction; a deadlock or an order that got on a list meanwhile starts it over, with the posting engine's limit.</summary>
    private async Task<OperationProblem?> WriteAsync(Func<CancellationToken, Task<OperationProblem?>> write, CancellationToken cancellationToken)
    {
        for (var attempt = 1; attempt <= StockPosting.MaxAttempts; attempt++)
        {
            db.ChangeTracker.Clear();
            await using (var transaction = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.ReadCommitted, cancellationToken))
            {
                try
                {
                    if (await write(cancellationToken) is { } refused)
                    {
                        db.ChangeTracker.Clear();
                        return refused;
                    }

                    await transaction.CommitAsync(cancellationToken);
                    db.ChangeTracker.Clear();
                    return null;
                }
                catch (DbUpdateException exception) when (ApiProblems.IsUniqueViolation(exception, DistributionListModel.PrimaryKey))
                {
                    // The same form, sent twice at once: the other one won.
                    db.ChangeTracker.Clear();
                    return Conflict(StockPosting.BusyMessage);
                }
                catch (Exception exception) when (StockPosting.IsDeadlock(exception)
                    || (exception is DbUpdateException met && ApiProblems.IsUniqueViolation(met, DistributionListModel.OpenOrderIndex)))
                {
                    // The locks of the orders keep the index of open lists from being met; it is there for whoever writes these tables
                    // without them. Started over, the form sees the other list and names it.
                }
            }

            db.ChangeTracker.Clear();
            await Task.Delay(TimeSpan.FromMilliseconds(Random.Shared.Next(5, 25) * attempt), cancellationToken);
        }

        return Conflict(StockPosting.BusyMessage);
    }

    private static OperationProblem Conflict(string message) => new(StatusCodes.Status409Conflict, message);
}
