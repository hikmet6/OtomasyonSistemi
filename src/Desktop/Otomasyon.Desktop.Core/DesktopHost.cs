using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.JSInterop;
using Otomasyon.Desktop.Core.Sessions;
using Otomasyon.Web.Ui.Excel;
using Otomasyon.Web.Ui.Scanning;

namespace Otomasyon.Desktop.Core;

/// <summary>What the program around the core brings.</summary>
public sealed class DesktopHost
{
    /// <summary>Where the settings are kept (ADR 0035). Made when it is missing.</summary>
    public required string DataFolder { get; init; }

    public required string Version { get; init; }

    public required IDeviceTokenStore Computer { get; init; }

    public required IUiThread Ui { get; init; }

    /// <summary>Its timers call back on the UI thread: the shared services read from them, and the screens draw what was read.</summary>
    public required TimeProvider Clock { get; init; }

    public required ILoggerFactory Logs { get; init; }

    /// <summary>
    /// Adds what only the program has to the services of a workspace's tabs: the web view's own (<see cref="IJSRuntime"/>,
    /// <see cref="NavigationManager"/>), the downloads (<see cref="IFileDownloader"/>) and the scanner (<see cref="IBarcodeScanner"/>). Without one of
    /// the four no workspace can be built, and every sign-in throws. Called once for every workspace; each page gets a scope.
    /// </summary>
    public required Action<IServiceCollection> AddTabServices { get; init; }
}
