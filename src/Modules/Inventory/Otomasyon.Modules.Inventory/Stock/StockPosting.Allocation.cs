using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The allocation step of a posting (T2-03, K9, K10). At every commit what is allocated of a product at a location is at
/// most its Raf + Gelenler: a movement that would leave less is refused, or cuts the orders' allocation, by its kind.
/// </summary>
internal sealed partial class StockPosting
{
    public const string OverrideMessage = "Tahsisli malı kullanma yetkiniz yok.";

    public const string SenderOnlyMessage = "Transferin malı gönderen lokasyonda toplanır ve orada rafa geri alınır.";

    public const string OwnOrderMessage = "Teslim alınan mal yalnız transferin getirildiği siparişe ayrılır.";

    public const string OrderNeedChangedMessage = "Siparişin ihtiyacı bu arada değişti; tekrar deneyin.";

    /// <summary>The allocation rows this attempt holds, with what is allocated of each product as the step changes it.</summary>
    private sealed class HeldAllocations(Dictionary<Guid, decimal> allocated)
    {
        public Dictionary<Guid, decimal> Allocated { get; } = allocated;

        /// <summary>The location of the rows: the movement's own; for a bound transfer's receipt the receiving one, where its order is (T2-08).</summary>
        public required Guid BranchId { get; init; }

        /// <summary>The order that the movement's document, a transfer, fetches goods for (T2-08); null for every other movement.</summary>
        public Guid? BoundTo { get; init; }

        /// <summary>Whether an order's allocation or waiting changed, so the order screens must read again.</summary>
        public bool Changed { get; set; }

        /// <summary>The locations of the orders it changed through a transfer that fetches for them (T2-08, K10).</summary>
        public HashSet<Guid> OrderBranches { get; } = [];

        /// <summary>What the movement takes of each product out of Raf + Gelenler (what it puts back is negative).</summary>
        public Dictionary<Guid, decimal> Taken { get; } = [];

        /// <summary>What each bin of the movement is.</summary>
        public Dictionary<Guid, BinKind> Kinds { get; } = [];

        /// <summary>Whether goods in this bin count as available: a shelf or Gelenler.</summary>
        public bool IsAvailable(Guid? binId) => binId is { } id && Kinds.GetValueOrDefault(id, BinKind.InTransit) is BinKind.Shelf or BinKind.Incoming;
    }

    /// <summary>
    /// Locks the allocation rows before the posting plans, so it plans on the stock it will find (K9): the products it may
    /// take from shelves or Gelenler and, for a movement under a customer order, those of the movement and of the order; for one
    /// under a bound transfer all of the transfer's at the sender (T2-08, K3), one that only puts goods back on a shelf included;
    /// its receipt instead those of its order at the receiving location, which it settles there (K5).
    /// </summary>
    private async Task<HeldAllocations> LockAllocationsAsync(
        MovementHeader header, PostingContext context, IReadOnlyCollection<Guid> takes, IReadOnlyCollection<Guid> moves, CancellationToken cancellationToken)
    {
        IEnumerable<Guid> products = takes;
        if (CustomerOrderService.IsOrder(header.Document.Kind))
        {
            var orderId = header.Document.Id;
            products = products.Concat(moves)
                .Concat(await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId && l.Quantity != null).Select(l => l.ProductId).ToListAsync(cancellationToken));
        }

        // Neither the order of a transfer nor its products ever change, so they are read before the locks.
        var transferId = header.Document.Id;
        var boundTo = header.Document.Kind == DocumentKind.Transfer ? await TransferRules.BoundToAsync(db, transferId, cancellationToken) : null;
        var branchId = context.BranchId;
        if (boundTo is not null)
        {
            var arrives = header.Kind == MovementKind.TransferReceipt;
            branchId = arrives ? context.ToBranchId!.Value : branchId;
            products = products.Concat(moves).Concat(arrives
                ? await db.OrderLines.AsNoTracking().Where(l => l.OrderId == boundTo && l.Quantity != null).Select(l => l.ProductId).ToListAsync(cancellationToken)
                : await db.TransferLines.AsNoTracking().Where(l => l.TransferId == transferId).Select(l => l.ProductId).ToListAsync(cancellationToken));
        }

        if (header.NewDocument?.Elsewhere is { Count: > 0 } elsewhere)
        {
            var own = products.Distinct().ToList();
            await AllocationStore.LockAsync(db, own.Select(id => (branchId, id)).Concat(elsewhere), cancellationToken);
            return new HeldAllocations(await AllocationStore.ReadAsync(db, branchId, own, cancellationToken)) { BranchId = branchId, BoundTo = boundTo };
        }

