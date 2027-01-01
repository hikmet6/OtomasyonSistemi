using System.Reflection;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.JSInterop;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Tests.Core;

/// <summary>What the window adds to the services of a tab, without a window.</summary>
internal static class FakeWindow
{
    /// <summary>All the core leaves to it: the web view's own, the downloads and the scanner.</summary>
    public static IReadOnlyList<Type> Services { get; } = [typeof(IJSRuntime), typeof(NavigationManager), typeof(IFileDownloader), typeof(IBarcodeScanner)];

    public static void AddTabServices(IServiceCollection services) => services
        .AddScoped<IJSRuntime, NoScripts>()
        .AddScoped<NavigationManager, NoNavigation>()
        .AddScoped(_ => DispatchProxy.Create<IFileDownloader, Uncalled>())
        .AddScoped(_ => DispatchProxy.Create<IBarcodeScanner, Uncalled>());

    private sealed class NoScripts : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object?[]? args) => default;

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object?[]? args) => default;
    }

    private sealed class NoNavigation : NavigationManager
    {
        public NoNavigation() => Initialize("https://0.0.0.1/", "https://0.0.0.1/");
    }
}

/// <summary>A service that is there and that nothing in these tests may use. Public, as a proxy's base has to be.</summary>
public class Uncalled : DispatchProxy
{
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => throw new NotSupportedException(targetMethod?.Name);
}
