using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>Who changes an order under which form: the first entry of the history keeps the form's key and the hash of its body (K16).</summary>
internal sealed record OrderForm(Guid UserId, DateTimeOffset At, string Key, byte[] Hash, Guid? MovementId = null);

/// <summary>
/// An order as one transaction changes it (T2-03): its header, lines and goods, and the stock and the total allocation of
/// its products, all read after the allocation rows and the header were locked (K9), so nobody else changes them. Every
/// change of an allocation moves the line and the product's total together and leaves an entry in the history. Used by the
/// operations without a movement and as the document step of a posting alike.
/// </summary>
internal sealed class OrderWork
{
    private readonly InventoryDbContext db;
    private readonly OrderForm form;
    private readonly Dictionary<Guid, CustomerOrderLine> lines;
    private readonly Dictionary<Guid, ProductGoods> goods;
    private readonly Dictionary<Guid, decimal> stock;
    private readonly Dictionary<Guid, decimal> allocated;
    private readonly Dictionary<Guid, decimal> changes = [];
    private int entries;

    private OrderWork(
        InventoryDbContext db, OrderForm form, CustomerOrder order, Dictionary<Guid, CustomerOrderLine> lines, Dictionary<Guid, ProductGoods> goods,
        Dictionary<Guid, decimal> stock, Dictionary<Guid, decimal> allocated)
    {
        (this.db, this.form, Order, this.lines, this.goods, this.stock, this.allocated) = (db, form, order, lines, goods, stock, allocated);
    }

    public CustomerOrder Order { get; }

    /// <summary>Whether anything was written into the history yet.</summary>
    public bool HasEntries => entries > 0;

    /// <summary>The lines by product; one may only keep the price of a reservation's product.</summary>
    public IReadOnlyDictionary<Guid, CustomerOrderLine> Lines => lines;

    public IReadOnlyDictionary<Guid, ProductGoods> Goods => goods;

    /// <summary>
    /// The order with its lines and the state of its products and of <paramref name="products"/>. The header must be
    /// locked (<see cref="AllocationStore.LockOrderAsync"/>) or new.
    /// </summary>
    public static async Task<OrderWork> LoadAsync(
        InventoryDbContext db, CustomerOrder order, OrderForm form, IEnumerable<Guid> products, bool isNew, CancellationToken cancellationToken)
    {
        if (isNew)
        {
            db.CustomerOrders.Add(order);
        }
        else
        {
            db.CustomerOrders.Attach(order);
        }

        var lines = isNew ? [] : await db.OrderLines.Where(l => l.OrderId == order.Id).ToDictionaryAsync(l => l.ProductId, cancellationToken);
        var goods = isNew ? [] : await OrderGoods.ReadAsync(db, order.Id, cancellationToken);
        var ids = lines.Keys.Union(goods.Keys).Union(products).ToList();
        return new OrderWork(
            db, form, order, lines, goods,
            await AllocationStore.StockAsync(db, order.BranchId, ids, cancellationToken),
            await AllocationStore.ReadAsync(db, order.BranchId, ids, cancellationToken));
    }

    public decimal Free(Guid productId) => OrderRules.Free(stock[productId], allocated[productId]);

    /// <summary>What of the product is delivered or lies in the order's areas; more than the order wants when it was lowered (T2-09).</summary>
    public decimal Bound(Guid productId)
    {
        var there = goods.GetValueOrDefault(productId);
        return there.Delivered + there.Held;
    }

    /// <summary>What the order wants of the product less what it got and holds: from the shelf, from elsewhere, or waiting.</summary>
    public decimal Needs(Guid productId) => Math.Max(0m, (lines.GetValueOrDefault(productId)?.Quantity ?? 0m) - Bound(productId));

    public decimal Waiting(Guid productId)
    {
        var there = goods.GetValueOrDefault(productId);
        return lines.GetValueOrDefault(productId) is { } line
            ? OrderRules.Waiting(line.Quantity, there.Delivered, there.Held, line.AllocatedQuantity, there.Coming)
            : 0m;
    }

