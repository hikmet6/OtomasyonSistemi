using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.PutBacks;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Transfers;

internal sealed partial class TransferService
{
    public const int DefaultTake = 50;

    public const int MaxTake = 200;

    private static readonly string[] States =
        ["open", "preparing", "ontheway", "closed", "all", ToPickState, AwaitingVehicleState, IncomingState, DifferenceState];

    private static readonly string[] Directions = ["all", "out", "in"];

    /// <summary>What is asked of the list; an empty part is not filtered, the state is open when empty.</summary>
    internal sealed record Filter(Guid? BranchId, string? Direction, string? State, string? Q, int? Skip, int? Take);

    /// <summary>
    /// The transfers from or to the locations the caller may see (K15), a page of them: the open ones of an urgent order first
    /// (T2-08, K10), then the newest. With a location only its own; the direction is seen from there: "out" what it sends (Giden), "in" what comes to it (Gelen). The states are the
    /// document's and the kinds of work of Bekleyen İşler (<see cref="InState"/>).
    /// </summary>
    public async Task<(TransferPage? Value, OperationProblem? Problem)> ListAsync(Filter filter, CancellationToken cancellationToken)
    {
        var state = string.IsNullOrWhiteSpace(filter.State) ? "open" : filter.State.Trim().ToLowerInvariant();
        if (!States.Contains(state))
        {
            return (null, OperationProblem.Invalid("state", $"Durum şunlardan biri olmalı: {string.Join(", ", States)}."));
        }

        var direction = string.IsNullOrWhiteSpace(filter.Direction) ? "all" : filter.Direction.Trim().ToLowerInvariant();
        if (!Directions.Contains(direction))
        {
            return (null, OperationProblem.Invalid("direction", "Yön out, in ya da all olmalı."));
        }

        if (filter.Skip < 0)
        {
            return (null, OperationProblem.Invalid("skip", "Atlanacak satır sayısı eksi olamaz."));
        }

        if (filter.Take is < 1 or > MaxTake)
        {
            return (null, OperationProblem.Invalid("take", $"Bir sayfada 1 ile {MaxTake} arası satır istenebilir."));
        }

        var (entries, noAccess) = await PlacesAsync(filter.BranchId, cancellationToken);
        if (noAccess is not null)
        {
            return (null, noAccess);
        }

        var places = entries!.Select(e => e.BranchId).ToList();
        var query = direction switch
        {
            "out" => db.Transfers.AsNoTracking().Where(t => places.Contains(t.SourceBranchId)),
            "in" => db.Transfers.AsNoTracking().Where(t => places.Contains(t.TargetBranchId)),
            _ => db.Transfers.AsNoTracking().Where(t => places.Contains(t.SourceBranchId) || places.Contains(t.TargetBranchId)),
        };
        query = InState(query, state, Working(entries!));
        if (!string.IsNullOrWhiteSpace(filter.Q))
        {
            var code = filter.Q.Trim().ToUpperInvariant();
            query = query.Where(t => t.Code.Contains(code));
        }

        var total = await query.CountAsync(cancellationToken);
        var urgent = PickSources.Urgent(db);
        var page = await query
            .OrderByDescending(t => (t.Status == TransferStatus.Preparing || t.Status == TransferStatus.OnTheWay) && urgent.Contains(t.Id))
            .ThenByDescending(t => t.CreatedAt).ThenByDescending(t => t.Code)
            .Skip(filter.Skip ?? 0).Take(filter.Take ?? DefaultTake)
            .ToListAsync(cancellationToken);
        return (new TransferPage(total, await HeadersAsync(page, cancellationToken)), null);
    }

