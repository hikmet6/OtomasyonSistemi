using MudBlazor;
using Otomasyon.Web.Ui.Navigation;

namespace Otomasyon.Desktop.Core.Tabs;

/// <summary>
/// The icon of every screen in two tones, the same on the home view, in the menu and on a tab: one finds a screen by it. At 40 px the
/// web's, which have one, are heavy blots, and two screens of a group share one there. Where the web's icon has no second tone this is another that says
/// the same.
/// </summary>
public static class DesktopIcons
{
    internal static IReadOnlyDictionary<string, string> ByScreen { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Stok
        ["urun-ara"] = Icons.Material.TwoTone.Pageview,
        ["raf-sorgula"] = Icons.Material.TwoTone.DocumentScanner,
        ["hizli-islem"] = Icons.Material.TwoTone.OfflineBolt,
        ["sayim"] = Icons.Material.TwoTone.FactCheck,
        ["sayim-farklar"] = Icons.Material.TwoTone.Difference,
        ["bulunamayanlar"] = Icons.Material.TwoTone.NotListedLocation,
        ["hareketler"] = Icons.Material.TwoTone.RestorePage,
        ["stok-durumu"] = Icons.Material.TwoTone.Assessment,
        ["raf-icerigi"] = Icons.Material.TwoTone.ViewList,
        ["min-maks-raporu"] = Icons.Material.TwoTone.SwapVerticalCircle,
        ["hareketsiz-stok"] = Icons.Material.TwoTone.HourglassBottom,
        ["acik-muhafaza"] = Icons.Material.TwoTone.Unarchive,
        ["alim-onerisi"] = Icons.Material.TwoTone.ShoppingCart,
        ["urun-kartlari"] = Icons.Material.TwoTone.QrCode,
        ["ana-kodlar"] = Icons.Material.TwoTone.Pin,

        // Depo işlemleri
        ["stok-giris"] = Icons.Material.TwoTone.AddBox,
        ["stok-cikis"] = Icons.Material.TwoTone.IndeterminateCheckBox,
        ["raf-tasi"] = Icons.Material.TwoTone.MoveDown,
        ["muhafaza-degistir"] = Icons.Material.TwoTone.Inventory2,
        ["hasarli"] = Icons.Material.TwoTone.BrokenImage,
        ["mal-kabul"] = Icons.Material.TwoTone.MoveToInbox,
        ["raflama-listeleri"] = Icons.Material.TwoTone.AllInbox,
        ["rafa-geri-al"] = Icons.Material.TwoTone.AssignmentReturn,
        ["toplama-listeleri"] = Icons.Material.TwoTone.ShoppingBasket,
        ["transferler"] = Icons.Material.TwoTone.SwapHorizontalCircle,
        ["ikmal"] = Icons.Material.TwoTone.AddBusiness,
        ["uyusmazliklar"] = Icons.Material.TwoTone.ReportProblem,

        // Müşteri
        ["ayrilanlar"] = Icons.Material.TwoTone.BookmarkAdded,
        ["gidecekler"] = Icons.Material.TwoTone.LocalShipping,
        ["dagitim"] = Icons.Material.TwoTone.Route,
        ["teslim-fisleri"] = Icons.Material.TwoTone.ReceiptLong,
        ["teklifler"] = Icons.Material.TwoTone.RequestQuote,
        ["cari-kartlar"] = Icons.Material.TwoTone.Business,
        ["musteri-urun"] = Icons.Material.TwoTone.PersonSearch,
        ["urun-musteri"] = Icons.Material.TwoTone.RecentActors,
        ["esdeger-satis"] = Icons.Material.TwoTone.Balance,
        ["suresi-dolan-ayirmalar"] = Icons.Material.TwoTone.EventBusy,

        // Eşdeğerlik
        ["ek-kod-sozlugu"] = Icons.Material.TwoTone.MenuBook,
        ["sinif-iliskileri"] = Icons.Material.TwoTone.Schema,
        ["ana-kod-esleri"] = Icons.Material.TwoTone.Compare,
        ["kart-istisnalari"] = Icons.Material.TwoTone.RuleFolder,
        ["esdeger-gruplari"] = Icons.Material.TwoTone.Workspaces,
        ["tanimsiz-ekler"] = Icons.Material.TwoTone.Help,

        // Tanımlar
        ["lokasyonlar"] = Icons.Material.TwoTone.Store,
        ["raflar"] = Icons.Material.TwoTone.ViewModule,
        ["muhafaza-durumlari"] = Icons.Material.TwoTone.Inventory,
        ["gerekceler"] = Icons.Material.TwoTone.SpeakerNotes,
        ["kategoriler"] = Icons.Material.TwoTone.AccountTree,
        ["kayis-profilleri"] = Icons.Material.TwoTone.SquareFoot,
        ["markalar"] = Icons.Material.TwoTone.Label,
        ["birimler"] = Icons.Material.TwoTone.Straighten,

        // Sistem
        ["excel"] = Icons.Material.TwoTone.UploadFile,
        ["kullanicilar"] = Icons.Material.TwoTone.People,
        ["kisisel-izinler"] = Icons.Material.TwoTone.PersonPin,
        ["roller"] = Icons.Material.TwoTone.Security,
        ["cihazlar"] = Icons.Material.TwoTone.Devices,
        ["zamanlanmis-isler"] = Icons.Material.TwoTone.Schedule,
        ["genel-kur"] = Icons.Material.TwoTone.PriceChange,
        ["firma-bilgileri"] = Icons.Material.TwoTone.CorporateFare,
        ["teklif-ayarlari"] = Icons.Material.TwoTone.SettingsApplications,
        ["bildirimler"] = Icons.Material.TwoTone.Notifications,
    };

    /// <summary>A screen that has none here yet keeps the web's icon: a matter of looks only, and a test names it.</summary>
    public static string For(ScreenEntry entry) => ByScreen.GetValueOrDefault(entry.Key, entry.Icon);
}