    /// <summary>The product's line, opened when there is none.</summary>
    public CustomerOrderLine LineOf(Guid productId)
    {
        if (!lines.TryGetValue(productId, out var line))
        {
            line = new CustomerOrderLine
            {
                Id = Guid.CreateVersion7(),
                OrderId = Order.Id,
                LineNo = lines.Values.Select(l => l.LineNo).DefaultIfEmpty(0).Max() + 1,
                ProductId = productId,
            };
            lines.Add(productId, line);
            db.OrderLines.Add(line);
        }

        return line;
    }

    /// <summary>Allocates to the line what is free of what it waits for: first come, first served (K11). Returns how much.</summary>
    public decimal Allocate(Guid productId)
    {
        var given = OrderRules.ToAllocate(Waiting(productId), Free(productId));
        if (given > 0)
        {
            Change(productId, lines[productId].AllocatedQuantity + given, OrderEventKind.Allocated);
        }

        return given;
    }

    /// <summary>Frees what the line has allocated above <paramref name="most"/>.</summary>
    public void Release(Guid productId, decimal most)
    {
        if (lines.TryGetValue(productId, out var line) && line.AllocatedQuantity > most)
        {
            Change(productId, most, OrderEventKind.AllocationReleased);
        }
    }

    public void Record(OrderEventKind kind, Guid? productId = null, decimal? previous = null, decimal? quantity = null, string? note = null)
    {
        // The first entry carries the form's key; one tick apart, so the history keeps the order they were made in.
        var first = entries == 0;
        db.OrderEvents.Add(OrderHistory.Entry(
            Order.CompanyId, Order.Id, kind, form.UserId, form.At.AddTicks(entries++), productId, previous, quantity, form.MovementId, note,
            first ? form.Key : null, first ? form.Hash : null));
    }

    /// <summary>
    /// Saves the change: the header (always, so its version moves on), the lines, the history and the totals. Without a
    /// movement the order is also opened or closed here (K15); with one the posting settles it afterwards.
    /// </summary>
    public async Task SaveAsync(bool settle, CancellationToken cancellationToken)
    {
        if (settle && Order.Type == CustomerOrderType.Order)
        {
            var closed = OrderClosure.IsClosed(
                Order.CancelledAt is not null,
                [.. lines.Keys.Union(goods.Keys)
                    .Select(p => (Quantity: lines.GetValueOrDefault(p)?.Quantity, There: goods.GetValueOrDefault(p)))
                    .Where(l => l.Quantity is not null || l.There.Held > 0)
                    .Select(l => new ClosureLine(l.Quantity ?? 0m, l.There.Delivered, l.There.Held))]);
            Order.ClosedAt = closed ? Order.ClosedAt ?? form.At : null;
        }

        if (db.Entry(Order).State != EntityState.Added)
        {
            db.Entry(Order).Property(o => o.UpdatedAt).CurrentValue = form.At;
            db.Entry(Order).Property(o => o.UpdatedAt).IsModified = true;
        }

        await db.SaveChangesAsync(cancellationToken);
        if (Order.CancelledAt == form.At)
        {
            // Nothing is picked for a cancelled order (T2-04, K19); its list's row comes after the header in the lock order.
            await PickSources.CloseListsAsync(db, Order.Document, form.At, cancellationToken);
        }

        foreach (var (productId, change) in changes.OrderBy(c => c.Key))
        {
            await AllocationStore.AddAsync(db, Order.BranchId, productId, change, cancellationToken);
        }
    }

    private void Change(Guid productId, decimal wanted, OrderEventKind kind)
    {
        var line = lines[productId];
        var change = wanted - line.AllocatedQuantity;
        Record(kind, productId, line.AllocatedQuantity, wanted);
        line.AllocatedQuantity = wanted;
        allocated[productId] += change;
        changes[productId] = changes.GetValueOrDefault(productId) + change;
    }
}
