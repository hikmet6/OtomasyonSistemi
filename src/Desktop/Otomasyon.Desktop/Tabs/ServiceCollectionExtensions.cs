using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Tabs;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// What <see cref="TabView"/> needs in the services its pages are made from: Blazor's own for a web view, and the way out to other programs. The program's
    /// finished log has to be in them already: the pages get it without Blazor's own lines (<see cref="PageLog"/>), and one that comes later would go past that.
    /// </summary>
    public static IServiceCollection AddTabViews(this IServiceCollection services)
    {
        services.AddBlazorWebView();
        services.TryAddSingleton<IOutsidePrograms, OutsidePrograms>();
        var log = services.LastOrDefault(service => service.ServiceType == typeof(ILoggerFactory))?.ImplementationInstance as ILoggerFactory
            ?? throw new InvalidOperationException("The program's finished log has to be in the services before the tabs.");
        return services.AddSingleton<ILoggerFactory>(new PageLog(log));
    }
}
