using System.Text.RegularExpressions;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// Module boundaries (ADR 0001): modules reach each other only through their *.Contracts
/// projects, the WebAssembly client and the desktop app never pull in server-side code, and only the
/// hosts of the shared screens use the HTTP clients in Web.Http.
/// </summary>
public sealed partial class DependencyRuleTests
{
    /// <summary>The hosts of the shared screens, which alone may use Web.Http: the browser's, and the desktop app, whose program has it through the core.</summary>
    private static readonly string[] ScreenHosts = ["Otomasyon.Web.Client", SolutionLayout.DesktopCore, SolutionLayout.Desktop];

    private static readonly string[] ServerOnlyPackages =
        // QRCoder too: labels are drawn on the server, so the WebAssembly bundle stays small.
        ["Microsoft.EntityFrameworkCore", "Microsoft.AspNetCore.Identity", "Microsoft.Data.SqlClient", "QRCoder"];

    [Fact]
    public void Shared_kernel_references_no_other_project() =>
        Assert.Empty(Violations(
            project => project.Name == SolutionLayout.SharedKernel,
            isAllowed: _ => false));

    [Fact]
    public void Infrastructure_references_only_the_shared_kernel() =>
        Assert.Empty(Violations(
            project => project.Name == SolutionLayout.Infrastructure,
            isAllowed: reference => reference == SolutionLayout.SharedKernel));

    [Fact]
    public void Contracts_reference_only_the_shared_kernel() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsContracts(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel));

    [Fact]
    public void Modules_reach_other_modules_only_through_contracts() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsModuleImplementation(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel
                || reference == SolutionLayout.Infrastructure
                || SolutionLayout.IsContracts(reference)));

    [Fact]
    public void Web_projects_reference_only_contracts_the_shared_kernel_web_ui_and_web_http() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsWeb(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel
                || reference == SolutionLayout.WebUi
                || reference == SolutionLayout.WebHttp
                || SolutionLayout.IsContracts(reference)));

    /// <summary>What the desktop app knows of the server is what the browser knows. Its core does not know the program around it.</summary>
    [Fact]
    public void Desktop_projects_reference_only_contracts_the_shared_kernel_web_ui_web_http_and_their_core() =>
        Assert.Empty(Violations(
            project => SolutionLayout.IsDesktop(project.Name),
            isAllowed: reference => reference == SolutionLayout.SharedKernel
                || reference == SolutionLayout.WebUi
                || reference == SolutionLayout.WebHttp
                || reference == SolutionLayout.DesktopCore
                || SolutionLayout.IsContracts(reference)));

    /// <summary>The API host above all, which would carry a Windows program to the server.</summary>
    [Fact]
    public void Nothing_else_references_the_desktop_projects() =>
        Assert.Empty(Violations(
            project => !SolutionLayout.IsDesktop(project.Name),
            isAllowed: reference => !SolutionLayout.IsDesktop(reference)));

    /// <summary>The shared screens know only their own client interfaces; the hosts bring the HTTP side.</summary>
    [Fact]
    public void Web_ui_does_not_reference_web_http() =>
        Assert.Empty(Violations(
            project => project.Name == SolutionLayout.WebUi,
            isAllowed: reference => reference != SolutionLayout.WebHttp));

    [Fact]
    public void Only_the_hosts_of_the_screens_reference_web_http()
    {
        var holders = SolutionLayout.SourceProjects
            .Where(project => project.ProjectReferences.Contains(SolutionLayout.WebHttp, StringComparer.Ordinal))
            .Select(project => project.Name)
            .ToList();

        Assert.NotEmpty(holders);
        Assert.Empty(holders.Except(ScreenHosts, StringComparer.Ordinal));
    }

    /// <summary>
    /// A project also sees what its references reference: the API host, which serves the browser app, could use Web.Http without a
    /// reference of its own. Naming it in a comment stays allowed.
    /// </summary>
    [Fact]
    public void Only_web_http_and_the_hosts_of_the_screens_use_its_namespace()
    {
        // Any use: a using, a global using, a qualified name, a csproj <Using> or reference.
        string[] kinds = [".cs", ".razor", ".csproj", ".props", ".targets"];
        var allowed = SolutionLayout.SourceProjects
            .Where(project => project.Name == SolutionLayout.WebHttp || ScreenHosts.Contains(project.Name, StringComparer.Ordinal))
            .Select(project => Path.GetDirectoryName(project.RelativePath) + Path.DirectorySeparatorChar)
            .ToList();
        var uses = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => kinds.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .Where(path => !path.Split(Path.DirectorySeparatorChar).Any(part => part is "bin" or "obj"))
            .Where(path => WebHttpNamespace().IsMatch(WithoutComments(File.ReadAllText(Path.Combine(SolutionLayout.RepoRoot, path)))))
            .ToLookup(path => allowed.Any(folder => path.StartsWith(folder, StringComparison.Ordinal)));

        Assert.NotEmpty(uses[true]);
        Assert.Empty(uses[false]);
    }

    [Fact]
    public void Contracts_and_web_projects_use_no_server_side_data_packages() =>
        Assert.Empty(PackagesOf(project => SolutionLayout.IsContracts(project.Name) || SolutionLayout.IsWeb(project.Name), ServerOnlyPackages));

    /// <summary>Files for Excel and quotes as PDF are made on the server too, and the keys of its Data Protection never leave it.</summary>
    [Fact]
    public void Desktop_projects_use_no_server_side_packages() =>
        Assert.Empty(PackagesOf(
            project => SolutionLayout.IsDesktop(project.Name),
            [.. ServerOnlyPackages, "ClosedXML", "PDFsharp", "MigraDoc", "Microsoft.AspNetCore.DataProtection"]));

    private static List<string> Violations(Func<ProjectFile, bool> appliesTo, Func<string, bool> isAllowed) =>
        SolutionLayout.SourceProjects
            .Where(appliesTo)
            .SelectMany(project => project.ProjectReferences
                .Where(reference => !isAllowed(reference))
                .Select(reference => $"{project.Name} -> {reference}"))
            .ToList();

    /// <summary>The packages of these projects whose name begins with one of <paramref name="prefixes"/>, in any case, as NuGet takes them.</summary>
    private static List<string> PackagesOf(Func<ProjectFile, bool> appliesTo, IReadOnlyList<string> prefixes) =>
        SolutionLayout.SourceProjects
            .Where(appliesTo)
            .SelectMany(project => project.PackageReferences
                .Where(package => prefixes.Any(prefix => package.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
                .Select(package => $"{project.Name} -> {package}"))
            .ToList();

    private static string WithoutComments(string source) => StringOrComment().Replace(source, "${string}");

    /// <summary>
    /// A string on one line, or a comment of C#, Razor or XML. The string comes first and is kept: the <c>//</c> of an address and
    /// the <c>/*</c> of <c>image/*</c> begin no comment.
    /// </summary>
    [GeneratedRegex(@"(?<string>""(?:[^""\\\r\n]|\\.)*"")|//[^\r\n]*|/\*.*?\*/|@\*.*?\*@|<!--.*?-->", RegexOptions.Singleline)]
    private static partial Regex StringOrComment();

    /// <summary>The namespace, also without its first part: inside a namespace of Otomasyon, C# finds it as <c>Web.Http</c>.</summary>
    [GeneratedRegex(@"\bWeb\.Http\b")]
    private static partial Regex WebHttpNamespace();
}
