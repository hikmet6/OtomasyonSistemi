using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Stock;

/// <summary>
/// The allocation step of a posting (T2-03, K9, K10). At every commit what is allocated of a product at a location is at
/// most its Raf + Gelenler: a movement that would leave less is refused, or cuts the orders' allocation, by its kind.
/// </summary>
internal sealed partial class StockPosting
{
    public const string OverrideMessage = "Tahsisli malı kullanma yetkiniz yok.";

    /// <summary>The allocation rows this attempt holds, with what is allocated of each product as the step changes it.</summary>
    private sealed class HeldAllocations(Dictionary<Guid, decimal> allocated)
    {
        public Dictionary<Guid, decimal> Allocated { get; } = allocated;

        /// <summary>Whether an order's allocation or waiting changed, so the order screens must read again.</summary>
        public bool Changed { get; set; }

        /// <summary>What the movement takes of each product out of Raf + Gelenler (what it puts back is negative).</summary>
        public Dictionary<Guid, decimal> Taken { get; } = [];

        /// <summary>What each bin of the movement is.</summary>
        public Dictionary<Guid, BinKind> Kinds { get; } = [];

        /// <summary>Whether goods in this bin count as available: a shelf or Gelenler.</summary>
        public bool IsAvailable(Guid? binId) => binId is { } id && Kinds.GetValueOrDefault(id, BinKind.InTransit) is BinKind.Shelf or BinKind.Incoming;
    }

    /// <summary>
    /// Locks the allocation rows before the posting plans, so it plans on the stock it will find (K9): the products it may
    /// take from shelves or Gelenler and, for a movement under a customer order, those of the movement and of the order.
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

