using MudBlazor;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Web.Ui.Crm;
using Otomasyon.Web.Ui.Inventory;
using Otomasyon.Web.Ui.Jobs;
using Otomasyon.Web.Ui.Layout;
using Otomasyon.Web.Ui.Notifications;
using Otomasyon.Web.Ui.Operations;
using Otomasyon.Web.Ui.Organization;
using Otomasyon.Web.Ui.Pending;
using Otomasyon.Web.Ui.Reports;

namespace Otomasyon.Web.Ui.Navigation;

/// <summary>The groups of the menu and the home tiles, in the plan's order (issue 16b, Çelişki 3).</summary>
public enum ScreenGroup
{
    Stok,
    DepoIslemleri,
    Musteri,
    Esdegerlik,
    Tanimlar,
    Sistem,
}

/// <summary>A screen, or a report: a report's star adds it to Favori Raporlar, a screen's to Favori Ekranlar.</summary>
public enum ScreenKind
{
    Screen,
    Report,
}

/// <summary>
/// One screen of the menu and of the home tiles. <see cref="Key"/> is its stable name: favorites are stored by it, so a
/// route may change without orphaning one. <see cref="Visible"/> is asked with the user's permission check
/// (<c>user.HasPermission</c>); it only hides, the API checks every request.
/// </summary>
public sealed record ScreenEntry(
    string Key, string Title, string Route, string Icon, ScreenGroup Group, ScreenKind Kind, Func<Func<string, bool>, bool> Visible);

