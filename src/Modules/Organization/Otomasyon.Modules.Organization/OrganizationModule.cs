using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Organization.Contracts;
using Otomasyon.Modules.Organization.Persistence;

namespace Otomasyon.Modules.Organization;

public static class OrganizationModule
{
    public static IServiceCollection AddOrganizationModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<OrganizationDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", OrganizationDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        services.AddScoped<BranchDirectory>();
        services.AddScoped<IBranchDirectory>(provider => provider.GetRequiredService<BranchDirectory>());
        services.AddScoped<ICompanyDirectory>(provider => provider.GetRequiredService<BranchDirectory>());
        services.AddScoped<ICompanyProfile, CompanyProfileReader>();
        services.AddScoped<IGeneralRateDirectory, GeneralRateDirectory>();

        services.AddSingleton(new PermissionDefinition(
            OrganizationPermissions.BranchesView, "Organizasyon", "Lokasyonlar", "Görüntüle",
            "Lokasyon listesini görür", StartingRoles.NonAdministrators));
        services.AddSingleton(new PermissionDefinition(
            OrganizationPermissions.BranchesManage, "Organizasyon", "Lokasyonlar", "Yönet",
            "Lokasyon ekler ve düzenler; izinli IP aralıklarını ve Ayrılanlar alanını belirler"));
        services.AddSingleton(new PermissionDefinition(
            OrganizationPermissions.CompanyManage, "Organizasyon", "Firma Bilgileri", "Yönet",
            "Firmanın adını, iletişim ve vergi bilgilerini ve logosunu düzenler"));
        services.AddSingleton(new PermissionDefinition(
            OrganizationPermissions.RatesManage, "Organizasyon", "Genel Kur", "Yönet",
            "Formlarda önerilen genel döviz kurunu girer ve geçmişini görür"));

        return services;
    }

    /// <summary>Maps the module's endpoints under the host's <c>/api</c> group.</summary>
    public static IEndpointRouteBuilder MapOrganizationEndpoints(this IEndpointRouteBuilder api)
    {
        BranchEndpoints.Map(api);
        CompanyEndpoints.Map(api);
        GeneralRateEndpoints.Map(api);
        return api;
    }

    /// <summary>Applies the module's migrations and makes sure the single company and its data exist. The setting names it once: the screen does later.</summary>
    public static async Task InitializeOrganizationModuleAsync(
        this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OrganizationDbContext>();
        await db.Database.MigrateAsync(cancellationToken);

        var company = await db.Companies.SingleOrDefaultAsync(cancellationToken);
        if (company is null)
        {
            var name = scope.ServiceProvider.GetRequiredService<IConfiguration>()["Organization:CompanyName"];
            company = new Company { Id = Guid.CreateVersion7(), Name = string.IsNullOrWhiteSpace(name) ? "Firma" : name.Trim() };
            db.Companies.Add(company);
        }

        if (!await db.CompanyProfiles.AnyAsync(p => p.CompanyId == company.Id, cancellationToken))
        {
            db.CompanyProfiles.Add(new CompanyProfileRow { CompanyId = company.Id });
        }

        await db.SaveChangesAsync(cancellationToken);
    }
}
