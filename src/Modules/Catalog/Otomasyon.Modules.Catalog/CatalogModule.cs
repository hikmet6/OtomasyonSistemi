using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Catalog.Belts;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Equivalence;
using Otomasyon.Modules.Catalog.Persistence;
using Otomasyon.Modules.Catalog.Search;
using Otomasyon.Modules.Catalog.Writing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.Modules.Catalog;

public static class CatalogModule
{
    public static IServiceCollection AddCatalogModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<CatalogDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", CatalogDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>(), provider.GetRequiredService<EquivalenceSourceInterceptor>()));

        services.AddScoped<IProductCatalog, ProductCatalog>();
        // The Inventory module registers the real answer; without it no card has stock.
        services.TryAddScoped<IStockUsage, NoStockUsage>();
        services.AddScoped<BeltProfileSource>();
        services.AddScoped<CategoryWriter>();
        services.AddScoped<BaseCodeWriter>();
        services.AddScoped<QueriedReferences>();
        services.AddScoped<ProductWriter>();
        services.AddScoped<BeltSearch>();
        services.AddSingleton<EquivalenceSignal>();
        services.AddScoped<EquivalenceVersions>();
        services.AddScoped<EquivalenceDefaultsLoader>();
        services.AddSingleton<EquivalenceSnapshots>();
        services.AddSingleton<EquivalenceSourceInterceptor>();
        services.AddSingleton<CatalogChangeFeed>();
        services.AddSingleton<ICatalogChangeFeed>(provider => provider.GetRequiredService<CatalogChangeFeed>());
        services.AddSingleton<CatalogSearchIndex>();
        services.AddSingleton<ICatalogSearchIndex>(provider => provider.GetRequiredService<CatalogSearchIndex>());
        services.AddSingleton<ICatalogChangeSubscriber>(provider => provider.GetRequiredService<CatalogSearchIndex>());
        services.AddSingleton<ICatalogChangeSubscriber, LiveCatalogSubscriber>();
        services.AddHostedService<CatalogSearchIndexService>();
        services.AddScoped<ProductEquivalence>();
        services.AddScoped<EquivalenceRecomputer>();
        services.AddSingleton<EquivalenceRecomputeService>();
        services.AddHostedService(provider => provider.GetRequiredService<EquivalenceRecomputeService>());

        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.ProductsView, "Katalog", "Stok Kartları", "Görüntüle",
            "Stok kartlarını, ana kodları, kategorileri, markaları ve birimleri listeler ve arar", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.ProductsManage, "Katalog", "Stok Kartları", "Yönet",
            "Stok kartı ve ana kod ekler, düzenler, pasife alır; barkod, alternatif kod ve lokasyon min/maks girer"));
        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.DefinitionsManage, "Katalog", "Tanımlar", "Yönet",
            "Kategori ve özellik şablonu, marka ve birim ekler ve düzenler"));
        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.EquivalenceView, "Katalog", "Eşdeğerlik", "Görüntüle",
            "Ek kod sözlüğünü, sınıf ilişkilerini, ana kod eşlerini, kart istisnalarını, eşdeğer gruplarını ve tanımsız ekleri görür",
            [StartingRoles.BranchManager]));
        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.EquivalenceManage, "Katalog", "Eşdeğerlik", "Yönet",
            "Ek kod sözlüğünü, sınıf ilişkilerini, ana kod eşlerini ve kurallarını düzenler; varsayılanları yükler, yeniden hesaplatır",
            [StartingRoles.BranchManager]));
        services.AddSingleton(new PermissionDefinition(
            CatalogPermissions.EquivalenceExceptionsManage, "Katalog", "Eşdeğerlik İstisnaları", "Yönet",
            "Kart istisnalarını ve eşdeğer gruplarını (üyelikleriyle) düzenler", [StartingRoles.BranchManager]));

        // Issue 13: Excel. Import only for the administrator (who holds every permission); export for the branch manager.
        string[] manager = [StartingRoles.BranchManager];
        Excel(services, CatalogPermissions.ProductsImport, "Stok Kartları", "Excel'den içe aktar",
            "Ürün kartları, ana kodlar ve ölçüler, min/maks şablonlarıyla Excel dosyasından yazar", []);
        Excel(services, CatalogPermissions.ProductsExport, "Stok Kartları", "Excel'e aktar",
            "Stok kartı, min/maks ve ana kod listelerini Excel dosyası olarak indirir (fiyat yalnız fiyat izniyle)", manager);
        Excel(services, CatalogPermissions.DefinitionsImport, "Tanımlar", "Excel'den içe aktar",
            "Kayış profilleri şablonuyla Excel dosyasından yazar", []);
        Excel(services, CatalogPermissions.DefinitionsExport, "Tanımlar", "Excel'e aktar",
            "Kategori, marka, birim ve kayış profili listelerini Excel dosyası olarak indirir", manager);
        Excel(services, CatalogPermissions.EquivalenceImport, "Eşdeğerlik", "Excel'den içe aktar",
            "Ek kod sözlüğü, sınıf ilişkileri ve ana kod eşleri şablonlarıyla Excel dosyasından yazar", []);
        Excel(services, CatalogPermissions.EquivalenceExport, "Eşdeğerlik", "Excel'e aktar",
            "Eşdeğerlik tablolarını ve tanımsız ekleri Excel dosyası olarak indirir", manager);
        Excel(services, CatalogPermissions.EquivalenceExceptionsImport, "Eşdeğerlik İstisnaları", "Excel'den içe aktar",
            "Kart istisnaları ve eşdeğer gruplar şablonlarıyla Excel dosyasından yazar", []);
        Excel(services, CatalogPermissions.EquivalenceExceptionsExport, "Eşdeğerlik İstisnaları", "Excel'e aktar",
            "Kart istisnalarını ve eşdeğer gruplarını Excel dosyası olarak indirir", manager);
        services.AddScoped<BeltProfileWriter>();
        services.AddScoped<BeltProfileDefaultsLoader>();
        // One per import (issue 14): the product template and the opening cards each keep their own new brands and belt keys.
        services.AddTransient<Excel.CardLookup>();
        services.AddScoped<IOpeningCards, Excel.OpeningCards>();
        services.AddScoped<IImportTemplate, BeltProfileImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.ProductImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.BaseCodeImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.MinMaxImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.AffixImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.ClassRelationImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.BaseCodeAliasImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.EquivalenceOverrideImportTemplate>();
        services.AddScoped<IImportTemplate, Excel.EquivalenceGroupImportTemplate>();
        services.AddScoped<SnapshotReads<CatalogDbContext>>();
        services.AddScoped<IExportSource, Excel.ProductExportSource>();
        services.AddScoped<IExportSource, Excel.MinMaxExportSource>();
        services.AddScoped<IExportSource, Excel.BaseCodeExportSource>();
        services.AddScoped<IExportSource, Excel.CategoryExportSource>();
        services.AddScoped<IExportSource, Excel.BrandExportSource>();
        services.AddScoped<IExportSource, Excel.UnitExportSource>();
        services.AddScoped<IExportSource, Excel.BeltProfileExportSource>();
        services.AddScoped<IExportSource, Excel.AffixExportSource>();
        services.AddScoped<IExportSource, Excel.ClassRelationExportSource>();
        services.AddScoped<IExportSource, Excel.BaseCodeAliasExportSource>();
        services.AddScoped<IExportSource, Excel.EquivalenceOverrideExportSource>();
        services.AddScoped<IExportSource, Excel.EquivalenceGroupExportSource>();
        services.AddScoped<IExportSource, Excel.UndefinedAffixExportSource>();

        return services;
    }

    private static void Excel(IServiceCollection services, string key, string feature, string action, string description, string[] roles) =>
        services.AddSingleton(new PermissionDefinition(key, "Katalog", feature, action, description, roles));

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapCatalogEndpoints(this IEndpointRouteBuilder api)
    {
        DefinitionEndpoints.Map(api);
        CategoryEndpoints.Map(api);
        BaseCodeEndpoints.Map(api);
        BeltProfileEndpoints.Map(api);
        BeltCodeEndpoints.Map(api);
        ProductEndpoints.Map(api);
        Search.SearchEndpoints.Map(api);
        AffixEndpoints.Map(api);
        EquivalenceEndpoints.Map(api);
        EquivalenceTableEndpoints.Map(api);
        EquivalenceExceptionEndpoints.Map(api);
        EquivalenceQueryEndpoints.Map(api);
        return api;
    }

    /// <summary>Applies the module's migrations, then gives the search key to names saved before it existed.</summary>
    public static async Task InitializeCatalogModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(CatalogModule));
        await SearchKeyBackfill.FoldAsync<Unit>(db, nameof(Unit.Name), nameof(Unit.NameSearchKey), logger, cancellationToken);
        await SearchKeyBackfill.FoldAsync<Brand>(db, nameof(Brand.Name), nameof(Brand.NameSearchKey), logger, cancellationToken);
        await SearchKeyBackfill.FoldAsync<Category>(db, nameof(Category.Name), nameof(Category.NameSearchKey), logger, cancellationToken);
        await SearchKeyBackfill.FoldAsync<Product>(db, nameof(Product.Name), nameof(Product.NameSearchKey), logger, cancellationToken);
    }
}
