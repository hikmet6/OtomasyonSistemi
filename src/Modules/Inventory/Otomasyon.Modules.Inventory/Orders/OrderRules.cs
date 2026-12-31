using System.Globalization;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Inventory.Orders;

/// <summary>
/// The arithmetic of customer orders and their allocation (T2-03), without a database. Per product and location,
/// Satılabilir = Raf + Gelenler - allocated, and allocated never exceeds Raf + Gelenler. Per line, what waits is what is
/// wanted less what is delivered, held (Ayrılanlar and Gidecekler), allocated and to come from another location (Bağlı, T2-08).
/// </summary>
internal static class OrderRules
{
    public const string NotFoundMessage = "Sipariş ya da ayırma bulunamadı.";

    public const string OrderClosedMessage = "Bu sipariş kapandı.";

    public const string OrdersOnlyMessage = "Bu işlem yalnız siparişte yapılır; ayırmayı önce siparişe dönüştürün.";

    public const string NotInOrderMessage = "Bu ürün bu siparişte yok.";

    public const string PutBackChangedMessage = "Sipariş değişti; liste yenilendi, miktara yeniden bakın.";

    public const string PastDeliveryMessage = "Teslim tarihi geçmiş bir gün olamaz.";

    public const string FarDeliveryMessage = "Teslim tarihi en çok bir yıl sonrası olabilir.";

    public const string OverOrderMessage = "Siparişin istediğinden fazlası verilemez; önce sipariş miktarını artırın.";

    /// <summary>Why nothing more is given to an order that would take it if goods were not <paramref name="coming"/> for it (T2-08, K4).</summary>
    public static string OverComingMessage(decimal coming) =>
        $"Siparişin istediğinden fazlası verilemez: bu üründen {coming.ToString("0.###", CultureInfo.GetCultureInfo("tr-TR"))} başka lokasyondan geliyor.";

    /// <summary>What nobody has allocated yet of the goods on shelves and in Gelenler.</summary>
    public static decimal Free(decimal stock, decimal allocated) => AvailableStock.Of(stock, allocated);

    /// <summary>What an order line still waits for; a line of a reservation has no quantity and never waits.</summary>
    public static decimal Waiting(decimal? quantity, decimal delivered, decimal held, decimal allocated, decimal coming = 0m) =>
        quantity is { } wanted ? Math.Max(0m, wanted - delivered - held - allocated - coming) : 0m;

    /// <summary>
    /// What an order may still take of a product, from a shelf or into its areas (T2-04, K7, K17): what it wants less what it
    /// got and holds and what is <paramref name="coming"/> for it: that is not taken from the shelf a second time (T2-08, K4). A
    /// reservation takes nothing this way, nor does a cancelled order.
    /// </summary>
    public static decimal Takeable(decimal? quantity, decimal delivered, decimal held, bool cancelled, decimal coming = 0m) =>
        quantity is { } wanted && !cancelled ? Math.Max(0m, wanted - delivered - held - coming) : 0m;

    /// <summary>
    /// What of the goods an order holds in its areas the customer does not get, so that they go back to a shelf ("Rafa geri
    /// alınacak", T2-09, K1): all of them once it is cancelled, else what is over of what it still wants. Of a product the order
    /// does not have (<paramref name="quantity"/> null) that is all of it. The one place of this rule; a reservation is not asked.
    /// </summary>
    public static decimal PutBack(decimal? quantity, decimal delivered, decimal held, bool cancelled) =>
        cancelled ? held : Math.Max(0m, held - Math.Max(0m, (quantity ?? 0m) - delivered));

    /// <summary>
    /// Whether goods a reversal of <paramref name="undone"/> puts into <paramref name="to"/> are the order's again though no
    /// area of it held them (T2-04, K18): a delivery straight from a shelf that is undone, like one of picked goods.
    /// </summary>
    public static bool UndoneDeliveryReturns(MovementKind? undone, BinKind to) =>
        undone == MovementKind.Deliver && to is (BinKind.Shelf or BinKind.Incoming);

