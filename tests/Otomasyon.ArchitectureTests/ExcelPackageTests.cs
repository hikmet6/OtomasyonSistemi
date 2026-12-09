using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// The Excel packages (issue 13, ADR 0011) stay on the server: only Otomasyon.Infrastructure references them, so the
/// WebAssembly bundle and the module contracts never carry them. SixLabors.Fonts, which ClosedXML pulls in, stays on
/// its Apache-2.0 line (1.x); 2.x and later are under the Six Labors Split License.
/// </summary>
public sealed class ExcelPackageTests
{
    private static readonly string[] ExcelPackages = ["ClosedXML", "DocumentFormat.OpenXml", "SixLabors.Fonts", "ExcelNumberFormat"];

    [Fact]
    public void Only_infrastructure_references_the_excel_packages()
    {
        var violations = SolutionLayout.SourceProjects
            .Where(project => project.Name != SolutionLayout.Infrastructure)
            .SelectMany(project => project.PackageReferences
                .Where(package => ExcelPackages.Any(excel => package.StartsWith(excel, StringComparison.Ordinal)))
                .Select(package => $"{project.Name} -> {package}"))
            .ToList();

        Assert.Empty(violations);
    }

    [Fact]
    public void SixLabors_fonts_is_pinned_to_the_apache_licensed_line()
    {
        var props = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "Directory.Packages.props"));
        var version = props.Descendants("PackageVersion")
            .Single(item => (string?)item.Attribute("Include") == "SixLabors.Fonts")
            .Attribute("Version")!.Value;

        Assert.StartsWith("1.", version, StringComparison.Ordinal);
    }

    [Fact]
    public void The_api_resolves_SixLabors_fonts_on_the_apache_licensed_line()
    {
        var assets = Path.Combine(SolutionLayout.RepoRoot, "src", "Host", "Otomasyon.Api", "obj", "project.assets.json");
        Assert.True(File.Exists(assets), "Restore the solution first.");

        var text = File.ReadAllText(assets);
        Assert.Contains("\"SixLabors.Fonts/1.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"SixLabors.Fonts/2.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"SixLabors.Fonts/3.", text, StringComparison.Ordinal);
    }
}
