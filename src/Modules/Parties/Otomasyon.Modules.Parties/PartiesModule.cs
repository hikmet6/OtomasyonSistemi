using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Auditing;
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

        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesView, "Cari", "Cari Kartlar", "Görüntüle",
            "Cari kartlarını listeler ve unvan ya da kodla arar", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesDetails, "Cari", "Cari Kartlar", "Cari detaylarını görme",
            "VKN/TCKN, vergi dairesi, telefon, e-posta ve adresi görür ve bunlarla arar (KVKK)", [StartingRoles.BranchManager, StartingRoles.Sales]));
        services.AddSingleton(new PermissionDefinition(
            PartiesPermissions.PartiesManage, "Cari", "Cari Kartlar", "Yönet",
            "Cari kartı ekler, düzenler ve pasife alır", [StartingRoles.BranchManager, StartingRoles.Sales]));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapPartiesEndpoints(this IEndpointRouteBuilder api)
    {
        PartyEndpoints.Map(api);
        return api;
    }

    /// <summary>Applies the module's migrations.</summary>
    public static async Task InitializePartiesModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<PartiesDbContext>().Database.MigrateAsync(cancellationToken);
    }
}