    /// <summary>A transfer with its products; 403 when the caller sees neither of its locations.</summary>
    public async Task<(TransferDetail? Value, OperationProblem? Problem)> DetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var (_, problem) = await VisibleAsync(id, cancellationToken);
        return problem is null ? (await ReadDetailAsync(id, cancellationToken), null) : (null, problem);
    }

    /// <summary>
    /// The transfer as it stands. What was sent and taken over is the ledger's and what waits or is on the way the balances';
    /// what lies in the sender's Gidecekler is the sender's stock and the pick list its work, so who sees only the other end
    /// gets neither (K15).
    /// </summary>
    private async Task<TransferDetail> ReadDetailAsync(Guid id, CancellationToken cancellationToken)
    {
        var transfer = await db.Transfers.AsNoTracking().SingleAsync(t => t.Id == id, cancellationToken);
        var moved = await MovedAsync(id, cancellationToken);
        var surpluses = await db.TransferSurpluses.AsNoTracking().Where(s => s.TransferId == id)
            .OrderByDescending(s => s.CreatedAt).ThenByDescending(s => s.Id).ToListAsync(cancellationToken);
        var slips = await db.TransferDispatchSlips.AsNoTracking().Where(s => s.TransferId == id)
            .ToDictionaryAsync(s => s.MovementId, s => s.Code, cancellationToken);
        var lines = await db.TransferLines.AsNoTracking().Where(l => l.TransferId == id).OrderBy(l => l.LineNo)
            .Select(l => new Wanted(l.ProductId, l.Quantity) { Allocated = l.AllocatedQuantity }).ToListAsync(cancellationToken);

        // Something else than was asked for, added to the transfer afterwards, stands under it with nothing asked for (K18).
        lines.AddRange(moved.OrderBy(m => m.At).Select(m => m.ProductId).Distinct().Except(lines.Select(l => l.ProductId)).ToList().Select(p => new Wanted(p, 0)));
        var there = await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && q.DocumentId == id && q.Quantity > 0)
            .GroupBy(q => new { q.ProductId, q.ConditionId, q.BinKind })
            .Select(g => new { g.Key.ProductId, g.Key.ConditionId, g.Key.BinKind, Quantity = g.Sum(q => q.Quantity) })
            .ToListAsync(cancellationToken);
        var conditions = await db.StorageConditions.AsNoTracking().ToDictionaryAsync(c => c.Id, c => c.Name, cancellationToken);
        var products = await catalog.FindManyAsync([.. lines.Select(l => l.ProductId).Union(surpluses.Select(s => s.ProductId))], cancellationToken);
        var units = await catalog.GetUnitNamesAsync([.. products.Values.Select(p => p.BaseUnitId).Distinct()], cancellationToken);
        var atSource = await access.CanViewAsync(transfer.SourceBranchId, cancellationToken);
        var operatesSource = await access.CanOperateAsync(transfer.SourceBranchId, cancellationToken);
        decimal Moved(MovementKind kind, Guid productId, Guid? conditionId = null) => moved
            .Where(m => m.Kind == kind && m.ProductId == productId && (conditionId == null || m.ConditionId == conditionId)).Sum(m => m.Quantity);
        decimal There(BinKind area, Guid productId, Guid? conditionId = null) => there
            .Where(q => q.BinKind == area && q.ProductId == productId && (conditionId == null || q.ConditionId == conditionId)).Sum(q => q.Quantity);

        // A condition the receiver would see only because of Gidecekler is the sender's stock too, so it is left out for it.
        var goods = there.Where(q => atSource || q.BinKind != BinKind.Outgoing).Select(q => (q.ProductId, q.ConditionId))
            .Concat(moved.Select(m => (m.ProductId, m.ConditionId)))
            .ToHashSet();
        return new TransferDetail(
            (await HeadersAsync([transfer], cancellationToken))[0],
            [.. lines.Select(l =>
            {
                var product = products.GetValueOrDefault(l.ProductId);
                return new TransferLineInfo(
                    l.ProductId,
                    product?.InternalCode ?? string.Empty,
                    product?.Designation ?? string.Empty,
                    product?.BaseUnitId ?? Guid.Empty,
                    product is null ? string.Empty : units.GetValueOrDefault(product.BaseUnitId) ?? string.Empty,
                    l.Quantity,
                    atSource ? There(BinKind.Outgoing, l.ProductId) : null,
                    Moved(MovementKind.TransferDispatch, l.ProductId),
                    Moved(MovementKind.TransferReceipt, l.ProductId),
                    There(BinKind.InTransit, l.ProductId))
                {
                    Kept = Moved(MovementKind.TransferReturn, l.ProductId),
                    Lost = Moved(MovementKind.TransferLoss, l.ProductId),
                    Added = moved.Where(m => m.AddedLater && m.ProductId == l.ProductId).Sum(m => m.Quantity),
                    Allocated = atSource ? l.Allocated : null,
                };
            })],
            transfer.CancelledAt,
            transfer.CancelledBy is { } by ? (await users.FindManyAsync([by], cancellationToken)).GetValueOrDefault(by)?.FullName : null,
            transfer.CancelReason)
        {
            Goods = [.. lines.SelectMany(l => goods
                .Where(g => g.ProductId == l.ProductId && products.ContainsKey(l.ProductId))
                .Select(g => new TransferGoods(
                    l.ProductId,
                    products[l.ProductId].InternalCode,
                    products[l.ProductId].Designation,
                    units.GetValueOrDefault(products[l.ProductId].BaseUnitId) ?? string.Empty,
                    products[l.ProductId].BaseUnitAllowsFraction,
                    g.ConditionId,
                    conditions.GetValueOrDefault(g.ConditionId) ?? string.Empty,
                    atSource ? There(BinKind.Outgoing, l.ProductId, g.ConditionId) : null,
                    Moved(MovementKind.TransferDispatch, l.ProductId, g.ConditionId),
                    Moved(MovementKind.TransferReceipt, l.ProductId, g.ConditionId),
                    There(BinKind.InTransit, l.ProductId, g.ConditionId)))
                .OrderBy(g => g.ConditionName, StringComparer.Ordinal))],
            Slips = await SlipsAsync(id, cancellationToken),
            CanSend = operatesSource && await operations.MayAsync(TransferPermissions.Create),
            CanPick = operatesSource && await operations.MayAsync(PickListPermissions.Execute),
            CanResolve = operatesSource && await operations.MayAsync(TransferPermissions.Resolve),
            Surpluses = await SurplusesAsync(surpluses, products, units, slips, cancellationToken),
            Steps = await StepsAsync(moved, slips, products, units, conditions, atSource, cancellationToken),
            CanReceive = await access.CanOperateAsync(transfer.TargetBranchId, cancellationToken) && await operations.MayAsync(TransferPermissions.Receive),
            Held = operatesSource && transfer.Status == TransferStatus.Preparing && await operations.MayAsync(TransferPermissions.Create)
                ? await HeldShelves.OfDocumentAsync(db, catalog, id, transfer.SourceBranchId, countLock.CurrentValue.BlocksEntry, cancellationToken) : [],
            OpenPickList = atSource ? await pickLists.OpenForScreenAsync(new DocumentRef(DocumentKind.Transfer, id), cancellationToken) : null,
        };
    }

    /// <summary>The transfers as a list shows them, in a fixed number of queries.</summary>
    private async Task<List<TransferItem>> HeadersAsync(IReadOnlyList<Transfer> transfers, CancellationToken cancellationToken)
    {
        if (transfers.Count == 0)
        {
            return [];
        }

        var ids = transfers.Select(t => t.Id).ToList();
        var counts = await db.TransferLines.AsNoTracking().Where(l => ids.Contains(l.TransferId))
            .GroupBy(l => l.TransferId).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(g => g.Key, g => g.Count, cancellationToken);
        var missing = (await WithMissing().Where(t => ids.Contains(t.Id)).Select(t => t.Id).ToListAsync(cancellationToken)).ToHashSet();
        var codes = (await branches.ListAsync(cancellationToken)).ToDictionary(b => b.Id, b => b.Code);
        var names = await users.FindManyAsync([.. transfers.Select(t => t.CreatedBy).OfType<Guid>().Distinct()], cancellationToken);
        var orders = await OrdersAsync(transfers, cancellationToken);
        var picked = orders.Count == 0 ? [] : (await db.StockQuants.AsNoTracking()
            .Where(q => q.DocumentKind == DocumentKind.Transfer && ids.Contains(q.DocumentId) && q.BinKind == BinKind.Outgoing && q.Quantity > 0)
            .Select(q => q.DocumentId).Distinct().ToListAsync(cancellationToken)).ToHashSet();
        return [.. transfers.Select(t => new TransferItem(
            t.Id,
            t.Code,
            t.SourceBranchId,
            codes.GetValueOrDefault(t.SourceBranchId) ?? string.Empty,
            t.TargetBranchId,
            codes.GetValueOrDefault(t.TargetBranchId) ?? string.Empty,
            t.Status,
            t.Note,
            t.CreatedAt,
            t.CreatedBy is { } by ? names.GetValueOrDefault(by)?.FullName : null,
            t.DispatchedAt,
            t.ReceivedAt,
            counts.GetValueOrDefault(t.Id))
        {
            HasMissing = missing.Contains(t.Id),
            Order = t.OrderId is { } orderId ? orders[orderId] with { AnyPicked = picked.Contains(t.Id) } : null,
        })];
    }

    /// <summary>The orders the transfers fetch goods for (T2-08), by id.</summary>
    private async Task<Dictionary<Guid, TransferOrder>> OrdersAsync(IEnumerable<Transfer> transfers, CancellationToken cancellationToken)
    {
        var ids = transfers.Select(t => t.OrderId).OfType<Guid>().Distinct().ToList();
        if (ids.Count == 0)
        {
            return [];
        }

        var seen = (await access.ListAsync(cancellationToken)).Select(e => e.BranchId).ToHashSet();
        return (await db.CustomerOrders.AsNoTracking().Where(o => ids.Contains(o.Id))
            .Select(o => new { o.BranchId, Order = new TransferOrder(o.Id, o.Code, o.Priority, o.CancelledAt != null) { IsClosed = o.ClosedAt != null } })
            .ToListAsync(cancellationToken))
            .ToDictionary(o => o.Order.Id, o => o.Order with { CanOpen = seen.Contains(o.BranchId) });
    }
}
