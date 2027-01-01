using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Tabs;

public static class ServiceCollectionExtensions
{
    /// <summary>
    /// What <see cref="TabView"/> needs in the services its pages are made from: Blazor's own for a web view, and the way out to other programs.
    /// Blazor's own log lines are off: they quote the text of an exception and the address with what was searched for, and the tabs write down the same
    /// faults without them (<see cref="PageFaults"/>).
    /// </summary>
    public static IServiceCollection AddTabViews(this IServiceCollection services)
    {
        services.AddBlazorWebView();
        services.AddLogging(log => log.AddFilter("Microsoft.AspNetCore.Components", LogLevel.None));
        services.TryAddSingleton<IOutsidePrograms, OutsidePrograms>();
        return services;
    }
}
