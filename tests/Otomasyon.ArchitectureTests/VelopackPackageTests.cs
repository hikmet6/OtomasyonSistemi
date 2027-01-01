using System.Text.Json;
using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>Velopack installs and updates the desktop app (ADR 0035): a library inside the program, and a tool that makes the package out of it.</summary>
public sealed class VelopackPackageTests
{
    private const string Library = "Velopack";
    private const string Tool = "vpk";

    /// <summary>They read each other's files, and an update of the packages touches only one of the two places.</summary>
    [Fact]
    public void The_library_and_the_tool_have_the_same_version()
    {
        var library = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "Directory.Packages.props")).Descendants("PackageVersion")
            .Single(item => (string?)item.Attribute("Include") == Library).Attribute("Version")!.Value;
        using var tools = JsonDocument.Parse(File.ReadAllText(Path.Combine(SolutionLayout.RepoRoot, "dotnet-tools.json")));

        Assert.Equal(library, tools.RootElement.GetProperty("tools").GetProperty(Tool).GetProperty("version").GetString());
    }

    [Fact]
    public void Only_the_desktop_program_references_the_library() =>
        Assert.Equal(
            [SolutionLayout.Desktop],
            SolutionLayout.SourceProjects.Concat(SolutionLayout.TestProjects).Where(project => project.PackageReferences.Contains(Library)).Select(project => project.Name));
}
