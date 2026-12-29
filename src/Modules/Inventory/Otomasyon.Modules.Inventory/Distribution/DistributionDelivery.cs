using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.Modules.Inventory.Distribution;

/// <summary>
/// Holds a delivery that names its distribution list ("Seçilenleri teslim et", T2-09, K8) against what the list has left, inside
/// the posting. More of a product may lie ready than the list has, so without it a second device would give out the same paper twice.
/// </summary>
internal static class DistributionDelivery
{
    public const string NotOnListMessage = "Bu sipariş açık bir dağıtım listesinde değil; liste kapanmış olabilir. Listeyi yenileyin.";

    /// <summary>
    /// Runs under the allocation rows of the order's products and the order's own row, which every delivery of the order takes: what an
    /// earlier one gave is committed and read here.
    /// It is a plain read and no lock of the list, whose row comes last in the lock order, after the movement (<see cref="Orders.AllocationStore"/>).
    /// So "Listeyi kapat" may still come between this look and the slip: the goods are given out all the same, once, and the slip
    /// is one of after the closing.
    /// </summary>
    public static async Task<PostingFailure?> CheckAsync(
        InventoryDbContext db, Guid listId, Guid orderId, IEnumerable<(Guid ProductId, decimal Quantity)> given, Func<Guid, string> nameOf,
        CancellationToken cancellationToken)
    {
        var list = await db.DistributionLists.AsNoTracking().SingleOrDefaultAsync(l => l.Id == listId && l.ClosedAt == null, cancellationToken);
        if (list is null || (await DistributionProgress.ReadAsync(db, [list], cancellationToken))[listId].SingleOrDefault(o => o.OrderId == orderId) is not { } order)
        {
            return new PostingFailure(PostingFailureCode.Conflict, NotOnListMessage);
        }

        foreach (var product in given.GroupBy(l => l.ProductId, l => l.Quantity))
        {
            var line = order.Lines.SingleOrDefault(l => l.ProductId == product.Key);
            var left = line is null ? 0m : Math.Max(0m, line.Quantity - order.Delivered.GetValueOrDefault(product.Key));
            if (product.Sum() > left)
            {
                return new PostingFailure(PostingFailureCode.Conflict, $"{nameOf(product.Key)}: " + (
                    line is null ? "bu listede yok."
                    : left == 0 ? "listedeki mal teslim edildi."
                    : $"listede {Amount(left)} kaldı, {Amount(product.Sum())} istendi.") + " Miktara yeniden bakın.");
            }
        }

        return null;
    }

    private static string Amount(decimal quantity) => quantity.ToString("0.###", CultureInfo.GetCultureInfo("tr-TR"));
}
