using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// SignalR stays at the edges (issue 17, K13): the hub lives in the API host's Live folder, the client package only in the
/// browser host; the shared screens (Web.Ui, ready for the desktop app), the contracts, the shared kernel and the modules
/// know only <c>ILiveSignals</c> and <c>ILiveTransport</c>. The client package moves with the rest of ASP.NET Core.
/// </summary>
public sealed class SignalrBoundaryTests
{
    private const string ClientPackage = "Microsoft.AspNetCore.SignalR.Client";
    private const string WebClient = "Otomasyon.Web.Client";

    private static readonly string[] SignalrFolders =
    [
        Path.Combine("src", "Host", "Otomasyon.Api", "Live"),
        Path.Combine("src", "Web", "Otomasyon.Web.Client"),
    ];

    [Fact]
    public void Only_the_browser_host_references_the_signalr_client()
    {
        var holders = SolutionLayout.SourceProjects
            .Where(project => project.PackageReferences.Contains(ClientPackage, StringComparer.Ordinal))
            .Select(project => project.Name);

        Assert.Equal([WebClient], holders);
    }

    [Fact]
    public void SignalR_is_used_only_in_the_hub_folder_and_the_browser_host()
    {
        var src = Path.Combine(SolutionLayout.RepoRoot, "src");
        var violations = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => !SignalrFolders.Any(folder => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            .Where(path => File.ReadLines(Path.Combine(SolutionLayout.RepoRoot, path))
                .Any(line => line.TrimStart().TrimStart('@').StartsWith("using Microsoft.AspNetCore.SignalR", StringComparison.Ordinal)))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void The_signalr_client_moves_with_the_rest_of_asp_net_core()
    {
        var versions = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "Directory.Packages.props"))
            .Descendants("PackageVersion")
            .ToDictionary(item => (string)item.Attribute("Include")!, item => (string)item.Attribute("Version")!);
        var family = versions
            .Where(pair => pair.Key.StartsWith("Microsoft.AspNetCore.", StringComparison.Ordinal)
                || pair.Key.StartsWith("Microsoft.EntityFrameworkCore.", StringComparison.Ordinal))
            .Select(pair => pair.Value)
            .Distinct()
            .ToList();

        Assert.Equal(versions["Microsoft.AspNetCore.Components.WebAssembly"], versions[ClientPackage]);
        Assert.Single(family);
    }
}
