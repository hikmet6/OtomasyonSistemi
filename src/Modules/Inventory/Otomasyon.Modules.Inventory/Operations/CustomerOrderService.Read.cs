using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Operations;

internal sealed partial class CustomerOrderService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    public const string NoAccessMessage = "Bu lokasyonun ayırmalarına erişiminiz yok.";

    private static readonly string[] States = ["open", "expired", "closed", "all"];

    /// <summary>What was reserved, delivered and taken back of a product, in base units.</summary>
    private readonly record struct LineTotals(decimal Reserved, decimal Delivered, decimal Returned);

    /// <summary>
    /// A page of the reservations at the locations the caller may see: open ones by default, the expired first, then by
    /// last day and code. A constant number of queries whatever the page holds.
    /// </summary>
    public async Task<(OrderList? Value, OperationProblem? Problem)> ListAsync(
        Guid? branchId, Guid? partyId, string? state, string? q, int? skip, int? take, CancellationToken cancellationToken)
    {
        var wanted = string.IsNullOrWhiteSpace(state) ? "open" : state.Trim().ToLowerInvariant();
        if (!States.Contains(wanted))
        {
            return (null, OperationProblem.Invalid("state", "Durum open, expired, closed ya da all olmalı."));
        }

        if (skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var visible = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToList();
        if (branchId is { } only && !visible.Contains(only))
        {
            return (null, new OperationProblem(403, NoAccessMessage));
        }

        var today = IstanbulDate.Today(clock);
        var query = db.CustomerOrders.AsNoTracking().Where(r => visible.Contains(r.BranchId));
        if (branchId is { } branch)
        {
            query = query.Where(r => r.BranchId == branch);
        }

        if (partyId is { } party)
        {
            query = query.Where(r => r.PartyId == party);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            var code = q.Trim().ToUpperInvariant();
            query = query.Where(r => r.Code.Contains(code));
        }

        // Open rows are closed when empty across the whole filter, so the Açık list and its count are right; a closed row
        // whose goods came back (a reversal, issue 15) opens again when it is read: on its page here or in its detail.
        await CloseEmptyAsync(query, cancellationToken);
        query = wanted switch
        {
            "open" => query.Where(r => r.ClosedAt == null),
            "expired" => query.Where(r => r.ClosedAt == null && r.ExpiresAt < today),
            "closed" => query.Where(r => r.ClosedAt != null),
            _ => query,
        };

        var total = await query.CountAsync(cancellationToken);
        var page = await query
            .OrderBy(r => r.ClosedAt == null && r.ExpiresAt < today ? 0 : 1)
            .ThenBy(r => r.ExpiresAt)
            .ThenBy(r => r.Code)
            .Skip(skip ?? 0)
            .Take(take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        var ids = page.Select(r => r.Id).ToList();
        if (ids.Count > 0 && await RepairAsync(db.CustomerOrders.Where(r => ids.Contains(r.Id)), cancellationToken) > 0)
        {
            var repaired = await db.CustomerOrders.AsNoTracking().Where(r => ids.Contains(r.Id)).ToDictionaryAsync(r => r.Id, cancellationToken);
            page = [.. ids.Select(id => repaired[id])];
        }

        var items = await HeadersAsync(page, today, cancellationToken);
        return (new OrderList(total, items), null);
    }

    /// <summary>A reservation with its products, read from the ledger; 403 at a location the caller may not see.</summary>
    public async Task<(OrderDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var reservation = await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
        if (reservation is null)
        {
            return (null, new OperationProblem(404, "Ayırma bulunamadı."));
        }

        if (!await access.CanViewAsync(reservation.BranchId, cancellationToken))
        {
            return (null, new OperationProblem(403, NoAccessMessage));
        }

        return (await ReadDetailAsync((await RepairedAsync(id, cancellationToken))!, cancellationToken), null);
    }

    /// <summary>How many reservations are open at the locations the caller may see, and how many of them are past their last day.</summary>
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
            .Select(g => new { Open = g.Count(), Expired = g.Count(r => r.ExpiresAt < today) })
            .SingleOrDefaultAsync(cancellationToken);
        return (new OrderSummary(counts?.Open ?? 0, counts?.Expired ?? 0), null);
    }

    /// <summary>The detail of a reservation whose state was repaired, read from the ledger and the balance.</summary>
    private async Task<OrderDetail> ReadDetailAsync(CustomerOrder reservation, CancellationToken cancellationToken)
    {
        var today = IstanbulDate.Today(clock);
        var header = (await HeadersAsync([reservation], today, cancellationToken))[0];
        var document = reservation.Id;

        var ledger = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder) && m.DocumentId == document
            select new { MovementId = m.Id, m.Kind, m.ReversesMovementId, m.CreatedAt, l.LineNo, l.ProductId, l.Quantity, l.FromBinId })
            .ToListAsync(cancellationToken);
        // The kind stays a literal in every balance predicate of a document: the filtered index (DocumentStockIndex) is
        // matched only to a constant, so a captured variable would silently pass it by (review 11 fix round, R6).
        var remaining = await db.StockQuants.AsNoTracking()
            .Where(q => (q.DocumentKind == DocumentKind.Reservation || q.DocumentKind == DocumentKind.CustomerOrder) && q.DocumentId == document && q.Quantity > 0)
            .GroupBy(q => q.ProductId)
            .Select(g => new { ProductId = g.Key, Quantity = g.Sum(q => q.Quantity) })
            .ToDictionaryAsync(g => g.ProductId, g => g.Quantity, cancellationToken);

        // A reversal counts as the signed opposite of the movement it reverses, so the three totals stay true (issue 15).
        var kinds = ledger.GroupBy(x => x.MovementId).ToDictionary(g => g.Key, g => g.First().Kind);
        var totals = new Dictionary<Guid, LineTotals>();
        foreach (var line in ledger)
        {
            var (kind, sign) = line.Kind == MovementKind.Reversal && line.ReversesMovementId is { } original && kinds.TryGetValue(original, out var reversed)
                ? (reversed, -1m)
                : (line.Kind, 1m);
            var current = totals.GetValueOrDefault(line.ProductId);
            totals[line.ProductId] = kind switch
            {
                MovementKind.Reserve => current with { Reserved = current.Reserved + (sign * line.Quantity) },
                MovementKind.Deliver => current with { Delivered = current.Delivered + (sign * line.Quantity) },
                MovementKind.Unreserve => current with { Returned = current.Returned + (sign * line.Quantity) },
                _ => current,
            };
        }

        // The suggested shelf to take goods back to is where they were last taken from, a reserve that was reversed left
        // out (review 11, N6); Gelenler when it is gone, inactive or held by a count (issue 12: the engine would refuse it).
        var reversedIds = ledger.Where(x => x.Kind == MovementKind.Reversal).Select(x => x.ReversesMovementId).OfType<Guid>().ToHashSet();
        var lastSource = ledger
            .Where(x => x.Kind == MovementKind.Reserve && x.FromBinId is not null && !reversedIds.Contains(x.MovementId))
            .GroupBy(x => x.ProductId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.LineNo).First().FromBinId!.Value);
        var binIds = lastSource.Values.Distinct().ToList();
        var bins = await db.Bins.AsNoTracking()
            .Where(b => binIds.Contains(b.Id) || (b.BranchId == reservation.BranchId && b.Kind == BinKind.Incoming))
            .Select(b => new { b.Id, b.Code, b.Kind, b.IsActive, b.BranchId, b.CountLockId })
            .ToListAsync(cancellationToken);
        var incoming = bins.FirstOrDefault(b => b.Kind == BinKind.Incoming && b.BranchId == reservation.BranchId);

        var productIds = totals.Keys.Union(remaining.Keys).ToList();
        var products = await catalog.FindManyAsync(productIds, cancellationToken);
        var unitNames = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var lines = productIds
            .Where(products.ContainsKey)
            .Select(productId =>
            {
                var product = products[productId];
                var total = totals.GetValueOrDefault(productId);
                var source = lastSource.TryGetValue(productId, out var binId) ? bins.FirstOrDefault(b => b.Id == binId && b.IsActive && b.CountLockId == null) : null;
                var suggested = source ?? incoming;
                return new OrderLine(
                    productId,
                    product.InternalCode,
                    product.Designation,
                    product.BaseUnitId,
                    unitNames.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    total.Reserved,
                    total.Delivered,
                    total.Returned,
                    remaining.GetValueOrDefault(productId),
                    suggested?.Id,
                    suggested?.Code);
            })
            .OrderBy(l => l.InternalCode, StringComparer.Ordinal)
            .ToList();
        return new OrderDetail(header, lines);
    }

    /// <summary>The list rows of these reservations (their state repaired already); a fixed number of queries for any count.</summary>
    private async Task<List<OrderListItem>> HeadersAsync(IReadOnlyList<CustomerOrder> reservations, DateOnly today, CancellationToken cancellationToken)
    {
        if (reservations.Count == 0)
        {
            return [];
        }

        var ids = reservations.Select(r => r.Id).ToList();
        var productCounts = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder) && ids.Contains(m.DocumentId) && m.Kind == MovementKind.Reserve
            group l.ProductId by m.DocumentId into g
            select new { DocumentId = g.Key, Count = g.Distinct().Count() })
            .ToDictionaryAsync(g => g.DocumentId, g => g.Count, cancellationToken);
        var partyNames = await parties.FindManyAsync([.. reservations.Select(r => r.PartyId).Distinct()], cancellationToken);
        var branchCodes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        return [.. reservations.Select(r =>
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
                r.Note);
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
    private async Task<CustomerOrder?> RepairedAsync(Guid id, CancellationToken cancellationToken)
    {
        await RepairAsync(db.CustomerOrders.Where(r => r.Id == id), cancellationToken);
        return await db.CustomerOrders.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, cancellationToken);
    }
}
