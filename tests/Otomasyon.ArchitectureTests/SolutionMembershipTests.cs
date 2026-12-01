using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

public sealed class SolutionMembershipTests
{
    [Fact]
    public void Every_project_on_disk_is_listed_in_the_solution()
    {
        var solution = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, SolutionLayout.SolutionFileName));
        var listed = solution.Descendants("Project")
            .Select(project => ((string?)project.Attribute("Path"))?.Replace('\\', '/'))
            .OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = SolutionLayout.SourceProjects
            .Concat(SolutionLayout.TestProjects)
            .Select(project => project.RelativePath)
            .Where(path => !listed.Contains(path))
            .ToList();

        Assert.Empty(missing);
    }
}