    /// <summary>What a waiting line takes of the free goods: first come, first served (K11).</summary>
    public static decimal ToAllocate(decimal waiting, decimal free) => Math.Max(0m, Math.Min(waiting, free));

    /// <summary>
    /// A line's allocation after a posting under its order (K10.1): goods the order had set aside that went back to a shelf
    /// (<paramref name="returned"/>) are allocated to it again; goods it took from a shelf or Gelenler
    /// (<paramref name="taken"/>) use its allocation up, so they do not lower Satılabilir twice; and it never holds more
    /// than is still wanted and not <paramref name="coming"/> from elsewhere.
    /// </summary>
    public static decimal Settle(
        decimal allocated, decimal returned, decimal taken, decimal quantity, decimal delivered, decimal held, bool cancelled, decimal coming = 0m) =>
        cancelled ? 0m : Math.Min(Math.Max(0m, allocated + returned - taken), Math.Max(0m, quantity - delivered - held - coming));

    /// <summary>Null for no date or one from today to a year ahead.</summary>
    public static string? CheckDeliveryDate(DateOnly? delivery, DateOnly today) =>
        delivery is not { } day ? null
        : day < today ? PastDeliveryMessage
        : day > today.AddDays(OrderLimits.MaxDeliveryDays) ? FarDeliveryMessage
        : null;

    public static string CodeFor(long number) => string.Create(CultureInfo.InvariantCulture, $"MS-{number:D6}");
}

/// <summary>What the closing of an order looks at per line.</summary>
internal readonly record struct ClosureLine(decimal Quantity, decimal Delivered, decimal Held);

/// <summary>
/// When a Sipariş is closed (K15): cancelled with no goods left in its areas, or every line delivered in full with none
/// left there; until then the goods nobody wants any more keep it open (T2-09). Written only by the engine's settling and the order service; a reservation closes by its balance alone.
/// </summary>
internal static class OrderClosure
{
    public static bool IsClosed(bool cancelled, IReadOnlyCollection<ClosureLine> lines) =>
        cancelled
            ? lines.All(l => l.Held <= 0)
            : lines.Count > 0 && lines.All(l => l.Delivered >= l.Quantity && l.Held <= 0);
}

/// <summary>
/// What one open order has allocated of a product at a location, with what trimming orders it by: on its own line, or through
/// <see cref="TransferId"/>, a transfer that fetches it from there and whose <see cref="Code"/> it goes by (T2-08).
/// </summary>
internal sealed record AllocationShare(
    Guid OrderId, string Code, OrderPriority Priority, DateOnly? DeliveryDate, DateTimeOffset CreatedAt, decimal Allocated)
{
    public Guid? TransferId { get; init; }

    /// <summary>Where the order is, when a transfer fetches for it.</summary>
    public Guid? OrderBranchId { get; init; }
}

/// <summary>A share cut down to <see cref="Left"/>.</summary>
internal sealed record AllocationCut(AllocationShare Share, decimal Left);

/// <summary>
/// Whose allocation gives way when goods leave that were allocated (K10): Normal before Acil, then the furthest delivery
/// date (none is the furthest), then the newest order.
/// </summary>
internal static class AllocationTrim
{
    public static IEnumerable<AllocationShare> Order(IEnumerable<AllocationShare> shares) =>
        shares.OrderBy(s => s.Priority)
            .ThenByDescending(s => s.DeliveryDate ?? DateOnly.MaxValue)
            .ThenByDescending(s => s.CreatedAt)
            .ThenByDescending(s => s.OrderId)
            // Two transfers of one order: the newer one.
            .ThenByDescending(s => s.Code, StringComparer.Ordinal);

    public static List<AllocationCut> Cut(IEnumerable<AllocationShare> shares, decimal shortage)
    {
        var cuts = new List<AllocationCut>();
        foreach (var share in Order(shares))
        {
            if (shortage <= 0)
            {
                break;
            }

            var cut = Math.Min(share.Allocated, shortage);
            if (cut > 0)
            {
                cuts.Add(new AllocationCut(share, share.Allocated - cut));
                shortage -= cut;
            }
        }

        return cuts;
    }
}
