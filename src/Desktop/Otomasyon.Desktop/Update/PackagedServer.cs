using System.Reflection;

namespace Otomasyon.Desktop.Update;

/// <summary>What deploy/masaustu-paket.sh wrote into this copy of the program.</summary>
internal static class PackagedServer
{
    /// <summary>The server the package was made for, so that nobody is asked for it at the first start; null when it was made for any.</summary>
    public static Uri? Address { get; } =
        typeof(PackagedServer).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().SingleOrDefault(data => data.Key == "ServerAddress")?.Value is { } address
            ? new Uri(address)
            : null;
}
