using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Otomasyon.Infrastructure.Auditing;
using Otomasyon.Infrastructure.Excel;

namespace Otomasyon.Infrastructure;

public static class InfrastructureServices
{
    /// <summary>
    /// Registers what every module's persistence shares. The host must also register an
    /// <see cref="SharedKernel.ICurrentUser"/>.
    /// </summary>
    public static IServiceCollection AddOtomasyonInfrastructure(this IServiceCollection services)
    {
        services.TryAddSingleton(TimeProvider.System);
        services.AddScoped<AuditingInterceptor>();
        services.TryAddSingleton<ImportLocks>();
        services.TryAddSingleton<ExcelWorkGate>();
        services.TryAddScoped<ImportEngine>();
        services.TryAddSingleton<ExportEngine>();
        return services;
    }
}