/// <summary>
/// The one list of screens (issue 16b, K1): the menu, the home tiles, the top-bar screen search and the favorites read it,
/// so a new screen is added in one place. The visibility rules are 16a's menu rules moved here unchanged;
/// <c>ScreenCatalogTests</c> keeps the routes and the pages' permissions in step.
/// </summary>
public static class ScreenCatalog
{
    public static IReadOnlyList<ScreenEntry> All { get; } =
    [
        // Stok
        new("urun-ara", "Ürün Ara", "/urun-ara", Icons.Material.Filled.Search, ScreenGroup.Stok, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),
        new("raf-sorgula", "Raf Sorgula", "/raf-sorgula", Icons.Material.Filled.QrCodeScanner, ScreenGroup.Stok, ScreenKind.Screen, CanQueryBins),
        new("hizli-islem", "Hızlı İşlem", "/hizli-islem", Icons.Material.Filled.Bolt, ScreenGroup.Stok, ScreenKind.Screen, CanQuick),
        new("sayim", "Raf Sayımı", "/sayim", Icons.Material.Filled.Checklist, ScreenGroup.Stok, ScreenKind.Screen, CanCount),
        new("sayim-farklar", "Sayım Farkları", "/sayim/farklar", Icons.Material.Filled.Difference, ScreenGroup.Stok, ScreenKind.Report,
            has => CanOperate(has, InventoryPermissions.CountsDifferences)),
        new("bulunamayanlar", "Bulunamayanlar", "/sayim/bulunamayanlar", Icons.Material.Filled.SearchOff, ScreenGroup.Stok, ScreenKind.Report,
            has => CanOperate(has, InventoryPermissions.CountsDifferences)),
        new("hareketler", "Hareket Geçmişi", "/hareketler", Icons.Material.Filled.History, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.MovementsView)),
        new("stok-durumu", "Stok Durumu", "/stok-durumu", Icons.Material.Filled.Assessment, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.StockView)),
        new("raf-icerigi", "Raf İçeriği", "/raf-icerigi", Icons.Material.Filled.ViewList, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.StockView)),
        new("min-maks-raporu", ReplenishmentTexts.ReportTitle, "/min-maks-raporu", Icons.Material.Filled.Tune, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.StockView)),
        new("hareketsiz-stok", ReportTexts.IdleStockTitle, ReportTexts.IdleStockPath, Icons.Material.Filled.HourglassEmpty, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.StockView)),
        new("acik-muhafaza", ReportTexts.OpenPackagingTitle, ReportTexts.OpenPackagingPath, Icons.Material.Filled.Unarchive, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.StockView)),
        new("alim-onerisi", ReportTexts.PurchaseTitle, ReportTexts.PurchasePath, Icons.Material.Filled.AddShoppingCart, ScreenGroup.Stok, ScreenKind.Report,
            has => has(InventoryPermissions.PurchaseSuggestionView)),
        new("urun-kartlari", "Ürün Kartları", "/urun-kartlari", Icons.Material.Filled.QrCode2, ScreenGroup.Stok, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),
        new("ana-kodlar", "Ana Kodlar", "/ana-kodlar", Icons.Material.Filled.Tag, ScreenGroup.Stok, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),

        // Depo işlemleri
        new("stok-giris", "Stok Giriş", "/stok-giris", Icons.Material.Filled.Input, ScreenGroup.DepoIslemleri, ScreenKind.Screen, CanEnter),
        new("stok-cikis", "Stok Çıkış", "/stok-cikis", Icons.Material.Filled.Output, ScreenGroup.DepoIslemleri, ScreenKind.Screen, CanExit),
        new("raf-tasi", "Raf Taşı / Düzelt", "/raf-tasi", Icons.Material.Filled.MoveDown, ScreenGroup.DepoIslemleri, ScreenKind.Screen, CanMove),
        new("muhafaza-degistir", "Muhafaza Değiştir", "/muhafaza-degistir", Icons.Material.Filled.Inventory, ScreenGroup.DepoIslemleri,
            ScreenKind.Screen, CanChangeCondition),
        new("hasarli", "Hasarlı / Bozuk", "/hasarli", Icons.Material.Filled.BrokenImage, ScreenGroup.DepoIslemleri, ScreenKind.Screen, CanDamaged),
        new("mal-kabul", "Gelenler & Mal Kabul", "/mal-kabul", Icons.Material.Filled.MoveToInbox, ScreenGroup.DepoIslemleri, ScreenKind.Screen,
            has => has(InventoryPermissions.ReceivingView)),
        new("raflama-listeleri", "Raflama Listeleri", "/raflama", Icons.Material.Filled.AllInbox, ScreenGroup.DepoIslemleri, ScreenKind.Screen,
            has => has(PutawayPermissions.View)),
        new("rafa-geri-al", PutBackScreen.Title, "/rafa-geri-al", Icons.Material.Filled.Undo, ScreenGroup.DepoIslemleri, ScreenKind.Screen, has => CanPutBack(has)),
        new("toplama-listeleri", PickingTexts.Title, "/toplama", Icons.Material.Filled.ShoppingCartCheckout, ScreenGroup.DepoIslemleri, ScreenKind.Screen,
            has => has(PickListPermissions.View)),
        new("transferler", TransferTexts.Title, "/transferler", Icons.Material.Filled.SwapHoriz, ScreenGroup.DepoIslemleri, ScreenKind.Screen,
            has => has(TransferPermissions.View)),
        new("ikmal", ReplenishmentTexts.Title, "/ikmal", Icons.Material.Filled.MoveDown, ScreenGroup.DepoIslemleri, ScreenKind.Screen,
            has => has(TransferPermissions.Create) && has(InventoryPermissions.StockView)),
        new("uyusmazliklar", "Uyuşmazlıklar", "/uyusmazliklar", Icons.Material.Filled.ReportProblem, ScreenGroup.DepoIslemleri, ScreenKind.Report,
            has => has(InventoryPermissions.ReceivingView)),

        // Müşteri
        // The key is the reservation screen's of T1: favorites keep it (T2-03, K21).
        new("ayrilanlar", "Siparişler ve Ayırmalar", "/siparisler", Icons.Material.Filled.BookmarkAdded, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(InventoryPermissions.ReservationsView)),
        new("gidecekler", DeliveryTexts.Outgoing, "/gidecekler", Icons.Material.Filled.LocalShipping, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(InventoryPermissions.ReservationsView)),
        new("dagitim", DistributionListTexts.Title, "/dagitim", Icons.Material.Filled.Route, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(InventoryPermissions.ReservationsView)),
        new("teslim-fisleri", DeliveryTexts.Slips, "/teslim-fisleri", Icons.Material.Filled.ReceiptLong, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(DeliveryNotePermissions.View)),
        new("teklifler", QuoteListScreen.Title, QuoteListScreen.Path, Icons.Material.Filled.RequestQuote, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(CrmPermissions.QuotesView)),
        new("cari-kartlar", "Cari Kartlar", "/cari-kartlar", Icons.Material.Filled.Business, ScreenGroup.Musteri, ScreenKind.Screen,
            has => has(PartiesPermissions.PartiesView)),
        new("musteri-urun", ReportTexts.SalesByCustomerTitle, ReportTexts.SalesByCustomerPath, Icons.Material.Filled.PersonSearch, ScreenGroup.Musteri, ScreenKind.Report,
            has => has(InventoryPermissions.MovementsView)),
        new("urun-musteri", ReportTexts.SalesByProductTitle, ReportTexts.SalesByProductPath, Icons.Material.Filled.QueryStats, ScreenGroup.Musteri, ScreenKind.Report,
            has => has(InventoryPermissions.MovementsView)),
        new("esdeger-satis", ReportTexts.SaleGroupsTitle, ReportTexts.SaleGroupsPath, Icons.Material.Filled.JoinFull, ScreenGroup.Musteri, ScreenKind.Report,
            has => has(InventoryPermissions.MovementsView)),
        new("suresi-dolan-ayirmalar", ReportTexts.ExpiredReservationsTitle, ReportTexts.ExpiredReservationsPath, Icons.Material.Filled.EventBusy, ScreenGroup.Musteri,
            ScreenKind.Report, has => has(InventoryPermissions.ReservationsView)),

        // Eşdeğerlik
        new("ek-kod-sozlugu", "Ek Kod Sözlüğü", "/ek-kod-sozlugu", Icons.Material.Filled.MenuBook, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),
        new("sinif-iliskileri", "Sınıf İlişkileri", "/sinif-iliskileri", Icons.Material.Filled.Link, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),
        new("ana-kod-esleri", "Ana Kod Eşleri", "/ana-kod-esleri", Icons.Material.Filled.SyncAlt, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),
        new("kart-istisnalari", "Kart İstisnaları", "/kart-istisnalari", Icons.Material.Filled.RuleFolder, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),
        new("esdeger-gruplari", "Eşdeğer Grupları", "/esdeger-gruplari", Icons.Material.Filled.Workspaces, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),
        new("tanimsiz-ekler", "Tanımsız Ekler", "/tanimsiz-ekler", Icons.Material.Filled.HelpOutline, ScreenGroup.Esdegerlik, ScreenKind.Screen,
            has => has(CatalogPermissions.EquivalenceView)),

        // Tanımlar
        new("lokasyonlar", "Lokasyonlar", "/lokasyonlar", Icons.Material.Filled.Store, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(OrganizationPermissions.BranchesView)),
        new("raflar", "Raflar", "/raflar", Icons.Material.Filled.ViewModule, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(InventoryPermissions.BinsView)),
        new("muhafaza-durumlari", "Muhafaza Durumları", "/muhafaza-durumlari", Icons.Material.Filled.Inventory, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(InventoryPermissions.StockView)),
        new("gerekceler", "Gerekçeler", "/gerekceler", Icons.Material.Filled.Notes, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(InventoryPermissions.StockView)),
        new("kategoriler", "Kategoriler & Özellik Şablonları", "/kategoriler", Icons.Material.Filled.AccountTree, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),
        new("kayis-profilleri", "Kayış Profilleri", "/kayis-profilleri", Icons.Material.Filled.LinearScale, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),
        new("markalar", "Markalar", "/markalar", Icons.Material.Filled.Label, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),
        new("birimler", "Birimler", "/birimler", Icons.Material.Filled.Straighten, ScreenGroup.Tanimlar, ScreenKind.Screen,
            has => has(CatalogPermissions.ProductsView)),

        // Sistem
        new("excel", "Excel İçe Aktar", "/excel", Icons.Material.Filled.UploadFile, ScreenGroup.Sistem, ScreenKind.Screen,
            has => ExcelMenu.ImportKeys.Any(has)),
        new("kullanicilar", "Kullanıcılar", "/kullanicilar", Icons.Material.Filled.People, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(IdentityPermissions.UsersView)),
        new("kisisel-izinler", "Kişisel İzinler", "/kisisel-izinler", Icons.Material.Filled.PersonPin, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(IdentityPermissions.UsersView)),
        new("roller", "Roller & İzinler", "/roller", Icons.Material.Filled.Security, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(IdentityPermissions.RolesManage)),
        new("cihazlar", "Cihazlar", "/cihazlar", Icons.Material.Filled.Devices, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(IdentityPermissions.DevicesView)),
        new("zamanlanmis-isler", JobTexts.Title, PendingRoutes.Jobs, Icons.Material.Filled.Schedule, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(JobsPermissions.Manage)),
        new("genel-kur", GeneralRateTexts.Title, "/genel-kur", Icons.Material.Filled.CurrencyExchange, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(OrganizationPermissions.RatesManage)),
        new("firma-bilgileri", CompanyTexts.Title, "/firma-bilgileri", Icons.Material.Filled.Business, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(OrganizationPermissions.CompanyManage)),
        new("teklif-ayarlari", QuoteSettingsTexts.Title, QuoteSettingsTexts.Path, Icons.Material.Filled.RequestQuote, ScreenGroup.Sistem, ScreenKind.Screen,
            has => has(CrmPermissions.QuoteSettingsManage)),

        // For everybody who is signed in: the server shows each person their own (T2-13).
        new("bildirimler", NotificationTexts.Title, NotificationTexts.Path, Icons.Material.Filled.Notifications, ScreenGroup.Sistem, ScreenKind.Screen,
            _ => true),
    ];

    /// <summary>The entries the user may see, in catalog order.</summary>
    public static IEnumerable<ScreenEntry> VisibleTo(Func<string, bool> has) => All.Where(entry => entry.Visible(has));

    /// <summary>The groups with at least one visible entry, in the plan's order, each with its visible entries.</summary>
    public static IReadOnlyList<(ScreenGroup Group, IReadOnlyList<ScreenEntry> Entries)> Groups(Func<string, bool> has) =>
        [.. VisibleTo(has)
            .GroupBy(entry => entry.Group)
            .OrderBy(group => group.Key)
            .Select(group => (group.Key, (IReadOnlyList<ScreenEntry>)[.. group]))];

    /// <summary>The entry stored under a favorite key; null when the catalog has none (a screen removed since).</summary>
    public static ScreenEntry? Find(string key) => All.FirstOrDefault(entry => entry.Key == key);

    /// <summary>
    /// Whether the menu link marks itself only on its own address: Raf Sayımı (<c>/sayim</c>) must not light up on Sayım
    /// Farkları (<c>/sayim/farklar</c>), while Siparişler ve Ayırmalar stays lit on an order's page.
    /// </summary>
    public static bool MatchesExactly(ScreenEntry entry) =>
        All.Any(other => other.Route.StartsWith(entry.Route + "/", StringComparison.Ordinal));

    public static string GroupTitle(ScreenGroup group) => group switch
    {
        ScreenGroup.Stok => "Stok",
        ScreenGroup.DepoIslemleri => "Depo işlemleri",
        ScreenGroup.Musteri => "Müşteri",
        ScreenGroup.Esdegerlik => "Eşdeğerlik",
        ScreenGroup.Tanimlar => "Tanımlar",
        _ => "Sistem",
    };

    public static string GroupIcon(ScreenGroup group) => group switch
    {
        ScreenGroup.Stok => Icons.Material.Filled.Warehouse,
        ScreenGroup.DepoIslemleri => Icons.Material.Filled.SwapHoriz,
        ScreenGroup.Musteri => Icons.Material.Filled.People,
        ScreenGroup.Esdegerlik => Icons.Material.Filled.CompareArrows,
        ScreenGroup.Tanimlar => Icons.Material.Filled.Category,
        _ => Icons.Material.Filled.AdminPanelSettings,
    };

    /// <summary>Raf Sorgula needs both the bins and the stock view (issue 08).</summary>
    public static bool CanQueryBins(Func<string, bool> has) =>
        has(InventoryPermissions.BinsView) && has(InventoryPermissions.StockView);

    /// <summary>
    /// The stock operation pages read bins and stock (form, suggestion, shelf contents), so each also needs the bins and
    /// the stock view; without them a custom role would open a page whose every read is refused (review 11, N2).
    /// </summary>
    public static bool CanOperate(Func<string, bool> has, params string[] anyOf) => CanQueryBins(has) && anyOf.Any(has);

    /// <summary>
    /// Rafa Geri Al (T2-09): an order's goods are put back by who may cancel it, a transfer's by who may send it; the list itself is
    /// read with the orders' view. The one rule for the menu, the counter, the page and, with the <paramref name="kind"/> of its
    /// document, a link that leads there: the page does not list a document of a kind the user may not put back.
    /// </summary>
    public static bool CanPutBack(Func<string, bool> has, DocumentKind? kind = null) =>
        has(InventoryPermissions.ReservationsView) && CanOperate(has, kind switch
        {
            null => [InventoryPermissions.ReservationsCancel, TransferPermissions.Create],
            DocumentKind.Transfer => [TransferPermissions.Create],
            _ => [InventoryPermissions.ReservationsCancel],
        });

    /// <summary>Raf Sayımı: the count list and screens read bins and stock forms, so they need both views too (issue 12).</summary>
    public static bool CanCount(Func<string, bool> has) => CanOperate(has, InventoryPermissions.CountsView);

    /// <summary>Stok Giriş: a purchase or an adjustment entry (issue 11).</summary>
    public static bool CanEnter(Func<string, bool> has) =>
        CanOperate(has, InventoryPermissions.StockEntryCreate, InventoryPermissions.StockEntryAdjust);

    /// <summary>Hızlı İşlem: any operation it offers (issue 11).</summary>
    public static bool CanQuick(Func<string, bool> has) =>
        CanOperate(has, InventoryPermissions.StockExitSell, InventoryPermissions.StockExitWaste, InventoryPermissions.StockExitInternalUse,
            InventoryPermissions.DamagedMark, InventoryPermissions.StockMoveMove, InventoryPermissions.ReservationsCreate);

    /// <summary>Raf Taşı / Düzelt (issue 11).</summary>
    public static bool CanMove(Func<string, bool> has) =>
        CanOperate(has, InventoryPermissions.StockMoveMove, InventoryPermissions.StockMoveCorrect);

    /// <summary>Muhafaza Değiştir (issue 11).</summary>
    public static bool CanChangeCondition(Func<string, bool> has) => CanOperate(has, InventoryPermissions.StockConditionChange);

    /// <summary>Hasarlı / Bozuk: marking, writing off or restoring (issue 11).</summary>
    public static bool CanDamaged(Func<string, bool> has) =>
        CanOperate(has, InventoryPermissions.DamagedMark, InventoryPermissions.DamagedRestore, InventoryPermissions.StockExitWaste);

    /// <summary>Stok Çıkış: any of its four tabs (issue 11).</summary>
    public static bool CanExit(Func<string, bool> has) =>
        CanOperate(has, InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsCreate, InventoryPermissions.StockExitWaste,
            InventoryPermissions.StockExitInternalUse);
}
