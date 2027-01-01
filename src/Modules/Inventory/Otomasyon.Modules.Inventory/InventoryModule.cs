using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Replenishment;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.Modules.Inventory;

public static class InventoryModule
{
    public static IServiceCollection AddInventoryModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<InventoryDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", InventoryDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        // Issue 12, S1: whether a count also locks entries into its shelf (default yes; ADR 0010).
        services.Configure<CountLockOptions>(configuration.GetSection(CountLockOptions.Section));
        services.AddScoped<BinDirectory>();
        services.AddScoped<IBinDirectory>(provider => provider.GetRequiredService<BinDirectory>());
        services.AddScoped<BinWriter>();
        services.AddScoped<BinAccess>();
        services.AddScoped<BinAreaProvisioner>();
        services.AddScoped<StorageConditionSeeder>();
        services.AddScoped<StorageConditionWriter>();
        services.AddScoped<Operations.StockReasonSeeder>();
        services.AddScoped<Operations.StockReasonWriter>();
        services.AddScoped<Operations.StockOperations>();
        services.AddScoped<Operations.OrderReader>();
        services.AddScoped<Operations.CustomerOrderService>();
        services.AddScoped<ICustomerOrders, Operations.CustomerOrders>();
        services.AddScoped<Operations.MovementReversalService>();
        services.AddScoped<Counts.CountService>();
        services.AddScoped<Counts.CountRoundService>();
        services.AddScoped<Costs.CostService>();
        services.AddScoped<PutBacks.PutBackService>();
        services.AddScoped<Distribution.DistributionListService>();
        services.AddScoped<Operations.SalePriceService>();
        services.AddScoped<Receiving.ReceiptService>();
        services.AddScoped<StockPicker>();
        services.AddScoped<Notifications.NotificationWriter>();
        services.AddScoped<Notifications.ArrivalNotifications>();
        services.AddScoped<Notifications.NotificationReader>();
        services.AddScoped<IStockPosting, StockPosting>();
        services.AddScoped<IStockPostedHandler, StockLiveHandler>();
        services.AddScoped<StockAvailability>();
        services.AddScoped<IStockAvailability>(provider => provider.GetRequiredService<StockAvailability>());
        services.AddScoped<IStockUsage, StockUsage>();
        services.AddScoped<IPurchaseStock, Purchasing.PurchaseStock>();
        services.AddScoped<IBranchCreatedHandler>(provider => provider.GetRequiredService<BinAreaProvisioner>());
        services.AddScoped<IBinUsage, BinUsage>();
        services.AddPutaway();
        services.AddPicking();
        services.AddDeliveryNotes();
        services.AddTransfers();
        services.AddReplenishment();
        services.AddScoped<IScheduledJob, Retention.ClosedDistributionListsJob>();
        services.AddScoped<IScheduledJob, Retention.OldNotificationsJob>();

        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.BinsView, "Stok", "Raflar", "Görüntüle",
            "Lokasyonların raflarını ve özel alanlarını görür; raf etiketini çözümler", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.BinsManage, "Stok", "Raflar", "Yönet",
            "Raf açar (tek tek, liste ya da aralıkla), kodunu ve notunu düzenler, pasife alır, siler",
            [StartingRoles.BranchManager]));
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.BinsPrintLabels, "Stok", "Raf Etiketleri", "Yazdır",
            "Raf ve alan etiketlerini (QR) hazırlar ve yazdırır", [StartingRoles.BranchManager, StartingRoles.Warehouse]));
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.StockView, "Stok", "Stok Durumu", "Görüntüle",
            "Bakiyeleri, raf içeriğini, muhafaza durumu listesini ve aramadaki stok sütunlarını görür", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.StorageConditionsManage, "Stok", "Muhafaza Durumları", "Yönet",
            "Muhafaza durumu ekler; adını, önceliğini ve varsayılanını değiştirir, pasife alır", [StartingRoles.BranchManager]));
        // Moved here from the Catalog module (issue 10): the key, its text and its roles are unchanged.
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.PriceView, "Stok", "Satış Fiyatı", "Görüntüle",
            "Stok kartlarının liste fiyatını görür; izin yoksa fiyat boş döner", [StartingRoles.BranchManager, StartingRoles.Sales]));
        // T2-04, K26 (owner answer S29): an empty price is filled with Price.View; changing a written one is this.
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.PriceChange, "Stok", "Satış Fiyatı", "Değiştir",
            "Açık siparişte ve yazılmış satışta girilmiş satış fiyatını değiştirir (her değişiklik kim, ne zaman ve eski değerle saklanır); Görüntüle izni de gerekir",
            [StartingRoles.BranchManager]));
        // Owner ruling S6: no starting role sees the purchase cost; the administrator has it like every permission.
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.CostView, "Stok", "Alış Maliyeti", "Görüntüle",
            "Partilerin ve giriş satırlarının alış fiyatını görür ve girer; izin yoksa girilen maliyet yok sayılır"));
        // T2-01, K10 (owner ruling S2): an empty price is filled once with Cost.View; changing a written one is this, administrator only.
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.CostChange, "Stok", "Alış Maliyeti", "Değiştir",
            "Girilmiş bir partinin alış fiyatını değiştirir (her değişiklik kim, ne zaman ve eski değerle saklanır); Görüntüle izni de gerekir"));

        // Issue 11: one permission per operation (ADR 0004), on every channel at first; Roller narrows them per channel.
        string[] manager = [StartingRoles.BranchManager];
        string[] managerAndWarehouse = [StartingRoles.BranchManager, StartingRoles.Warehouse];
        string[] managerAndSales = [StartingRoles.BranchManager, StartingRoles.Sales];
        Define(services, InventoryPermissions.StockEntryCreate, "Stok Giriş", "Alış girişi",
            "Tedarikçiden gelen malı rafa ya da Gelenler'e girer", managerAndWarehouse);
        Define(services, InventoryPermissions.StockEntryAdjust, "Stok Giriş", "Düzeltme girişi (sayım fazlası)",
            "Rafta bulunan ama sistemde olmayan malı gerekçeyle girer", manager);
        Define(services, InventoryPermissions.StockExitSell, "Stok Çıkış", "Sat", "Müşteriye satış çıkışı yazar", managerAndSales);
        Define(services, InventoryPermissions.StockExitWaste, "Stok Çıkış", "Fire", "Gerekçeyle fire yazar", managerAndWarehouse);
        Define(services, InventoryPermissions.StockExitInternalUse, "Stok Çıkış", "İç kullanım", "İç kullanım çıkışı yazar", managerAndWarehouse);
        Define(services, InventoryPermissions.StockMoveMove, "Raf İşlemleri", "Raf Taşı", "Malı aynı lokasyonda başka rafa taşır", managerAndWarehouse);
        Define(services, InventoryPermissions.StockMoveCorrect, "Raf İşlemleri", "Raf Düzelt",
            "Sistemde başka rafta görünen malın yerini gerekçeyle düzeltir", managerAndWarehouse);
        Define(services, InventoryPermissions.StockConditionChange, "Muhafaza", "Muhafaza Değiştir",
            "Raftaki malın muhafaza durumunu değiştirir (kutudan açığa…)", managerAndWarehouse);
        Define(services, InventoryPermissions.DamagedMark, "Hasarlı", "Hasarlıya al", "Malı Hasarlı alanına alır", managerAndWarehouse);
        Define(services, InventoryPermissions.DamagedRestore, "Hasarlı", "Rafa geri al", "Hasarlı alanındaki malı rafa geri alır", manager);
        Define(services, InventoryPermissions.ReservationsView, "Müşteri Siparişi", "Görüntüle", "Sipariş ve ayırma listesini, belgelerin ayrıntısını ve geçmişini görür",
            [.. StartingRoles.NonAdministrators]);
        Define(services, InventoryPermissions.ReservationsCreate, "Müşteri Siparişi", "Aç / düzenle",
            "Müşteri için sipariş ya da ayırma açar, ürün ekler, miktar artırır, ayırmayı siparişe dönüştürür ve gelen malı siparişe tahsis eder", managerAndSales);
        Define(services, InventoryPermissions.ReservationsDeliver, "Müşteri Siparişi", "Teslim et", "Ayrılan malı müşteriye teslim eder (satış)", managerAndSales);
        Define(services, InventoryPermissions.ReservationsCancel, "Müşteri Siparişi", "İptal et / rafa geri al",
            "Siparişi iptal eder, miktarını azaltır ve ayrılan malı rafa geri alır", [StartingRoles.BranchManager, StartingRoles.Sales, StartingRoles.Warehouse]);
        Define(services, InventoryPermissions.ReservationsExtend, "Müşteri Siparişi", "Süre uzat", "Ayırmanın son gününü ileri alır", manager);
        Define(services, InventoryPermissions.AllocationOverride, "Tahsis", "Aşma",
            "Satış, iç kullanım ve ayırmada siparişlere tahsisli malı kullanır; siparişin tahsisi azalır, eksik kalan bekler", manager);
        Define(services, InventoryPermissions.ReasonsManage, "Gerekçeler", "Yönet", "Stok işlemlerinin gerekçe listelerini düzenler", manager);

        // Issue 12: the counter counts blind; the approver sees the system's quantity and writes the difference.
        Define(services, InventoryPermissions.CountsView, "Raf Sayımı", "Görüntüle",
            "Sayım listesini, sayılmamış rafları ve sayımın girilen satırlarını görür (sistem miktarı olmadan)", [.. StartingRoles.NonAdministrators]);
        Define(services, InventoryPermissions.CountsPerform, "Raf Sayımı", "Say",
            "Rafı sayıma açar, sayılan malı girer, sayımı bitirir ve sayılan sayımı iptal eder", managerAndWarehouse);
        Define(services, InventoryPermissions.CountsApprove, "Raf Sayımı", "Farkı onayla",
            "Sistem miktarını ve farkı görür, farkı düzeltme olarak yazar, yeniden saydırır, sayımı iptal eder", manager);
        Define(services, InventoryPermissions.CountsDifferences, "Raf Sayımı", "Sayım farkları raporu", "Onaylanmış sayımların farklarını görür", manager);

        // Issue 13: Excel. Import only for the administrator (who holds every permission); export for the branch manager.
        Define(services, InventoryPermissions.BinsImport, "Raflar", "Excel'den içe aktar", "Raflar şablonuyla Excel dosyasından raf açar", []);
        Define(services, InventoryPermissions.BinsExport, "Raflar", "Excel'e aktar", "Raf, lokasyon, ayırma, sayım, sayım farkı, muhafaza durumu ve gerekçe listelerini Excel dosyası olarak indirir (her listenin görme izniyle)", manager);
        // Issue 14: the opening stock import; administrator only (no starting role).
        Define(services, InventoryPermissions.OpeningStockImport, "Açılış Stoğu", "Excel'den içe aktar",
            "Açılış stoğu şablonuyla stok yazar; dosyadaki eksik marka, kart ve rafları açar", []);
        // Issue 15: the reports (read by the Reporting module) and the reversal; every channel at first, Roller narrows them.
        Define(services, InventoryPermissions.MovementsView, "Hareket Geçmişi", "Görüntüle",
            "Stok hareketlerini (kim, ne zaman, hangi belgeyle, nereden nereye) erişebildiği lokasyonlarda görür", [.. StartingRoles.NonAdministrators]);
        Define(services, InventoryPermissions.MovementsExport, "Hareket Geçmişi", "Excel'e aktar",
            "Hareket Geçmişi'ni (liste ve ayrıntılı liste) Excel dosyası olarak indirir", manager);
        Define(services, InventoryPermissions.MovementsReverse, "Hareket Geçmişi", "Hareketi geri al",
            "Bir hareketi gerekçeyle ters hareketle geri alır (İşlem erişimi olan lokasyonda)", manager);
        Define(services, InventoryPermissions.StockExport, "Stok Durumu", "Excel'e aktar",
            "Stok Durumu ve Raf İçeriği'ni Excel dosyası olarak indirir", manager);
        // T2-01, K14: the person in charge (Onayla) is a permission; its starting role is the branch manager.
        Define(services, InventoryPermissions.ReceivingView, "Mal Kabul", "Görüntüle",
            "Mal kabul listesini, ayrıntısını ve uyuşmazlıkları görür", [.. StartingRoles.NonAdministrators]);
        Define(services, InventoryPermissions.ReceivingPerform, "Mal Kabul", "Kabul et",
            "Mal kabul açar, satırları girer ve sayar, kontrolü tamamlar, kontrol bekleyen mal kabulü iptal eder", managerAndWarehouse);
        Define(services, InventoryPermissions.ReceivingApprove, "Mal Kabul", "Onayla",
            "Uyuşmazlık kararlarını verir, iadeyi tedarikçiye verilmiş yazar, kararı geri alır, kontrolü bitmiş mal kabulü iptal eder", manager);
        Define(services, InventoryPermissions.ReceivingExport, "Mal Kabul", "Excel'e aktar",
            "Mal kabul ve uyuşmazlık listelerini Excel dosyası olarak indirir", manager);
        // T2-12: a pair of its own; the figures are those of every location, so no permission bound to the user's locations gives it.
        Define(services, InventoryPermissions.PurchaseSuggestionView, "Alım Önerisi", "Görüntüle",
            "Bütün lokasyonların satış hızını, stokunu ve alım önerisini görür (lokasyon erişimine bakılmaz)", manager);
        Define(services, InventoryPermissions.PurchaseSuggestionExport, "Alım Önerisi", "Excel'e aktar", "Alım Önerisi'ni Excel dosyası olarak indirir", manager);
        services.AddScoped<IImportTemplate, BinImportTemplate>();
        services.AddScoped<IImportTemplate, OpeningStockImportTemplate>();
        services.AddScoped<SnapshotReads<InventoryDbContext>>();
        services.AddScoped<InventoryExportSnapshot>();
        services.AddScoped<IExportSource, BinExportSource>();
        services.AddScoped<IExportSource, BranchExportSource>();
        services.AddScoped<IExportSource, OrderExportSource>();
        services.AddScoped<IExportSource, PutBacks.PutBackExportSource>();
        services.AddScoped<IExportSource, Counts.CountRoundExportSource>();
        services.AddScoped<IExportSource, CountExportSource>();
        services.AddScoped<IExportSource, CountDifferenceExportSource>();
        services.AddScoped<IExportSource, MissingExportSource>();
        services.AddScoped<IExportSource, StorageConditionExportSource>();
        services.AddScoped<IExportSource, StockReasonExportSource>();
        services.AddScoped<IExportSource, Receiving.ReceiptExportSource>();
        services.AddScoped<IExportSource, Receiving.ReceiptLineExportSource>();
        services.AddScoped<IExportSource, Receiving.DiscrepancyExportSource>();

        return services;
    }

    private static void Define(IServiceCollection services, string key, string feature, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Stok", feature, action, description, roles));

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder api)
    {
        BinEndpoints.Map(api);
        BinLabelEndpoints.Map(api);
        StorageConditionEndpoints.Map(api);
        StockReadEndpoints.Map(api);
        Operations.StockReasonEndpoints.Map(api);
        Operations.StockOperationEndpoints.Map(api);
        Operations.StockOperationReadEndpoints.Map(api);
        Operations.CustomerOrderEndpoints.Map(api);
        Operations.MovementReversalEndpoints.Map(api);
        Counts.CountEndpoints.Map(api);
        Counts.CountRoundEndpoints.Map(api);
        Costs.CostEndpoints.Map(api);
        Operations.SalePriceEndpoints.Map(api);
        Receiving.ReceiptEndpoints.Map(api);
        Putaway.PutawayEndpoints.Map(api);
        PickListEndpoints.Map(api);
        DeliveryNoteEndpoints.Map(api);
        TransferEndpoints.Map(api);
        ReplenishmentEndpoints.Map(api);
        PutBacks.PutBackEndpoints.Map(api);
        Distribution.DistributionListEndpoints.Map(api);
        Notifications.NotificationEndpoints.Map(api);

        // The stock seed of issue 08 exists only in development: in any other environment the route is not there (404).
        if (api.ServiceProvider.GetRequiredService<IHostEnvironment>().IsDevelopment())
        {
            DevStockSeedEndpoints.Map(api);
        }

        return api;
    }

    /// <summary>
    /// Applies the module's migrations and opens the special areas a location misses. Runs after the Organization
    /// module, whose locations it reads.
    /// </summary>
    public static async Task InitializeInventoryModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        // Locations created before this module existed, or whose hook failed, get their special areas now.
        await scope.ServiceProvider.GetRequiredService<BinAreaProvisioner>().EnsureAllAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<StorageConditionSeeder>().SeedAsync(cancellationToken);
        await scope.ServiceProvider.GetRequiredService<Operations.StockReasonSeeder>().SeedAsync(cancellationToken);
    }
}
