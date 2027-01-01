using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// SignalR stays at the edges (issue 17, K13): the hub lives in the API host's Live folder, the client package only in
/// Web.Http, which the browser and the desktop app share; the shared screens (Web.Ui), the contracts, the shared kernel, the modules and
/// the desktop app itself know only <c>ILiveSignals</c> and <c>ILiveTransport</c>. The client package moves with the rest of ASP.NET Core.
/// </summary>
public sealed class SignalrBoundaryTests
{
    private const string ClientPackage = "Microsoft.AspNetCore.SignalR.Client";

    private static readonly string[] SignalrFolders =
    [
        Path.Combine("src", "Host", "Otomasyon.Api", "Live"),
        Path.Combine("src", "Web", SolutionLayout.WebHttp),
    ];

    [Fact]
    public void Only_web_http_references_the_signalr_client()
    {
        var holders = SolutionLayout.SourceProjects
            .Where(project => project.PackageReferences.Contains(ClientPackage, StringComparer.Ordinal))
            .Select(project => project.Name);

        Assert.Equal([SolutionLayout.WebHttp], holders);
    }

    [Fact]
    public void SignalR_is_named_only_in_the_hub_folder_and_web_http()
    {
        // Any mention: a using, a global using, a fully qualified name, a csproj <Using> or package (review 17 platform M-7).
        string[] kinds = [".cs", ".razor", ".csproj", ".props", ".targets"];
        var src = Path.Combine(SolutionLayout.RepoRoot, "src");
        var violations = Directory.EnumerateFiles(src, "*.*", SearchOption.AllDirectories)
            .Where(path => kinds.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => !SignalrFolders.Any(folder => path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.Ordinal)))
            .Where(path => File.ReadAllText(Path.Combine(SolutionLayout.RepoRoot, path)).Contains("Microsoft.AspNetCore.SignalR", StringComparison.Ordinal))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void The_shared_screens_the_contracts_the_shared_kernel_and_the_desktop_app_cannot_reach_the_signalr_server()
    {
        // The ASP.NET Core framework (a FrameworkReference, or the Web SDK that brings it) holds the SignalR server.
        var reaching = SolutionLayout.SourceProjects
            .Where(project => project.Name == SolutionLayout.WebUi || project.Name == SolutionLayout.SharedKernel
                || SolutionLayout.IsContracts(project.Name) || SolutionLayout.IsDesktop(project.Name))
            .Where(project =>
            {
                var file = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, project.RelativePath));
                return file.Descendants("FrameworkReference").Any()
                    || ((string?)file.Root!.Attribute("Sdk"))?.StartsWith("Microsoft.NET.Sdk.Web", StringComparison.Ordinal) == true;
            })
            .Select(project => project.Name)
            .ToList();

        Assert.Empty(reaching);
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
