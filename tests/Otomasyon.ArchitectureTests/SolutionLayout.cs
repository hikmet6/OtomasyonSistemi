using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>A project file read from disk.</summary>
/// <remarks>
/// The rules read csproj files instead of compiled assemblies, so they also catch a
/// ProjectReference whose types are not used yet (the compiler drops those references).
/// </remarks>
internal sealed record ProjectFile(
    string Name,
    string RelativePath,
    IReadOnlyList<string> ProjectReferences,
    IReadOnlyList<string> PackageReferences);

internal static class SolutionLayout
{
    public const string SolutionFileName = "Otomasyon.slnx";
    public const string SharedKernel = "Otomasyon.SharedKernel";
    public const string Infrastructure = "Otomasyon.Infrastructure";
    public const string WebUi = "Otomasyon.Web.Ui";
    public const string WebHttp = "Otomasyon.Web.Http";
    public const string Desktop = "Otomasyon.Desktop";
    public const string DesktopCore = "Otomasyon.Desktop.Core";

    /// <summary>The modules the plan defines; each one needs an implementation and a Contracts project.</summary>
    public static readonly IReadOnlyList<string> Modules =
        ["Identity", "Organization", "Parties", "Catalog", "Inventory", "Crm", "Jobs", "Reporting"];

    public static string RepoRoot { get; } = FindRepoRoot();

    public static IReadOnlyList<ProjectFile> SourceProjects { get; } = LoadProjects("src");

    public static IReadOnlyList<ProjectFile> TestProjects { get; } = LoadProjects("tests");

    public static bool IsContracts(string projectName) =>
        projectName.StartsWith("Otomasyon.Modules.", StringComparison.Ordinal)
        && projectName.EndsWith(".Contracts", StringComparison.Ordinal);

    public static bool IsModuleImplementation(string projectName) =>
        projectName.StartsWith("Otomasyon.Modules.", StringComparison.Ordinal)
        && !IsContracts(projectName);

    public static bool IsWeb(string projectName) =>
        projectName.StartsWith("Otomasyon.Web.", StringComparison.Ordinal);

    public static bool IsDesktop(string projectName) =>
        projectName == Desktop || projectName.StartsWith(Desktop + ".", StringComparison.Ordinal);

    private static string FindRepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, SolutionFileName)))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException($"{SolutionFileName} was not found above {AppContext.BaseDirectory}.");
    }

    private static List<ProjectFile> LoadProjects(string folder)
    {
        var root = Path.Combine(RepoRoot, folder);
        if (!Directory.Exists(root))
        {
            return [];
        }

        return Directory.EnumerateFiles(root, "*.csproj", SearchOption.AllDirectories)
            .Where(path => !IsBuildOutput(path))
            .Select(Load)
            .OrderBy(project => project.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static bool IsBuildOutput(string path) =>
        path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            .Any(segment => segment is "bin" or "obj");

    private static ProjectFile Load(string path)
    {
        var project = XDocument.Load(path);
        return new ProjectFile(
            Name: Path.GetFileNameWithoutExtension(path),
            RelativePath: Path.GetRelativePath(RepoRoot, path).Replace('\\', '/'),
            ProjectReferences: Includes(project, "ProjectReference")
                .Select(include => Path.GetFileNameWithoutExtension(include.Replace('\\', '/')))
                .ToList(),
            PackageReferences: Includes(project, "PackageReference").ToList());
    }

    private static IEnumerable<string> Includes(XDocument project, string itemType) =>
        project.Descendants(itemType)
            .Select(item => (string?)item.Attribute("Include"))
            .OfType<string>();
}
