using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Infrastructure.Persistence;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Parties.Persistence;

namespace Otomasyon.Modules.Parties;

public static class PartiesModule
{
    public static IServiceCollection AddPartiesModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<PartiesDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", PartiesDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        services.AddScoped<IPartyDirectory, PartyDirectory>();
        services.AddScoped<IPartyConversion, PartyConversion>();
        services.AddScoped<PartyWriter>();
        services.AddScoped<RetailParty>();
        services.AddScoped<IImportTemplate, PartyImportTemplate>();
        services.AddScoped<SnapshotReads<PartiesDbContext>>();
        services.AddScoped<IExportSource, PartyExportSource>();

        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesView, "Cari", "Cari Kartlar", "Görüntüle",
            "Cari kartlarını listeler ve unvan ya da kodla arar", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesDetails, "Cari", "Cari Kartlar", "Cari detaylarını görme",
            "VKN/TCKN, vergi dairesi, telefon, e-posta ve adresi görür ve bunlarla arar (KVKK)", [StartingRoles.BranchManager, StartingRoles.Sales]));
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesManage, "Cari", "Cari Kartlar", "Yönet",
            "Cari kartı ekler, düzenler ve pasife alır", [StartingRoles.BranchManager, StartingRoles.Sales]));

        // Issue 13: Excel. Import only for the administrator; export for the branch manager.
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesImport, "Cari", "Cari Kartlar", "Excel'den içe aktar",
            "Cariler şablonuyla Excel dosyasından cari açar ve günceller", []));
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesExport, "Cari", "Cari Kartlar", "Excel'e aktar",
            "Cari listesini Excel dosyası olarak indirir (kişisel veriler yalnız detay izniyle)", [StartingRoles.BranchManager]));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapPartiesEndpoints(this IEndpointRouteBuilder api)
    {
        PartyEndpoints.Map(api);
        return api;
    }

    /// <summary>
    /// Applies the module's migrations, gives the search key to party cards saved before it existed, and opens "Perakende" where
    /// it is missing; the company must be there before.
    /// </summary>
    public static async Task InitializePartiesModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<PartiesDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        var logger = scope.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(typeof(PartiesModule));
        await SearchKeyBackfill.FoldAsync<Party>(db, nameof(Party.Title), nameof(Party.TitleSearchKey), logger, cancellationToken);
        await scope.ServiceProvider.GetRequiredService<RetailParty>().EnsureAsync(cancellationToken);
    }
}
