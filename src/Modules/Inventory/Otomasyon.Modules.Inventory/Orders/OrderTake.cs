using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>A line of a movement under an order, in base units, and whether it takes goods from a shelf or Gelenler.</summary>
internal readonly record struct OrderTakeLine(Guid ProductId, decimal Quantity, bool FromShelf);

/// <summary>
/// Holds a movement that takes goods from the shelves for an order against what the order wants (T2-04, K7, K17), inside
/// the posting, under the order's lock. Without it the engine would raise the order's quantity to what it got: that is
/// meant for goods an undone return brings back, not for goods taken now.
/// </summary>
internal static class OrderTake
{
    /// <summary>
    /// Runs when the balances are written and the movement is not yet: what the order holds already counts this movement,
    /// what it was delivered does not, so <paramref name="delivers"/> adds the movement's own lines. Null when the order takes
    /// it. The order row stays locked for the rest of the posting.
    /// </summary>
    public static async Task<PostingFailure?> CheckAsync(
        InventoryDbContext db, Guid orderId, IReadOnlyList<OrderTakeLine> lines, bool delivers, CancellationToken cancellationToken)
    {
        if (await AllocationStore.LockOrderAsync(db, orderId, cancellationToken) is not { } order)
        {
            return PostingFailure.NotFound("reservation", CustomerOrderService.NotFoundMessage);
        }

        if (order.Type != CustomerOrderType.Order)
        {
            return PostingFailure.Invalid("reservation", CustomerOrderService.OrdersOnlyMessage);
        }

        if (order.ClosedAt is not null || order.CancelledAt is not null)
        {
            return new PostingFailure(PostingFailureCode.Conflict, CustomerOrderService.OrderClosedMessage);
        }

        var goods = await OrderGoods.ReadAsync(db, orderId, cancellationToken);
        var rows = await db.OrderLines.AsNoTracking().Where(l => l.OrderId == orderId).ToDictionaryAsync(l => l.ProductId, l => l.Quantity ?? 0m, cancellationToken);
        for (var i = 0; i < lines.Count; i++)
        {
            var (productId, _, fromShelf) = lines[i];
            if (!fromShelf || lines.Take(i).Any(l => l.FromShelf && l.ProductId == productId))
            {
                continue;
            }

            if (rows.GetValueOrDefault(productId) is not (> 0m and var wanted))
            {
                return PostingFailure.Invalid(PostingFailure.LineField(i, "productId"), CustomerOrderService.NotInOrderMessage, i);
            }

            var there = goods.GetValueOrDefault(productId);
            // What is to come from another location is not given from the shelf too (T2-08, K4).
            var over = there.Delivered + there.Held + there.Coming + (delivers ? lines.Where(l => l.ProductId == productId).Sum(l => l.Quantity) : 0m) - wanted;
            if (over > 0)
            {
                var asked = lines.Where(l => l.FromShelf && l.ProductId == productId).Sum(l => l.Quantity);
                return new PostingFailure(
                    PostingFailureCode.Conflict, there.Coming > 0 ? OrderRules.OverComingMessage(there.Coming) : OrderRules.OverOrderMessage,
                    i, PostingFailure.LineField(i, "quantity"), Math.Max(0m, asked - over));
            }
        }

        return null;
    }
}
