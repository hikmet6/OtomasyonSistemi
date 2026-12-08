using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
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

        services.AddScoped<BinDirectory>();
        services.AddScoped<IBinDirectory>(provider => provider.GetRequiredService<BinDirectory>());
        services.AddScoped<BinWriter>();
        services.AddScoped<BinAccess>();
        services.AddScoped<BinAreaProvisioner>();
        services.AddScoped<StorageConditionSeeder>();
        services.AddScoped<StorageConditionWriter>();
        services.AddScoped<Operations.StockReasonSeeder>();
        services.AddScoped<StockPicker>();
        services.AddScoped<IStockPosting, StockPosting>();
        services.AddScoped<StockAvailability>();
        services.AddScoped<IStockAvailability>(provider => provider.GetRequiredService<StockAvailability>());
        services.AddScoped<IStockUsage, StockUsage>();
        services.AddScoped<IBranchCreatedHandler>(provider => provider.GetRequiredService<BinAreaProvisioner>());
        services.AddScoped<IBinUsage, BinUsage>();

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
        // Owner ruling S6: no starting role sees the purchase cost; the administrator has it like every permission.
        services.AddSingleton(new PermissionDefinition(
            InventoryPermissions.CostView, "Stok", "Alış Maliyeti", "Görüntüle",
            "Partilerin ve giriş satırlarının alış fiyatını görür ve girer; izin yoksa girilen maliyet yok sayılır"));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapInventoryEndpoints(this IEndpointRouteBuilder api)
    {
        BinEndpoints.Map(api);
        BinLabelEndpoints.Map(api);
        StorageConditionEndpoints.Map(api);
        StockReadEndpoints.Map(api);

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
