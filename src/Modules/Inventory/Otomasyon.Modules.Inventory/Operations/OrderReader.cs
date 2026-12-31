using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.PutBacks;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.Modules.Inventory.Operations;

/// <summary>
/// What the screens, the exports and the answers of <see cref="CustomerOrderService"/> show of the orders and reservations. Reading
/// writes one thing: the open or closed state of a reservation is put right against the balance first (ADR 0009). It shares the
/// scope's context with the service, so it reads what that has written.
/// </summary>
internal sealed partial class OrderReader(
    InventoryDbContext db,
    StockOperations operations,
    IProductCatalog catalog,
    IPartyDirectory parties,
    IBranchDirectory branches,
    BinAccess access,
    IUserDirectory users,
    DeliveryNoteService notes,
    PickListService pickLists,
    IOptionsMonitor<CountLockOptions> countLock,
    TimeProvider clock)
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    public const string NoAccessMessage = "Bu lokasyonun siparişlerine erişiminiz yok.";

    private static readonly string[] States = ["open", "expired", "overdue", "arrived", "topick", "closed", "all"];

    /// <summary>
    /// A page of the orders and reservations at the locations the caller may see: open ones by default, the ones past their
    /// day first, then the urgent, then by day and code. <paramref name="state"/> "overdue" lists the open orders past
    /// their delivery date, "arrived" those that wait for goods which are there (K17), "topick" those with goods allocated to pick (T2-04, K23). A constant number of queries whatever
    /// the page holds.
    /// </summary>
    public async Task<(OrderList? Value, OperationProblem? Problem)> ListAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, int? skip, int? take, CancellationToken cancellationToken, CustomerOrderType? type = null)
    {
        if (FormRules.CheckPage(skip, take, MaxTake) is { } wrongPage)
        {
            return (null, wrongPage);
        }

        var (scope, wanted, problem) = await FilteredAsync(branchId, partyId, state, q, type, cancellationToken);
        if (scope is null)
        {
            return (null, problem);
        }

        var today = IstanbulDate.Today(clock);
        var query = scope;

        // Open rows are closed when empty across the whole filter, so the Açık list and its count are right; a closed row
        // whose goods came back (a reversal, issue 15) opens again when it is read: on its page here or in its detail.
        // An export repairs before its snapshot (RepairFilteredAsync); a write in it would hold the rows until the file is done.
        var repairs = db.Database.CurrentTransaction is null;
        if (repairs)
        {
            await CloseEmptyAsync(query, cancellationToken);
        }

        var arrived = wanted == "arrived"
            ? (await OrderWaiting.ReadAsync(db, query, arrivedOnly: true, cancellationToken)).Select(w => w.OrderId).Distinct().ToList()
            : [];
        var standing = await OrderStanding.ReadAsync(db, query, today, cancellationToken);
        query = wanted switch
        {
            "open" => query.Where(r => r.ClosedAt == null),
            "expired" => query.Where(r => r.ClosedAt == null && r.ExpiresAt < today),
            "overdue" => query.Where(r => standing.Overdue.Contains(r.Id)),
            "arrived" => query.Where(r => arrived.Contains(r.Id)),
            "topick" => ToPick(query.Where(r => r.ClosedAt == null)),
            "closed" => query.Where(r => r.ClosedAt != null),
            _ => query,
        };

        var total = await query.CountAsync(cancellationToken);
        // Nobody waits for an order that is only open until its goods are back on a shelf (T2-09).
        var page = await query
            .OrderBy(r => (r.ClosedAt == null && r.ExpiresAt < today) || standing.Overdue.Contains(r.Id) ? 0 : 1)
            .ThenBy(r => r.ClosedAt == null && r.CancelledAt == null && r.Priority == OrderPriority.Urgent && !standing.Finished.Contains(r.Id) ? 0 : 1)
            .ThenBy(r => r.ExpiresAt ?? r.DeliveryDate ?? DateOnly.MaxValue)
            .ThenBy(r => r.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var ids = page.Select(r => r.Id).ToList();
        if (repairs && ids.Count > 0 && await RepairAsync(db.CustomerOrders.Where(r => ids.Contains(r.Id)), cancellationToken) > 0)
        {
            var repaired = await db.CustomerOrders.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
            page = [.. ids.Select(id => repaired[id])];
        }

        var items = await HeadersAsync(page, today, standing, cancellationToken);
        return (new OrderList(total, items), null);
    }

    /// <summary>Puts the states of the filtered documents right, both ways, for an export that reads them in a snapshot afterwards.</summary>
    internal async Task<OperationProblem?> RepairFilteredAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, CustomerOrderType? type, CancellationToken cancellationToken)
    {
        var (query, _, problem) = await FilteredAsync(branchId, partyId, state, q, type, cancellationToken);
        if (query is not null && db.Database.CurrentTransaction is null)
        {
            await RepairAsync(query, cancellationToken);
        }

        return problem;
    }

    /// <summary>The checked filter of the list without its state, and the state asked for.</summary>
    private async Task<(IQueryable<CustomerOrder>? Query, string State, OperationProblem? Problem)> FilteredAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, CustomerOrderType? type, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, wanted, OperationProblem.Invalid("state", "Durum open, expired, overdue, arrived, topick, closed ya da all olmalı."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, wanted, new OperationProblem(403, NoAccessMessage));
        }

        var query = db.CustomerOrders.AsNoTracking().Where(r => visible.Contains(r.BranchId));
        if (branchId is { } branch)
        {
            query = query.Where(r => r.BranchId == branch);
        }

        if (partyId is { } party)
        {
            query = query.Where(r => r.PartyId == party);
        }

        if (type is { } kind)
        {
            query = query.Where(r => r.Type == kind);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(r => r.Code.Contains(code));
        }

        return (query, wanted, null);
    }

    /// <summary>A reservation with its products, read from the ledger; 403 at a location the caller may not see.</summary>
    public async Task<(OrderDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var reservation = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return (null, new OperationProblem(404, OrderRules.NotFoundMessage));
        }

        if (!await access.CanViewAsync(reservation.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(403, NoAccessMessage));
        }

        return (await ReadDetailAsync((await RepairedAsync(id, cancellationToken))!, cancellationToken), null);
    }

    /// <summary>The counts of Bekleyen İşler (K17) at the locations the caller may see: open documents, and those of them that need someone.</summary>
    public async Task<(OrderSummary? Value, OperationProblem? Problem)> SummaryAsync(Guid? branchId, CancellationToken cancellationToken)
    {
        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(403, NoAccessMessage));
        }

        var today = IstanbulDate.Today(clock);
        var open = db.CustomerOrders.AsNoTracking().Where(r => r.ClosedAt == null && visible.Contains(r.BranchId));
        if (branchId is { } branch)
        {
            open = open.Where(r => r.BranchId == branch);
        }

        // Bekleyen İşler (16) reads these counts: an open row whose goods are all gone is closed first, so it never counts
        // as open. Cheap: open rows only, over the document index (review 11 fix round, R8).
        await CloseEmptyAsync(open, cancellationToken);
        var counts = await open
            .GroupBy(r => 1)
            .Select(g => new
            {
                Open = g.Count(),
                Expired = g.Count(r => r.Type == CustomerOrderType.Reservation && r.ExpiresAt < today),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (counts is null)
        {
            return (new OrderSummary(0, 0), null);
        }

        var arrived = (await OrderWaiting.ReadAsync(db, open, arrivedOnly: true, cancellationToken)).Select(w => w.OrderId).ToHashSet();
        var overdue = (await OrderStanding.ReadAsync(db, open, today, cancellationToken)).Overdue;
        var toPick = (await ToPick(open).Select(o => o.Id).ToListAsync(cancellationToken)).ToHashSet();
        var awaiting = await AwaitingDeliveryAsync(db, open, cancellationToken);

        // Only orders are overdue, arrived or to be picked, so an expired reservation can repeat in the last row alone (no operation
        // brings its goods there today).
        var expired = awaiting.Where(o => o.Type == CustomerOrderType.Reservation && o.ExpiresAt < today).Select(o => o.Id).ToHashSet();
        return (new OrderSummary(counts.Open, counts.Expired, overdue.Count, arrived.Count, toPick.Count, awaiting.Count,
            await RepeatedAsync(expired, overdue, arrived, toPick, awaiting.Select(o => o.Id).ToHashSet())), null);
    }

    /// <summary>
    /// How often the documents repeat over the rows the caller sees (T2-13, R9). Picking and delivering are one job of getting the
    /// document out; being late is the same job, or the allocation of goods that came. Allocating and picking are two.
    /// </summary>
    private async Task<int> RepeatedAsync(
        IReadOnlySet<Guid> expired, IReadOnlySet<Guid> overdue, IReadOnlySet<Guid> arrived, IReadOnlySet<Guid> toPick, IReadOnlySet<Guid> awaiting)
    {
        async Task<IReadOnlySet<Guid>> ShownAsync(PendingRowRule row, IReadOnlySet<Guid> ids) =>
            ids.Count > 0 && await row.IsShownAsync(operations) ? ids : new HashSet<Guid>();
        var picking = await ShownAsync(PendingRows.ToPick, toPick);
        var delivering = await ShownAsync(PendingRows.AwaitingDelivery, awaiting);
        var worked = (await ShownAsync(PendingRows.ArrivedOrders, arrived)).Union(picking).Union(delivering).ToHashSet();
        return delivering.Count(picking.Contains)
            + (await ShownAsync(PendingRows.OverdueOrders, overdue)).Count(worked.Contains)
            + (await ShownAsync(PendingRows.ExpiredReservations, expired)).Count(worked.Contains);
    }

    /// <summary>
    /// The documents of <paramref name="open"/> that have goods in Gidecekler that the customer still gets (T2-09, K4); those
    /// of a cancelled or lowered order wait for a shelf.
    /// </summary>
    internal static async Task<List<CustomerOrder>> AwaitingDeliveryAsync(InventoryDbContext db, IQueryable<CustomerOrder> open, CancellationToken cancellationToken)
    {
        var waiting = await WithGoodsWaiting(db, open.Where(o => o.CancelledAt == null), includeReserved: false).ToListAsync(cancellationToken);
        var deliverable = (await OrderPutBack.ReadAsync(db, waiting, cancellationToken))
            .Where(g => g.Value is { InOutgoing: > 0, Deliverable: > 0 }).Select(g => g.Key.OrderId).ToHashSet();
        return [.. waiting.Where(o => deliverable.Contains(o.Id))];
    }

    /// <summary>The orders of <paramref name="open"/> with something allocated: goods to be picked (T2-04, K23).</summary>
    private IQueryable<CustomerOrder> ToPick(IQueryable<CustomerOrder> open)
    {
        // Named here: an expression cannot use the context's own names for the order tables.
        IQueryable<CustomerOrderLine> lines = db.OrderLines;
        return open.Where(o => o.Type == CustomerOrderType.Order && lines.Any(l => l.OrderId == o.Id && l.AllocatedQuantity > 0));
    }

    /// <summary>The detail of a document whose state was repaired, read from the ledger, the balances and its own tables.</summary>
    internal async Task<OrderDetail> ReadDetailAsync(CustomerOrder order, CancellationToken cancellationToken)
    {
        var today = IstanbulDate.Today(clock);
        var standing = await OrderStanding.ReadAsync(db, db.CustomerOrders.AsNoTracking().Where(o => o.Id == order.Id), today, cancellationToken);
        var header = (await HeadersAsync([order], today, standing, cancellationToken))[0];
        var goods = await OrderGoods.ReadAsync(db, order.Id, cancellationToken);
        var rows = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        var events = await db.OrderEvents.AsNoTracking().Where(e => e.OrderId == order.Id)
            .OrderByDescending(e => e.CreatedAt).ThenByDescending(e => e.Id).ToListAsync(cancellationToken);
        // What was taken last is named first, so the first row of a product tells where a return that names no shelf goes.
        var held = await HeldShelves.OfDocumentAsync(db, catalog, order.Id, order.BranchId, countLock.CurrentValue.BlocksEntry, cancellationToken);
        var shelves = held.GroupBy(h => h.ProductId).ToDictionary(g => g.Key, g => g.First());

        // A product taken off an order before anything of it moved is no longer on it; the history still names it.
        var isOrder = order.Type == CustomerOrderType.Order;
        var productIds = goods.Keys.Union(rows.Values.Where(r => !isOrder || r.Quantity > 0).Select(r => r.ProductId)).ToList();
        var stock = isOrder ? await AllocationStore.StockAsync(db, order.BranchId, productIds, cancellationToken) : [];
        var allocated = isOrder ? await AllocationStore.ReadAsync(db, order.BranchId, productIds, cancellationToken) : [];

        var products = await catalog.FindManyAsync([.. productIds.Union(events.Select(e => e.ProductId).OfType<Guid>())], cancellationToken);
        var pricesVisible = await operations.MayAsync(InventoryPermissions.PriceView);
        var priceUnits = pricesVisible ? rows.Values.Where(r => r.EnteredUnitId is not null).ToList() : [];
        var factors = priceUnits.Count == 0
            ? new Dictionary<Guid, IReadOnlyDictionary<Guid, decimal>>()
            : await catalog.GetUnitFactorsAsync([.. priceUnits.Select(r => r.ProductId)], cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync(
            [.. products.Values.Select(p => p.BaseUnitId).Concat(priceUnits.Select(r => r.EnteredUnitId!.Value)).Distinct()], cancellationToken);

        var lines = productIds
            .Where(products.ContainsKey)
            .Select(productId =>
            {
                var product = products[productId];
                var there = goods.GetValueOrDefault(productId);
                var row = rows.GetValueOrDefault(productId);
                var suggested = shelves.GetValueOrDefault(productId);
                var baseUnit = unitNames.GetValueOrDefault(product.BaseUnitId) ?? string.Empty;
                var line = new OrderLine(
                    productId,
                    product.InternalCode,
                    product.Designation,
                    product.BaseUnitId,
                    baseUnit,
                    there.Reserved,
                    there.Delivered,
                    there.Returned,
                    there.Held,
                    suggested?.SuggestedBinId,
                    suggested?.SuggestedBinCode)
                {
                    InOutgoing = there.InOutgoing,
                };
                if (isOrder)
                {
                    line = line with
                    {
                        Quantity = row?.Quantity ?? 0m,
                        Allocated = row?.AllocatedQuantity ?? 0m,
                        PutBack = OrderRules.PutBack(row?.Quantity, there.Delivered, there.Held, order.CancelledAt is not null),
                        Coming = there.Coming,
                        Waiting = order.CancelledAt is null ? OrderRules.Waiting(row?.Quantity, there.Delivered, there.Held, row?.AllocatedQuantity ?? 0m, there.Coming) : 0m,
                        Free = OrderRules.Free(stock[productId], allocated[productId]),
                    };
                }

                return pricesVisible
                    ? line with
                    {
                        UnitPrice = row?.UnitPrice,
                        Currency = row?.UnitPrice is null ? null : row.Currency,
                        Rate = row?.UnitPrice is null ? null : row.Rate,
                        PriceUnitId = row?.EnteredUnitId,
                        PriceUnitName = row?.EnteredUnitId is { } unitId ? unitNames.GetValueOrDefault(unitId) : baseUnit,
                        PriceUnitFactor = row?.EnteredUnitId is { } unit && factors.GetValueOrDefault(productId) is { } units ? units.GetValueOrDefault(unit, 1m) : 1m,
                    }
                    : line;
            })
            .OrderBy(l => l.InternalCode, StringComparer.Ordinal)
            .ToList();

        var names = await users.FindManyAsync([.. events.Select(e => e.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        return new OrderDetail(header, lines)
        {
            History = [.. events.Select(e =>
            {
                var product = e.ProductId is { } productId ? products.GetValueOrDefault(productId) : null;
                return new OrderHistoryEntry(
                    e.Kind, e.CreatedAt, e.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null,
                    e.ProductId, product?.InternalCode, product?.Designation, e.PreviousQuantity, e.Quantity, e.MovementId,
                    IsPriceNote(e) && !pricesVisible ? null : e.Note);
            })],
            DeliveryNotes = await notes.OfOrderAsync(order.Id, cancellationToken),
            OpenPickList = isOrder ? await pickLists.OpenForScreenAsync(order.Document, cancellationToken) : null,
            Fetches = isOrder ? await FetchesAsync(order.Id, cancellationToken) : [],
            Held = held,
        };
    }

    /// <summary>An entry about a price is a header change that names a product; its note is only for who may see prices.</summary>
    private static bool IsPriceNote(CustomerOrderEvent entry) => entry is { Kind: OrderEventKind.HeaderChanged, ProductId: not null };

    /// <summary>The transfers bound to the order, the newest first, with what each is still to bring.</summary>
    private async Task<List<OrderFetch>> FetchesAsync(Guid orderId, CancellationToken cancellationToken)
    {
        var transfers = await db.Transfers.AsNoTracking().Where(t => t.OrderId == orderId)
            .OrderByDescending(t => t.CreatedAt).ThenByDescending(t => t.Code).ToListAsync(cancellationToken);
        if (transfers.Count == 0)
        {
            return [];
        }

        var ids = transfers.Select(t => t.Id).ToList();
        var lines = (await db.TransferLines.AsNoTracking().Where(l => ids.Contains(l.TransferId)).OrderBy(l => l.LineNo).ToListAsync(cancellationToken))
            .ToLookup(l => l.TransferId);
        var coming = (await OrderGoods.ComingAsync(db, [orderId], cancellationToken)).ToLookup(c => (c.TransferId, c.ProductId), c => c.Quantity);
        var picked = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && ids.Contains(q.DocumentId) && q.Quantity > 0 && q.BinKind == BinKind.Outgoing)
            .Select(q => q.DocumentId).ToHashSetAsync(cancellationToken);
        var arrived = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where m.DocumentKind == DocumentKind.Transfer && ids.Contains(m.DocumentId) && m.Kind == MovementKind.TransferReceipt
            group l.Quantity by new { m.DocumentId, l.ProductId } into g
            select new { g.Key.DocumentId, g.Key.ProductId, Quantity = g.Sum() })
            .ToDictionaryAsync(g => (g.DocumentId, g.ProductId), g => g.Quantity, cancellationToken);
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return [.. transfers.Select(t => new OrderFetch(
            t.Id, t.Code, t.SourceBranchId, codes.GetValueOrDefault(t.SourceBranchId) ?? string.Empty, t.Status, t.CreatedAt,
            [.. lines[t.Id].Select(l => new OrderFetchLine(l.ProductId, l.Quantity, coming[(t.Id, l.ProductId)].Sum())
            {
                Arrived = arrived.GetValueOrDefault((t.Id, l.ProductId)),
            })])
        {
            AnyPicked = picked.Contains(t.Id),
            AllPicked = picked.Contains(t.Id) && lines[t.Id].All(l => l.AllocatedQuantity == 0),
        })];
    }

    /// <summary>The list rows of these documents (their state repaired already); a fixed number of queries for any count.</summary>
    private async Task<List<OrderListItem>> HeadersAsync(IReadOnlyList<CustomerOrder> orders, DateOnly today, OrderStanding standing, CancellationToken cancellationToken)
    {
        if (orders.Count == 0)
        {
            return [];
        }

        // A reservation's products are the ledger's, an order's its lines'.
        var ids = orders.Where(r => r.Type == CustomerOrderType.Reservation).Select(r => r.Id).ToList();
        var productCounts = ids.Count == 0 ? [] : await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder) && ids.Contains(m.DocumentId) && m.Kind == MovementKind.Reserve
            group l.ProductId by m.DocumentId into g
            select new { DocumentId = g.Key, Count = g.Distinct().Count() })
            .ToDictionaryAsync(g => g.DocumentId, g => g.Count, cancellationToken);
        var orderIds = orders.Where(r => r.Type == CustomerOrderType.Order).Select(r => r.Id).ToList();
        ILookup<Guid, WaitingProduct> waiting = Array.Empty<WaitingProduct>().ToLookup(w => w.OrderId);
        HashSet<Guid> fetching = [];
        if (orderIds.Count > 0)
        {
            fetching = await db.Transfers.AsNoTracking()
                .Where(t => t.OrderId != null && orderIds.Contains(t.OrderId.Value) && (t.Status == TransferStatus.Preparing || t.Status == TransferStatus.OnTheWay))
                .Select(t => t.OrderId!.Value).ToHashSetAsync(cancellationToken);
            foreach (var count in await db.OrderLines.AsNoTracking().Where(l => orderIds.Contains(l.OrderId) && l.Quantity > 0)
                .GroupBy(l => l.OrderId).Select(g => new { g.Key, Count = g.Count() }).ToListAsync(cancellationToken))
            {
                productCounts[count.Key] = count.Count;
            }

            waiting = (await OrderWaiting.ReadAsync(db, db.CustomerOrders.Where(o => orderIds.Contains(o.Id)), arrivedOnly: false, cancellationToken)).ToLookup(w => w.OrderId);
        }

        var partyNames = await parties.FindManyAsync([.. orders.Select(r => r.PartyId).Distinct()], cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return [.. orders.Select(r =>
        {
            var isOpen = r.ClosedAt is null;
            var party = partyNames.GetValueOrDefault(r.PartyId);
            return new OrderListItem(
                r.Id,
                r.Code,
                r.Type,
                r.DocumentKind,
                r.BranchId,
                branchCodes.GetValueOrDefault(r.BranchId) ?? string.Empty,
                r.PartyId,
                party?.Code ?? string.Empty,
                party?.Name ?? string.Empty,
                r.CreatedAt,
                r.ExpiresAt,
                isOpen && r.ExpiresAt is { } last && ReservationRules.IsExpired(last, today),
                isOpen,
                productCounts.GetValueOrDefault(r.Id),
                r.Note)
            {
                Priority = r.Priority,
                DeliveryDate = r.DeliveryDate,
                IsOverdue = standing.Overdue.Contains(r.Id),
                OnlyPutBack = standing.OnlyPutBack(r),
                WaitingCount = waiting[r.Id].Count(),
                ArrivedCount = waiting[r.Id].Count(w => w.HasArrived),
                IsFetching = isOpen && r.CancelledAt is null && fetching.Contains(r.Id),
                CancelledAt = r.CancelledAt,
                CancelReason = r.CancelReason,
                ConvertedAt = r.ConvertedAt,
                Version = r.RowVersion,
            };
        })];
    }

    /// <summary>
    /// Makes the open or closed state agree with the balance (ADR 0009), for the reservations of <paramref name="scope"/>:
    /// an open one that posted goods and has none left is closed (<see cref="CloseEmptyAsync"/>), a closed one with goods
    /// back in Ayrılanlar (a reversal) is open again. A reservation whose first posting is still on its way has posted
    /// nothing and stays open. Two statements, whatever the scope holds; the change is the system's, so it names no user.
    /// Returns how many rows changed.
    /// </summary>
    private async Task<int> RepairAsync(IQueryable<CustomerOrder> scope, CancellationToken cancellationToken)
    {
        var closed = await CloseEmptyAsync(scope, cancellationToken);
        var now = clock.GetUtcNow();
        var reopened = await scope
            .Where(r => r.Type == CustomerOrderType.Reservation && r.ClosedAt != null
                && db.StockQuants.Any(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
                    && q.DocumentId == r.Id && q.Quantity > 0))
            .ExecuteUpdateAsync(
                set => set.SetProperty(r => r.ClosedAt, (DateTimeOffset?)null).SetProperty(r => r.UpdatedAt, now).SetProperty(r => r.UpdatedBy, (Guid?)null),
                cancellationToken);
        return closed + reopened;
    }

    /// <summary>
    /// Closes the open reservations of <paramref name="scope"/> that posted goods and have none left. It reads open rows
    /// only (and the document index of the balances), so a list runs it over its whole filter at a cost that does not
    /// grow with history (review 11, M4).
    /// Only reservations (T2-03, K15): an order without goods in Ayrılanlar may be allocated or waiting, so it is never closed
    /// here, nor by any read. Keep the two document kinds and <c>Quantity > 0</c> literal: the filtered index matches
    /// constants only.
    /// </summary>
    private async Task<int> CloseEmptyAsync(IQueryable<CustomerOrder> scope, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        return await scope
            .Where(r => r.Type == CustomerOrderType.Reservation && r.ClosedAt == null
                && db.StockMovements.Any(m => (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder)
                    && m.DocumentId == r.Id)
                && !db.StockQuants.Any(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder)
                    && q.DocumentId == r.Id && q.Quantity > 0))
            .ExecuteUpdateAsync(
                set => set.SetProperty(r => r.ClosedAt, now).SetProperty(r => r.UpdatedAt, now).SetProperty(r => r.UpdatedBy, (Guid?)null),
                cancellationToken);
    }

    /// <summary>
    /// Repairs one reservation's open or closed state after a posting under it that the reservation screens did not write
    /// (Geri al, issue 15: a reversed delivery brings goods back and reopens it).
    /// </summary>
    internal Task<int> RepairDocumentAsync(Guid id, CancellationToken cancellationToken) =>
        RepairAsync(db.CustomerOrders.Where(r => r.Id == id), cancellationToken);

    /// <summary>The reservation as it stands after its state is repaired; null when it does not exist.</summary>
    internal async Task<CustomerOrder?> RepairedAsync(Guid id, CancellationToken cancellationToken)
    {
        await RepairAsync(db.CustomerOrders.Where(r => r.Id == id), cancellationToken);
        return await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }
}
