using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Core.Sessions;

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
    /// Adds what only the program has to the services of a workspace's tabs: the web view's own, the downloads, the scanner. Called once for every
    /// workspace; each page gets a scope.
    /// </summary>
    public required Action<IServiceCollection> AddTabServices { get; init; }
}
