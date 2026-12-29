using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>What an open document holds of a product in its areas, and what of it goes back to a shelf (T2-09, K1).</summary>
internal readonly record struct HeldGoods(decimal Held, decimal InOutgoing, decimal PutBack)
{
    /// <summary>What of it the customer still gets.</summary>
    public decimal Deliverable => Held - PutBack;
}

/// <summary>Reads what lies in the areas of documents and is not wanted any more. Nothing of it is stored; the rule is <see cref="OrderRules.PutBack"/>.</summary>
internal static class OrderPutBack
{
    /// <summary>The goods <paramref name="orders"/> hold, per document and product; a reservation wants all of them. A fixed number of queries.</summary>
    public static async Task<Dictionary<(Guid OrderId, Guid ProductId), HeldGoods>> ReadAsync(
        InventoryDbContext db, IReadOnlyCollection<CustomerOrder> orders, CancellationToken cancellationToken)
    {
        if (orders.Count == 0)
        {
            return [];
        }

        var byId = orders.ToDictionary(o => o.Id);
        var goods = await OrderGoods.ReadAsync(db, byId.Keys, cancellationToken);
        var quantities = new Dictionary<(Guid, Guid), decimal?>();
        foreach (var chunk in orders.Where(o => o.Type == CustomerOrderType.Order).Select(o => o.Id).Chunk(1000))
        {
            foreach (var line in await db.OrderLines.AsNoTracking().Where(l => chunk.Contains(l.OrderId))
                .Select(l => new { l.OrderId, l.ProductId, l.Quantity }).ToListAsync(cancellationToken))
            {
                quantities[(line.OrderId, line.ProductId)] = line.Quantity;
            }
        }

        return goods.Where(g => g.Value.Held > 0).ToDictionary(g => g.Key, g =>
        {
            var order = byId[g.Key.OrderId];
            return new HeldGoods(g.Value.Held, g.Value.InOutgoing, order.Type == CustomerOrderType.Reservation ? 0m
                : OrderRules.PutBack(quantities.GetValueOrDefault(g.Key), g.Value.Delivered, g.Value.Held, order.CancelledAt is not null));
        });
    }
}
