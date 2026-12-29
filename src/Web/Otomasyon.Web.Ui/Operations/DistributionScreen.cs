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

    /// <summary>What a page left before the answer says elsewhere.</summary>
    public const string LostMaking = "Dağıtım listesi için yanıt gelmedi; yapılmış olabilir. Dağıtım Listeleri sayfasına bakın.";

    public static string RefusedMaking(string reason) => $"Dağıtım listesi yapılmadı: {reason}";

    public static string Made(string code) => $"{code} dağıtım listesi yapıldı.";

    public static readonly string TooMany = $"Bir listeye en çok {DistributionListLimits.MaxOrders} sipariş girer.";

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

    /// <summary>The question before a list is closed: what was not delivered stays where it is.</summary>
    public static string CloseQuestion(DistributionListDetail list)
    {
        var left = list.Orders.Count(o => o.State != DistributionState.Cancelled && HasUndelivered(o));
        return $"{list.Header.Code} kapatılsın mı? "
            + (left > 0 ? $"{left} siparişin teslim edilmeyen malı Gidecekler'de kalır ve başka bir listeye konabilir. " : string.Empty)
            + "Kapatılan liste yeniden açılmaz.";
    }

    /// <summary>What a delivery whose answer was lost says once its window is gone.</summary>
    public static string LostDelivery(string code) => $"{code} · Teslim için yanıt gelmedi; kaydedilmiş olabilir. Vermeden önce siparişin teslim fişlerine bakın.";

    public static string RefusedDelivery(string code, string reason) => $"{code} · Teslim yazılmadı: {reason}";

    public static Color ColorOf(DistributionState state) => state switch
    {
        DistributionState.Delivered => Color.Success,
        DistributionState.Partly => Color.Warning,
        DistributionState.Cancelled => Color.Error,
        _ => Color.Default,
    };
}