        return new HeldAllocations(await AllocationStore.LockAsync(db, branchId, products, cancellationToken)) { BranchId = branchId, BoundTo = boundTo };
    }

    /// <summary>
    /// Locks every header this posting may need when it is about to cut allocations of others, before its document step takes
    /// its own (T2-08, K6): the movement's transfer, then all the orders in id order. The rows of one location do not keep apart
    /// two postings at two locations that each cut the other's order through a transfer, so the headers have to come in one order too.
    /// </summary>
    private async Task LockHeadersAsync(HeldAllocations held, MovementHeader header, CancellationToken cancellationToken)
    {
        var taken = held.Taken.Where(t => t.Value > 0 && held.Allocated.GetValueOrDefault(t.Key) > 0).Select(t => t.Key).ToList();
        if (taken.Count == 0 || !Trims(header, header.Kind))
        {
            return;
        }

        var stock = await AllocationStore.StockAsync(db, held.BranchId, taken, cancellationToken);
        var orders = new HashSet<Guid>();
        foreach (var productId in taken.Where(p => held.Allocated[p] > stock[p]))
        {
            orders.UnionWith((await SharesAsync(held.BranchId, productId, cancellationToken)).Select(s => s.OrderId));
        }

        if (orders.Count == 0)
        {
            return;
        }

        if (CustomerOrderService.IsOrder(header.Document.Kind))
        {
            orders.Add(header.Document.Id);
        }

        if (held.BoundTo is { } boundTo)
        {
            await TransferRules.LockAsync(db, header.Document.Id, cancellationToken);
            orders.Add(boundTo);
        }

        foreach (var orderId in orders.Order())
        {
            await AllocationStore.LockOrderAsync(db, orderId, cancellationToken);
        }
    }

    private static bool Trims(MovementHeader header, MovementKind kind) =>
        header.OverrideAllocation || MovementRules.PolicyFor(kind) == AllocationPolicy.Trim;

    /// <summary>
    /// Reads what is allocated again after the document step of a posting under an order or a transfer that is bound to one: a
    /// cancellation, a smaller quantity or a departure frees goods in that step, and the check must hold the movement against
    /// what is left.
    /// </summary>
    private async Task RefreshAsync(HeldAllocations held, MovementHeader header, CancellationToken cancellationToken)
    {
        if ((CustomerOrderService.IsOrder(header.Document.Kind) || held.BoundTo is not null) && held.Allocated.Count > 0)
        {
            foreach (var (productId, allocated) in await AllocationStore.ReadAsync(db, held.BranchId, held.Allocated.Keys, cancellationToken))
            {
                held.Allocated[productId] = allocated;
            }
        }
    }

    /// <summary>
    /// What the plan takes from shelves and Gelenler together, and the rows of a product it lowers that were not locked:
    /// whatever a kind is thought to do, no movement that lowers a product escapes the check.
    /// </summary>
    private async Task MeasureAsync(HeldAllocations held, PostingContext context, IReadOnlyList<PlannedLine> lines, CancellationToken cancellationToken)
    {
        foreach (var (id, bin) in context.Bins)
        {
            held.Kinds[id] = bin.Kind;
        }

        var unknown = lines.Select(l => l.From?.BinId).OfType<Guid>().Where(id => !held.Kinds.ContainsKey(id)).Distinct().ToArray();
        foreach (var chunk in unknown.Chunk(1000))
        {
            foreach (var bin in await db.Bins.AsNoTracking().Where(b => chunk.Contains(b.Id)).Select(b => new { b.Id, b.Kind }).ToListAsync(cancellationToken))
            {
                held.Kinds[bin.Id] = bin.Kind;
            }
        }

        foreach (var line in lines)
        {
            var net = (held.IsAvailable(line.From?.BinId) ? line.Quantity : 0m) - (held.IsAvailable(line.To?.BinId) ? line.Quantity : 0m);
            if (net != 0)
            {
                held.Taken[line.ProductId] = held.Taken.GetValueOrDefault(line.ProductId) + net;
            }
        }

        var missed = held.Taken.Where(t => t.Value > 0 && !held.Allocated.ContainsKey(t.Key)).Select(t => t.Key).ToList();
        if (missed.Count > 0)
        {
            foreach (var (productId, allocated) in await AllocationStore.LockAsync(db, held.BranchId, missed, cancellationToken))
            {
                held.Allocated[productId] = allocated;
            }
        }
    }

    /// <summary>
    /// Runs after the movement is added and before it is committed: brings the order the movement is under into step with
    /// it, then holds every product it lowered against what is allocated. A refusal rolls the posting back.
    /// </summary>
    private async Task<PostingFailure?> AllocateAsync(
        HeldAllocations held, StockMovement movement, MovementHeader header, PostingActor actor, IReadOnlyList<PlannedLine> lines,
        CancellationToken cancellationToken)
    {
        // The transfer's header before its order's, whichever of the two steps below takes that one.
        var transfer = held.BoundTo is null ? null : await TransferRules.LockAsync(db, movement.DocumentId, cancellationToken);
        if (await SettleOrderAsync(held, movement, transfer, lines, actor, cancellationToken) is { } beyond)
        {
            return beyond;
        }

        if (transfer is not null && await SettleTransferAsync(held, movement, transfer, lines, actor, cancellationToken) is { } over)
        {
            return over;
        }

        // Only an allocated product can be short; with none, a posting reads nothing more.
        var watched = held.Allocated.Where(a => a.Value > 0).Select(a => a.Key).ToList();
        if (watched.Count > 0)
        {
            var stock = await AllocationStore.StockAsync(db, held.BranchId, watched, cancellationToken);
            var trims = Trims(header, movement.Kind);
            var cuts = new List<(Guid ProductId, AllocationCut Cut)>();
            foreach (var productId in watched.Order())
            {
                var shortage = held.Allocated[productId] - stock[productId];
                if (shortage <= 0)
                {
                    continue;
                }

                var shares = await SharesAsync(held.BranchId, productId, cancellationToken);
                if (!trims && held.Taken.GetValueOrDefault(productId) > 0)
                {
                    return Allocated(held, lines, productId, shortage, shares);
                }

                cuts.AddRange(AllocationTrim.Cut(shares, shortage).Select(cut => (productId, cut)));
            }

            await TrimAsync(held, cuts, movement, actor, cancellationToken);
        }

        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        return null;
    }

    private static PostingFailure Allocated(
        HeldAllocations held, IReadOnlyList<PlannedLine> lines, Guid productId, decimal shortage, IReadOnlyList<AllocationShare> shares)
    {
        var free = Math.Max(0m, held.Taken.GetValueOrDefault(productId) - shortage);
        var index = lines.First(l => l.ProductId == productId && l.From is not null).RequestIndex;
        return new PostingFailure(
            PostingFailureCode.Allocated,
            $"Bu üründen {Amount(held.Allocated[productId])} siparişlere tahsisli: en çok {Amount(free)} kullanılabilir.",
            index,
            PostingFailure.LineField(index, "quantity"),
            free)
        {
            Orders = [.. shares.OrderBy(s => s.Code, StringComparer.Ordinal).Select(s => s.TransferId is { } transferId
                ? new AllocatedOrder(transferId, s.Code, s.Allocated, DocumentKind.Transfer)
                : new AllocatedOrder(s.OrderId, s.Code, s.Allocated))],
        };
    }

    /// <summary>
    /// The open orders that have goods of the product allocated at the location: on their own lines, and through the transfers
    /// that fetch them from there (T2-08, K3), which go by the order's priority and dates.
    /// </summary>
    private async Task<List<AllocationShare>> SharesAsync(Guid branchId, Guid productId, CancellationToken cancellationToken)
    {
        var own = await (
            from l in db.OrderLines.AsNoTracking()
            join o in db.CustomerOrders on l.OrderId equals o.Id
            where l.ProductId == productId && l.Quantity != null && l.AllocatedQuantity > 0 && o.BranchId == branchId
            select new AllocationShare(o.Id, o.Code, o.Priority, o.DeliveryDate, o.CreatedAt, l.AllocatedQuantity))
            .ToListAsync(cancellationToken);
        var fetched = await (
            from l in db.TransferLines.AsNoTracking()
            join t in db.Transfers on l.TransferId equals t.Id
            join o in db.CustomerOrders on t.OrderId equals (Guid?)o.Id
            where l.ProductId == productId && l.AllocatedQuantity > 0 && t.SourceBranchId == branchId
            select new AllocationShare(o.Id, t.Code, o.Priority, o.DeliveryDate, o.CreatedAt, l.AllocatedQuantity)
            {
                TransferId = t.Id, OrderBranchId = o.BranchId,
            })
            .ToListAsync(cancellationToken);
        return [.. own, .. fetched];
    }

    /// <summary>Cuts the shares down: the headers first, in id order (their version moves on, so an open form is told), then the lines, the totals and the history.</summary>
    private async Task TrimAsync(
        HeldAllocations held, List<(Guid ProductId, AllocationCut Cut)> cuts, StockMovement movement, PostingActor actor, CancellationToken cancellationToken)
    {
        if (cuts.Count == 0)
        {
            return;
        }

        foreach (var orderId in cuts.Select(c => c.Cut.Share.OrderId).Distinct().Order())
        {
            await TouchAsync(orderId, actor, cancellationToken);
        }

        foreach (var (productId, cut) in cuts)
        {
            if (cut.Share.TransferId is { } transferId)
            {
                await SetFetchedAsync(held, transferId, productId, cut.Share.Allocated, cut.Left, cancellationToken);
                held.OrderBranches.Add(cut.Share.OrderBranchId!.Value);
            }
            else
            {
                await SetAllocatedAsync(held, held.BranchId, cut.Share.OrderId, productId, cut.Share.Allocated, cut.Left, actor, cancellationToken);
            }

            db.OrderEvents.Add(OrderHistory.Entry(
                movement.CompanyId, cut.Share.OrderId, OrderEventKind.AllocationTrimmed, actor.UserId, clock.GetUtcNow(),
                productId, cut.Share.Allocated, cut.Left, movement.Id, cut.Share.TransferId is null ? null : cut.Share.Code));
        }
    }

    /// <summary>
    /// Brings a bound transfer into step with a movement under it (T2-08, K3), at its sender: a picking uses up what the transfer
    /// has allocated, so Satılabilir does not go down twice, and takes no more than that; goods that go back to a shelf or
    /// Gelenler, taken back or their picking undone, are allocated to it again as far as the order still waits for them, and are
    /// free otherwise; the last goods that went back unwanted close the transfer, which has nothing left to bring (K7). What
    /// stayed at the sender after all, or was lost, the order waits for again, and its history says so.
    /// The headers come after the balances, the transfer's first.
    /// </summary>
    private async Task<PostingFailure?> SettleTransferAsync(
        HeldAllocations held, StockMovement movement, Transfer transfer, IReadOnlyList<PlannedLine> planned, PostingActor actor, CancellationToken cancellationToken)
    {
        var orderId = held.BoundTo!.Value;
        var order = (await AllocationStore.LockOrderAsync(db, orderId, cancellationToken))!;
        held.Changed = true;
        held.OrderBranches.Add(order.BranchId);
        if (movement.Kind is MovementKind.TransferReturn or MovementKind.TransferLoss)
        {
            await TouchAsync(orderId, actor, cancellationToken);
            var note = TransferRules.ReleasedNote(transfer.Code, movement.Kind == MovementKind.TransferLoss ? TransferRules.LostWord : TransferRules.KeptWord);
            db.OrderEvents.AddRange(movement.Lines.GroupBy(l => l.ProductId).Select(g => OrderHistory.Entry(
                movement.CompanyId, orderId, OrderEventKind.RequestReleased, actor.UserId, clock.GetUtcNow(), g.Key,
                quantity: g.Sum(l => l.Quantity), movementId: movement.Id, note: note)));
            return null;
        }

        if (movement.Kind is not (MovementKind.Pick or MovementKind.Unreserve or MovementKind.Reversal))
        {
            return null;
        }

        if (movement.BranchId != transfer.SourceBranchId)
        {
            return PostingFailure.Invalid("document", SenderOnlyMessage);
        }

        var lines = await db.TransferLines.AsNoTracking().Where(l => l.TransferId == transfer.Id).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        var goods = await OrderGoods.ReadAsync(db, orderId, cancellationToken);
        var rows = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        foreach (var product in movement.Lines.GroupBy(l => l.ProductId).OrderBy(g => g.Key))
        {
            var current = lines.GetValueOrDefault(product.Key)?.AllocatedQuantity ?? 0m;
            var taken = product.Sum(l => (held.IsAvailable(l.FromBinId) ? l.Quantity : 0m) - (held.IsAvailable(l.ToBinId) ? l.Quantity : 0m));
            if (taken > current)
            {
                var index = planned.First(l => l.ProductId == product.Key).RequestIndex;
                return new PostingFailure(PostingFailureCode.Conflict, PickSources.TransferOverMessage, index, PostingFailure.LineField(index, "quantity"), current);
            }

            var wanted = current - taken;
            if (taken < 0)
            {
                var (row, there) = (rows.GetValueOrDefault(product.Key), goods.GetValueOrDefault(product.Key));
                var waits = transfer.Status != TransferStatus.Preparing || order.CancelledAt is not null || order.ClosedAt is not null ? 0m
                    : OrderRules.Waiting(row?.Quantity, there.Delivered, there.Held, row?.AllocatedQuantity ?? 0m, there.Coming);
                wanted = current + Math.Min(-taken, waits);
            }

            if (wanted != current)
            {
                await SetFetchedAsync(held, transfer.Id, product.Key, current, wanted, cancellationToken);
            }
        }

        if (movement.Kind != MovementKind.Pick)
        {
            var products = movement.Lines.Select(l => l.ProductId).Distinct().ToList();
            var lowered = await db.OrderEvents.AnyAsync(
                e => e.OrderId == orderId && e.Kind == OrderEventKind.QuantityChanged && e.CreatedAt > transfer.CreatedAt
                    && e.ProductId != null && products.Contains(e.ProductId.Value) && e.Quantity < e.PreviousQuantity,
                cancellationToken);
            await TransferService.CloseEmptyAsync(
                db, transfer.Id, actor.UserId,
                order.CancelledAt is not null ? TransferService.OrderCancelledReason
                    : order.ClosedAt is not null ? TransferService.OrderDeliveredReason
                    : lowered ? TransferService.OrderLoweredReason
                    : TransferService.OrderCoveredReason,
                clock.GetUtcNow(), cancellationToken);
        }

        return null;
    }

    /// <summary>
    /// Brings a Sipariş into step with a movement under it (K10.1, K14, K15): goods back on the shelves are allocated to it
    /// again, those of an undone delivery straight from a shelf too (T2-04, K18), goods it took from them use its allocation up, goods that came back to a cancelled order open it again, and it
    /// is open or closed by <see cref="OrderClosure"/>. A reservation has nothing to settle: its state is its balance.
    /// The receipt of a transfer bound to the order settles it too (T2-08, K5): what it gives the order is as much as an open
    /// order still needs and no more, by what stands under the order's lock, or it is refused and split anew; it never reopens one.
    /// Undoing a movement is refused when the order would have to want more than it did when that movement was written, or would
    /// take goods from the shelf that are coming to it from another location already.
    /// </summary>
    private async Task<PostingFailure?> SettleOrderAsync(
        HeldAllocations held, StockMovement movement, Transfer? transfer, IReadOnlyList<PlannedLine> planned, PostingActor actor, CancellationToken cancellationToken)
    {
        var arrives = transfer is not null && movement.Kind == MovementKind.TransferReceipt;
        var orderId = arrives ? held.BoundTo!.Value : movement.DocumentId;
        if ((!arrives && !CustomerOrderService.IsOrder(movement.DocumentKind))
            || await AllocationStore.LockOrderAsync(db, orderId, cancellationToken) is not { Type: CustomerOrderType.Order } order)
        {
            return null;
        }

        var arrived = arrives
            ? movement.Lines.Where(l => l.ToDocumentId == order.Id).GroupBy(l => l.ProductId).ToDictionary(g => g.Key, g => g.Sum(l => l.Quantity))
            : [];
        var isOver = order.CancelledAt is not null || order.ClosedAt is not null;
        var goesFree = arrives && !isOver ? movement.Lines.Where(l => l.ToDocumentId == Guid.Empty).Select(l => l.ProductId).ToHashSet() : [];
        if (arrived.Count > 0 && isOver)
        {
            return NeedChanged(arrived.Keys.First());
        }

        var original = movement.ReversesMovementId is { } reversed
            ? await db.StockMovements.AsNoTracking().Where(m => m.Id == reversed).Select(m => new UndoneMovement(m.Id, m.Kind, m.CreatedAt)).SingleAsync(cancellationToken)
            : null;
        var returned = new Dictionary<Guid, decimal>();
        var taken = new Dictionary<Guid, decimal>();
        var goodsCame = false;
        foreach (var line in movement.Lines)
        {
            if (held.IsAvailable(line.FromBinId))
            {
                taken[line.ProductId] = taken.GetValueOrDefault(line.ProductId) + line.Quantity;
            }
            else if (held.IsAvailable(line.ToBinId)
                && (line.FromDocumentId == order.Id || OrderRules.UndoneDeliveryReturns(original?.Kind, held.Kinds[line.ToBinId!.Value])))
            {
                returned[line.ProductId] = returned.GetValueOrDefault(line.ProductId) + line.Quantity;
            }

            goodsCame |= line.ToDocumentId == order.Id;
        }

        var goods = await OrderGoods.ReadAsync(db, order.Id, cancellationToken);
        var rows = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == order.Id).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        var now = clock.GetUtcNow();
        var reopened = order.CancelledAt is not null && goodsCame && goods.Values.Any(g => g.Held > 0);
        var cancelled = order.CancelledAt is not null && !reopened;
        if (reopened)
        {
            db.OrderEvents.Add(OrderHistory.Entry(movement.CompanyId, order.Id, OrderEventKind.Reopened, actor.UserId, now, movementId: movement.Id));
        }

        foreach (var (productId, quantity) in arrived)
        {
            db.OrderEvents.Add(OrderHistory.Entry(
                movement.CompanyId, order.Id, OrderEventKind.Arrived, actor.UserId, now, productId, quantity: quantity, movementId: movement.Id, note: transfer!.Code));
        }

        var closure = new List<ClosureLine>(rows.Count);
        var nextLine = rows.Values.Select(l => l.LineNo).DefaultIfEmpty(0).Max();
        foreach (var productId in rows.Keys.Union(goods.Keys).Order())
        {
            var row = rows.GetValueOrDefault(productId);
            var (delivered, there) = (goods.GetValueOrDefault(productId).Delivered, goods.GetValueOrDefault(productId).Held);
            var quantity = row?.Quantity ?? 0m;
            if (arrives && (delivered + there > quantity ? arrived.ContainsKey(productId) : delivered + there < quantity && goesFree.Contains(productId)))
            {
                return NeedChanged(productId);
            }

            // An undone delivery only moves goods the order was given already; an undone put-back takes them from the shelf anew.
            var coming = goods.GetValueOrDefault(productId).Coming;
            if (original?.Kind == MovementKind.Unreserve && taken.ContainsKey(productId) && coming > 0 && delivered + there + coming > quantity)
            {
                return new PostingFailure(
                    PostingFailureCode.Conflict,
                    order.CancelledAt is not null
                        ? $"Geri alınamıyor: iptal edilen siparişin bu üründen {Amount(coming)} malı başka lokasyonda bekliyor ya da yolda. Önce o mal orada rafa geri alınmalı; müşteri malı yeniden istiyorsa yeni sipariş açın."
                        : $"Geri alınamıyor: siparişe bu üründen {Amount(coming)} başka lokasyondan geliyor. Siparişe daha fazla mal gerekiyorsa miktarını yeniden artırın; gerekmiyorsa önce o isteği geri çekin ya da malın gelmesini bekleyin.",
                    LineOf(productId));
            }

            if (delivered + there > quantity)
            {
                // Goods an undone return brought back after the quantity was lowered, or to a product the order no longer had:
                // the order wants at least what it holds, but never more than when those goods went back (E-1): the rest was
                // given to it another way since, and would be given twice. (A posting forward is held to the quantity by OrderTake.)
                if (original is not null
                    && await RefusedRaiseAsync(order.Id, productId, original, quantity, delivered + there, cancellationToken) is { } refusal)
                {
                    return new PostingFailure(PostingFailureCode.Conflict, refusal, LineOf(productId));
                }

                (var before, quantity) = (row?.Quantity, delivered + there);
                await RaiseAsync(order.Id, row, productId, quantity, ++nextLine, actor, now, cancellationToken);
                db.OrderEvents.Add(OrderHistory.Entry(
                    movement.CompanyId, order.Id, OrderEventKind.QuantityChanged, actor.UserId, now, productId, before, quantity, movement.Id));
                held.Changed = true;
            }

            var current = row?.AllocatedQuantity ?? 0m;
            var settled = OrderRules.Settle(
                current, returned.GetValueOrDefault(productId), taken.GetValueOrDefault(productId), quantity, delivered, there, cancelled, coming);
            if (settled != current)
            {
                await SetAllocatedAsync(held, order.BranchId, order.Id, productId, current, settled, actor, cancellationToken);
                // Up or down, the history explains the figure: goods the order takes itself use its allocation up.
                var note = settled > current || !taken.ContainsKey(productId) ? null
                    : movement.ReversesMovementId is null ? OrderHistory.PickedNote : OrderHistory.ReturnUndoneNote;
                db.OrderEvents.Add(OrderHistory.Entry(
                    movement.CompanyId, order.Id, settled > current ? OrderEventKind.Allocated : OrderEventKind.AllocationReleased,
                    actor.UserId, now, productId, current, settled, movement.Id, note));
            }

            if (row?.Quantity is not null || quantity > 0)
            {
                closure.Add(new ClosureLine(quantity, delivered, there));
            }
        }

        var closedAt = OrderClosure.IsClosed(cancelled, closure) ? order.ClosedAt ?? now : (DateTimeOffset?)null;
        var user = (Guid?)actor.UserId;
        await db.CustomerOrders.Where(o => o.Id == order.Id).ExecuteUpdateAsync(
            set => set
                .SetProperty(o => o.ClosedAt, closedAt)
                .SetProperty(o => o.CancelledAt, o => reopened ? (DateTimeOffset?)null : o.CancelledAt)
                .SetProperty(o => o.CancelledBy, o => reopened ? (Guid?)null : o.CancelledBy)
                .SetProperty(o => o.CancelReason, o => reopened ? null : o.CancelReason)
                .SetProperty(o => o.UpdatedAt, now)
                .SetProperty(o => o.UpdatedBy, user),
            cancellationToken);
        held.Changed = true;
        return null;

        int LineOf(Guid productId) => movement.Lines.Select((l, i) => (l.ProductId, Index: i)).First(l => l.ProductId == productId).Index;

        PostingFailure NeedChanged(Guid productId)
        {
            var index = planned.First(l => l.ProductId == productId).RequestIndex;
            return new PostingFailure(PostingFailureCode.Conflict, OrderNeedChangedMessage, index, PostingFailure.LineField(index, "quantity"));
        }
    }

    private sealed record UndoneMovement(Guid Id, MovementKind Kind, DateTimeOffset CreatedAt);

    /// <summary>
    /// Why undoing a movement may not raise the order's quantity to <paramref name="raised"/>, or null when it may: goods of the
    /// product were taken from the shelf for the order since, and that stands and did not go back after it (P-24), so they would be given twice (E-10); or it never
    /// wanted that much when this movement, or one of it already undone, was written (E-1, E-9: whichever is undone first).
    /// </summary>
    private async Task<string?> RefusedRaiseAsync(
        Guid orderId, Guid productId, UndoneMovement original, decimal now, decimal raised, CancellationToken cancellationToken)
    {
        var lines = await (
            from l in db.StockMovementLines.AsNoTracking()
            join m in db.StockMovements on l.MovementId equals m.Id
            join o in db.StockMovements on m.ReversesMovementId equals (Guid?)o.Id into originals
            from o in originals.DefaultIfEmpty()
            where (m.DocumentKind == DocumentKind.Reservation || m.DocumentKind == DocumentKind.CustomerOrder) && m.DocumentId == orderId && l.ProductId == productId
            select new
            {
                m.Id, m.Kind, m.CreatedAt, m.ReversesMovementId, UndoneKind = (MovementKind?)o.Kind, l.Quantity,
                IsFromOrder = l.FromDocumentId == orderId, IsToOrder = l.ToDocumentId == orderId,
            }).ToListAsync(cancellationToken);
        var undone = lines.Select(l => l.ReversesMovementId).OfType<Guid>().ToHashSet();
        // A return makes up for what was taken before it, never for what is taken after it.
        var replaced = lines.Where(l => l.CreatedAt > original.CreatedAt && !undone.Contains(l.Id)).OrderBy(l => l.CreatedAt).ThenBy(l => l.Id)
            .Aggregate(0m, (sum, l) => l.Kind is MovementKind.Pick or MovementKind.Deliver && !l.IsFromOrder ? sum + l.Quantity
                : l.Kind == MovementKind.Unreserve ? Math.Max(0m, sum - l.Quantity)
                : sum);
        if (replaced > 0)
        {
            return $"Geri alınamıyor: siparişin malı bu arada teslim edildi ya da yeniden toplandı; geri alma siparişi {Amount(now)} yerine {Amount(raised)} yapardı. Önce o teslimi ya da toplamayı geri alın.";
        }

        var changes = await db.OrderEvents.AsNoTracking()
            .Where(e => e.OrderId == orderId && e.ProductId == productId && (e.Kind == OrderEventKind.QuantityChanged || e.Kind == OrderEventKind.LinesAdded))
            .OrderBy(e => e.CreatedAt).ThenBy(e => e.PreviousQuantity)
            .Select(e => new { e.MovementId, e.CreatedAt, e.PreviousQuantity })
            .ToListAsync(cancellationToken);

        var most = lines.Where(l => undone.Contains(l.Id)).Select(l => (l.Id, l.CreatedAt)).Append((original.Id, original.CreatedAt)).Distinct()
            .Max(m => WantedAt(m.Id, m.CreatedAt));
        return raised > most
            ? $"Geri alınamıyor: sipariş bu üründen en çok {Amount(most)} istemişti, geri alma siparişi {Amount(raised)} yapardı."
            : null;

        // The quantity before the first change since that movement (the change made together with it included), and at least what
        // the document held and had been given then, which is all a reservation has to say. Goods fetched for an order (T2-08) are
        // not among these lines and need not be: an order never has more than it wants, and a reservation fetches none.
        decimal WantedAt(Guid id, DateTimeOffset at)
        {
            var change = changes.FirstOrDefault(e => e.MovementId == id || e.CreatedAt > at);
            var had = lines.Where(l => l.CreatedAt < at).Sum(l => (l.IsToOrder ? l.Quantity : 0m) - (l.IsFromOrder ? l.Quantity : 0m)
                + (l.Kind == MovementKind.Deliver ? l.Quantity : l.UndoneKind == MovementKind.Deliver ? -l.Quantity : 0m));
            return Math.Max(change is null ? now : change.PreviousQuantity ?? 0m, had);
        }
    }

    private async Task RaiseAsync(
        Guid orderId, CustomerOrderLine? row, Guid productId, decimal quantity, int lineNo, PostingActor actor, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (row is null)
        {
            db.OrderLines.Add(new CustomerOrderLine { Id = Guid.CreateVersion7(), OrderId = orderId, LineNo = lineNo, ProductId = productId, Quantity = quantity });
            await db.SaveChangesAsync(cancellationToken);
            return;
        }

        var user = (Guid?)actor.UserId;
        await db.OrderLines.Where(l => l.Id == row.Id).ExecuteUpdateAsync(
            set => set.SetProperty(l => l.Quantity, quantity).SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, user), cancellationToken);
    }

    /// <summary>Writes a line's allocation and the product's total together. The product's row must be held; when it is not, the attempt starts over.</summary>
    private async Task SetAllocatedAsync(
        HeldAllocations held, Guid branchId, Guid orderId, Guid productId, decimal current, decimal wanted, PostingActor actor, CancellationToken cancellationToken)
    {
        if (!held.Allocated.TryGetValue(productId, out var total))
        {
            // The order gained the product between the lock and the header's: the next attempt locks it too.
            throw new RetryAttempt();
        }

        var now = clock.GetUtcNow();
        var user = (Guid?)actor.UserId;
        await db.OrderLines.Where(l => l.OrderId == orderId && l.ProductId == productId).ExecuteUpdateAsync(
            set => set.SetProperty(l => l.AllocatedQuantity, wanted).SetProperty(l => l.UpdatedAt, now).SetProperty(l => l.UpdatedBy, user), cancellationToken);
        await AllocationStore.AddAsync(db, branchId, productId, wanted - current, cancellationToken);
        held.Allocated[productId] = total + wanted - current;
        held.Changed = true;
    }

    /// <summary>The same for a line of a bound transfer at its sender (T2-08).</summary>
    private async Task SetFetchedAsync(
        HeldAllocations held, Guid transferId, Guid productId, decimal current, decimal wanted, CancellationToken cancellationToken)
    {
        if (!held.Allocated.TryGetValue(productId, out var total))
        {
            throw new RetryAttempt();
        }

        await db.TransferLines.Where(l => l.TransferId == transferId && l.ProductId == productId)
            .ExecuteUpdateAsync(set => set.SetProperty(l => l.AllocatedQuantity, wanted), cancellationToken);
        await AllocationStore.AddAsync(db, held.BranchId, productId, wanted - current, cancellationToken);
        held.Allocated[productId] = total + wanted - current;
        held.Changed = true;
    }

    private Task TouchAsync(Guid orderId, PostingActor actor, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var user = (Guid?)actor.UserId;
        return db.CustomerOrders.Where(o => o.Id == orderId).ExecuteUpdateAsync(
            set => set.SetProperty(o => o.UpdatedAt, now).SetProperty(o => o.UpdatedBy, user), cancellationToken);
    }
}
