using MudBlazor;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Web.Ui.Search;

namespace Otomasyon.Web.Ui.Operations;

/// <summary>What the distribution list screens write and decide (T2-09, K7, K8).</summary>
public static class DistributionScreen
{
    public const string Make = "Dağıtım listesi yap";

    public const string DeliverChosen = "Seçilenleri teslim et";

    public const string Close = "Listeyi kapat";

    public const string ChangeQuantity = "Miktarı değiştir";

    public const string NoAddressRight = "Adres için cari detay izni gerekir";

    public const string NoAddress = "Adres yok";

    public const string AddressUnread = "Adres okunamadı; sayfayı yenileyin";

    /// <summary>Beside the box of an order of another location than the orders chosen.</summary>
    public const string OneLocation = "Bir listeye tek lokasyonun siparişleri girer.";

    /// <summary>The filter of the closed lists; a list itself says "Kapandı".</summary>
    public const string ClosedLists = "Kapalı";

    /// <summary>On a card whose changed quantities cannot be given any more, while another product of the order can.</summary>
    public const string NothingLeftOfQuantity = "Verilecek mal kalmadı; miktarı değiştirin.";

    /// <summary>What a page left before the answer says elsewhere.</summary>
    public const string LostMaking = "Dağıtım listesi için yanıt gelmedi; yapılmış olabilir. Dağıtım Listeleri sayfasına bakın.";

    public static string RefusedMaking(string reason) => $"Dağıtım listesi yapılmadı: {reason}";

    public static string Made(string code) => $"{code} dağıtım listesi yapıldı.";

    public static readonly string TooMany = $"Bir listeye en çok {DistributionListLimits.MaxOrders} sipariş girer.";

    public static string TakeOut(string code) => $"{code} seçimden çıkar";

    /// <summary>What was chosen for a list and cannot go on one any more.</summary>
    public static string Dropped(IReadOnlyCollection<string> codes) => $"{string.Join(", ", codes)} artık listeye konamaz; seçimden çıkarıldı.";

    /// <summary>Above the paper, for who prints it.</summary>
    public static string AddressesUnread(int orders) => $"{orders} siparişin adresi okunamadı; yazdırmadan önce sayfayı yenileyin.";

    public static string Address(Guid id) => $"/dagitim/{id}";

    public static string PrintAddress(Guid id) => $"/dagitim/{id}/yazdir";

    /// <summary>Why the goods of an order cannot be given from the list now; null when some of them can.</summary>
    public static string? NothingToGive(DistributionOrder order) =>
        order.State == DistributionState.Cancelled ? "Sipariş iptal edildi; malı rafa geri alınacak."
        : order.Goods.All(g => g.Deliverable <= 0) ? "Bu siparişin listedeki malından teslim edilecek kalmadı; siparişe bakın."
        : null;

    /// <summary>Whether something the list has of the order was not given yet.</summary>
    public static bool HasUndelivered(DistributionOrder order) => order.Goods.Any(g => g.Delivered < g.Quantity);

    /// <summary>"5 Adet", and what was given of it when that is something: "5 Adet · 2 teslim edildi".</summary>
    public static string GoodsText(DistributionGoods goods) =>
        $"{SearchNames.Number(goods.Quantity)} {goods.BaseUnitName}"
        + (goods.Delivered > 0 ? $" · {SearchNames.Number(goods.Delivered)} teslim edildi" : string.Empty);

    /// <summary>
    /// The same on the paper, which may be printed again on the way: of an open list with less to give than it has left (the order was
    /// lowered or cancelled, the goods went another way), how much the driver gives now.
    /// </summary>
    public static string PaperText(DistributionGoods goods, bool isOpen) =>
        GoodsText(goods) + (isOpen && goods.Deliverable < goods.Quantity - goods.Delivered ? $" · şimdi verilecek: {SearchNames.Number(goods.Deliverable)}" : string.Empty);

    /// <summary>The question before a list is closed: what was not delivered stays where it is.</summary>
    public static string CloseQuestion(DistributionListDetail list)
    {
        var left = list.Orders.Count(o => o.Goods.Any(g => g.Deliverable > 0));
        return $"{list.Header.Code} kapatılsın mı? "
            + (left > 0 ? $"{left} siparişin teslim edilmeyen malı Gidecekler'de kalır ve başka bir listeye konabilir. " : string.Empty)
            + "Kapatılan liste yeniden açılmaz.";
    }

    /// <summary>What a delivery whose answer was lost says once its window is gone.</summary>
    public static string LostDelivery(string code) => $"{code} · Teslim için yanıt gelmedi; kaydedilmiş olabilir. Yeniden teslim yazmadan önce siparişin teslim fişlerine bakın.";

    /// <summary>What the page says when it is left before the window has sent every order.</summary>
    public static string NotReached(int orders) => $"{orders} sipariş teslim edilmedi; listede duruyor.";

    /// <summary>What became of many deliveries; an answer that is missing is neither.</summary>
    public static string Total(int given, int refused, int lost) => string.Join(", ", new[]
    {
        $"{given} teslim edildi", refused > 0 ? $"{refused} yazılmadı" : null, lost > 0 ? $"{lost} için yanıt gelmedi" : null,
    }.OfType<string>()) + ".";

    public static string RefusedDelivery(string code, string reason) => $"{code} · Teslim yazılmadı: {reason}";

    public static Color ColorOf(DistributionState state) => state switch
    {
        DistributionState.Delivered => Color.Success,
        DistributionState.Partly => Color.Warning,
        DistributionState.Cancelled => Color.Error,
        _ => Color.Default,
    };
}
