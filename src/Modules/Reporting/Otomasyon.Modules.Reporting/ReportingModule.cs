using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Reporting.Idle;
using Otomasyon.Modules.Reporting.Movements;
using Otomasyon.Modules.Reporting.Packaging;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Purchasing;
using Otomasyon.Modules.Reporting.Reservations;
using Otomasyon.Modules.Reporting.Sales;
using Otomasyon.Modules.Reporting.Stock;

namespace Otomasyon.Modules.Reporting;

/// <summary>
/// The reports of issue 15 (Hareket Geçmişi, Stok Durumu, Raf İçeriği) and of T2-11 (the sales, and the stock reports beside them) and T2-12 (Alım Önerisi), and their exports. The module reads the views of
/// the <c>reporting</c> schema, which read the Inventory and Catalog tables (the one exception to ADR 0001, ADR 0013);
/// names of users, parties and locations come through the other modules' contracts. It writes nothing. Its permissions
/// are Inventory's (<c>InventoryPermissions</c>), defined there with the rest of the stock keys.
/// </summary>
public static class ReportingModule
{
    public static IServiceCollection AddReportingModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        // No auditing interceptor: the module never saves.
        services.AddDbContext<ReportingDbContext>(options => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", ReportingDbContext.Schema))
            .UseQueryTrackingBehavior(QueryTrackingBehavior.NoTracking));

        services.AddScoped<ReportAccess>();
        services.AddScoped<ReportDay>();
        services.AddScoped<MovementQueries>();
        services.AddScoped<StockStatusQueries>();
        services.AddScoped<SaleQueries>();
        services.AddScoped<IdleStockQueries>();
        services.AddScoped<OpenPackagingQueries>();
        services.AddScoped<ExpiredReservationQueries>();
        services.AddScoped<PurchaseQueries>();
        services.AddScoped<SnapshotReads<ReportingDbContext>>();
        services.AddScoped<Excel.ExportSnapshot>();
        services.AddScoped<IExportSource, Excel.MovementExportSource>();
        services.AddScoped<IExportSource, Excel.MovementLineExportSource>();
        services.AddScoped<IExportSource, Excel.StockStatusExportSource>();
        services.AddScoped<IExportSource, Excel.StockBalanceExportSource>();
        services.AddScoped<IExportSource, Excel.BinContentsExportSource>();
        services.AddScoped<IExportSource, Excel.CustomerSaleExportSource>();
        services.AddScoped<IExportSource, Excel.ProductSaleExportSource>();
        services.AddScoped<IExportSource, Excel.GroupSaleExportSource>();
        services.AddScoped<IExportSource, Excel.IdleStockExportSource>();
        services.AddScoped<IExportSource, Excel.OpenPackagingExportSource>();
        services.AddScoped<IExportSource, Excel.ExpiredReservationExportSource>();
        services.AddScoped<IExportSource, Excel.PurchaseExportSource>();

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapReportingEndpoints(this IEndpointRouteBuilder api)
    {
        ReportEndpoints.Map(api);
        return api;
    }

    /// <summary>
    /// Applies the module's migrations. Runs after the Catalog and Inventory modules: the views read their tables, and a
    /// view is compiled against the tables as they stand.
    /// </summary>
    public static async Task InitializeReportingModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().Database.MigrateAsync(cancellationToken);
    }
}
