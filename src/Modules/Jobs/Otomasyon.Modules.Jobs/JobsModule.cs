using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;

namespace Otomasyon.Modules.Jobs;

public static class JobsModule
{
    public static IServiceCollection AddJobsModule(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");

        services.AddDbContext<JobsDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.MigrationsHistoryTable("__EFMigrationsHistory", JobsDbContext.Schema))
            .AddInterceptors(provider.GetRequiredService<AuditingInterceptor>()));

        services.AddSingleton(new PermissionDefinition(
            JobsPermissions.Manage, "Sistem", "Zamanlanmış İşler", "Yönet",
            "Zamanlanmış işleri açar, kapatır, ayarlar, elle çalıştırır ve geçmişini görür", []));

        return services;
    }

    /// <summary>Applies the module's migrations.</summary>
    public static async Task InitializeJobsModuleAsync(this IServiceProvider services, CancellationToken cancellationToken = default)
    {
        await using var scope = services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Database.MigrateAsync(cancellationToken);
    }
}
