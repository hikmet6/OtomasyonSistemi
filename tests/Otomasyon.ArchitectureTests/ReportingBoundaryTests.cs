using System.Text.RegularExpressions;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// The Reporting module's boundary (issue 15, K9; ADR 0013): its views in the <c>reporting</c> schema are the one place
/// that reads other modules' tables, and nothing else leans on Reporting in return.
/// </summary>
public sealed partial class ReportingBoundaryTests
{
    private const string Reporting = "Otomasyon.Modules.Reporting";

    private const string ReportingContracts = "Otomasyon.Modules.Reporting.Contracts";

    private const string Api = "Otomasyon.Api";

    [Fact]
    public void Only_the_reporting_module_names_the_reporting_schema()
    {
        var reportingFolder = Path.Combine(SolutionLayout.RepoRoot, "src", "Modules", "Reporting", Reporting) + Path.DirectorySeparatorChar;
        var violations = Directory.EnumerateFiles(Path.Combine(SolutionLayout.RepoRoot, "src"), "*.*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".cs", StringComparison.Ordinal) || path.EndsWith(".razor", StringComparison.Ordinal) || path.EndsWith(".sql", StringComparison.Ordinal))
            .Where(path => !path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(segment => segment is "bin" or "obj"))
            .Where(path => !path.StartsWith(reportingFolder, StringComparison.OrdinalIgnoreCase))
            .Where(path => SchemaReference().IsMatch(File.ReadAllText(path)))
            .Select(path => Path.GetRelativePath(SolutionLayout.RepoRoot, path))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void No_project_but_the_host_references_the_reporting_module() =>
        Assert.Empty(SolutionLayout.SourceProjects
            .Where(project => project.Name != Api && project.ProjectReferences.Contains(Reporting))
            .Select(project => project.Name));

    [Fact]
    public void The_web_projects_see_only_the_reporting_contracts()
    {
        var web = SolutionLayout.SourceProjects.Where(project => SolutionLayout.IsWeb(project.Name)).ToList();

        Assert.DoesNotContain(web, project => project.ProjectReferences.Contains(Reporting));
        Assert.Contains(ReportingContracts, web.Single(project => project.Name == SolutionLayout.WebUi).ProjectReferences);
    }

    [Fact]
    public void The_reporting_module_reaches_other_modules_only_through_their_contracts()
    {
        var reporting = SolutionLayout.SourceProjects.Single(project => project.Name == Reporting);

        Assert.All(reporting.ProjectReferences, reference => Assert.True(
            reference == SolutionLayout.SharedKernel || reference == SolutionLayout.Infrastructure || SolutionLayout.IsContracts(reference),
            reference));
        Assert.Contains("Otomasyon.Modules.Inventory.Contracts", reporting.ProjectReferences);
    }

    /// <summary>The schema as SQL names it: <c>[reporting]</c>, <c>reporting.X</c> or the C# literal <c>"reporting"</c>.</summary>
    [GeneratedRegex(@"\[reporting\]|\breporting\.\[?[A-Za-z]|""reporting""")]
    private static partial Regex SchemaReference();
}