        return new HeldAllocations(await AllocationStore.LockAsync(db, context.BranchId, products, cancellationToken));
    }

    /// <summary>
    /// Reads what is allocated again after the document step of a posting under an order: a cancellation or a smaller
    /// quantity frees goods in that step, and the check must hold the movement against what is left.
    /// </summary>
    private async Task RefreshAsync(HeldAllocations held, MovementHeader header, PostingContext context, CancellationToken cancellationToken)
    {
        if (CustomerOrderService.IsOrder(header.Document.Kind) && held.Allocated.Count > 0)
        {
            foreach (var (productId, allocated) in await AllocationStore.ReadAsync(db, context.BranchId, held.Allocated.Keys, cancellationToken))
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
            foreach (var (productId, allocated) in await AllocationStore.LockAsync(db, context.BranchId, missed, cancellationToken))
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
        HeldAllocations held, StockMovement movement, PostingContext context, MovementHeader header, PostingActor actor,
        IReadOnlyList<PlannedLine> lines, CancellationToken cancellationToken)
    {
        if (await SettleOrderAsync(held, movement, context, actor, cancellationToken) is { } beyond)
        {
            return beyond;
        }

        // Only an allocated product can be short; with none, a posting reads nothing more.
        var watched = held.Allocated.Where(a => a.Value > 0).Select(a => a.Key).ToList();
        if (watched.Count > 0)
        {
            var stock = await AllocationStore.StockAsync(db, context.BranchId, watched, cancellationToken);
            var trims = header.OverrideAllocation || MovementRules.PolicyFor(movement.Kind) == AllocationPolicy.Trim;
            var cuts = new List<(Guid ProductId, AllocationCut Cut)>();
            foreach (var productId in watched.Order())
            {
                var shortage = held.Allocated[productId] - stock[productId];
                if (shortage <= 0)
                {
                    continue;
                }

                var shares = await SharesAsync(context.BranchId, productId, cancellationToken);
                if (!trims && held.Taken.GetValueOrDefault(productId) > 0)
                {
                    return Allocated(held, lines, productId, shortage, shares);
                }

                cuts.AddRange(AllocationTrim.Cut(shares, shortage).Select(cut => (productId, cut)));
            }

            await TrimAsync(held, cuts, movement, context, actor, cancellationToken);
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
            Orders = [.. shares.OrderBy(s => s.Code, StringComparer.Ordinal).Select(s => new AllocatedOrder(s.OrderId, s.Code, s.Allocated))],
        };
    }

    /// <summary>The open orders that have goods of the product allocated at the location.</summary>
    private Task<List<AllocationShare>> SharesAsync(Guid branchId, Guid productId, CancellationToken cancellationToken) =>
        (from l in db.OrderLines.AsNoTracking()
         join o in db.CustomerOrders on l.OrderId equals o.Id
         where l.ProductId == productId && l.Quantity != null && l.AllocatedQuantity > 0 && o.BranchId == branchId
         select new AllocationShare(o.Id, o.Code, o.Priority, o.DeliveryDate, o.CreatedAt, l.AllocatedQuantity))
        .ToListAsync(cancellationToken);

    /// <summary>Cuts the shares down: the headers first, in id order (their version moves on, so an open form is told), then the lines, the totals and the history.</summary>
    private async Task TrimAsync(
        HeldAllocations held, List<(Guid ProductId, AllocationCut Cut)> cuts, StockMovement movement, PostingContext context, PostingActor actor,
        CancellationToken cancellationToken)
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
            await SetAllocatedAsync(held, context.BranchId, cut.Share.OrderId, productId, cut.Share.Allocated, cut.Left, actor, cancellationToken);
            db.OrderEvents.Add(OrderHistory.Entry(
                movement.CompanyId, cut.Share.OrderId, OrderEventKind.AllocationTrimmed, actor.UserId, clock.GetUtcNow(),
                productId, cut.Share.Allocated, cut.Left, movement.Id));
        }
    }

    /// <summary>
    /// Brings a Sipariş into step with a movement under it (K10.1, K14, K15): goods back on the shelves are allocated to it
    /// again, those of an undone delivery straight from a shelf too (T2-04, K18), goods it took from them use its allocation up, goods that came back to a cancelled order open it again, and it
    /// is open or closed by <see cref="OrderClosure"/>. A reservation has nothing to settle: its state is its balance.
    /// Undoing a movement is refused when the order would have to want more than it did when that movement was written.
    /// </summary>
    private async Task<PostingFailure?> SettleOrderAsync(
        HeldAllocations held, StockMovement movement, PostingContext context, PostingActor actor, CancellationToken cancellationToken)
    {
        if (!CustomerOrderService.IsOrder(movement.DocumentKind)
            || await AllocationStore.LockOrderAsync(db, movement.DocumentId, cancellationToken) is not { Type: CustomerOrderType.Order } order)
        {
            return null;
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

        var closure = new List<ClosureLine>(rows.Count);
        var nextLine = rows.Values.Select(l => l.LineNo).DefaultIfEmpty(0).Max();
        foreach (var productId in rows.Keys.Union(goods.Keys).Order())
        {
            var row = rows.GetValueOrDefault(productId);
            var (delivered, there) = (goods.GetValueOrDefault(productId).Delivered, goods.GetValueOrDefault(productId).Held);
            var quantity = row?.Quantity ?? 0m;
            if (delivered + there > quantity)
            {
                // Goods an undone return brought back after the quantity was lowered, or to a product the order no longer had:
                // the order wants at least what it holds, but never more than when those goods went back (E-1): the rest was
                // given to it another way since, and would be given twice. (A posting forward is held to the quantity by OrderTake.)
                if (original is not null
                    && await RefusedRaiseAsync(order.Id, productId, original, quantity, delivered + there, cancellationToken) is { } refusal)
                {
                    return new PostingFailure(
                        PostingFailureCode.Conflict, refusal, movement.Lines.Select((l, i) => (l.ProductId, Index: i)).First(l => l.ProductId == productId).Index);
                }

                (var before, quantity) = (row?.Quantity, delivered + there);
                await RaiseAsync(order.Id, row, productId, quantity, ++nextLine, actor, now, cancellationToken);
                db.OrderEvents.Add(OrderHistory.Entry(
                    movement.CompanyId, order.Id, OrderEventKind.QuantityChanged, actor.UserId, now, productId, before, quantity, movement.Id));
                held.Changed = true;
            }

            var current = row?.AllocatedQuantity ?? 0m;
            var settled = OrderRules.Settle(
                current, returned.GetValueOrDefault(productId), taken.GetValueOrDefault(productId), quantity, delivered, there, cancelled,
                goods.GetValueOrDefault(productId).Coming);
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
        // the document held and had been given then, which is all a reservation has to say.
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

    private Task TouchAsync(Guid orderId, PostingActor actor, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var user = (Guid?)actor.UserId;
        return db.CustomerOrders.Where(o => o.Id == orderId).ExecuteUpdateAsync(
            set => set.SetProperty(o => o.UpdatedAt, now).SetProperty(o => o.UpdatedBy, user), cancellationToken);
    }
}
