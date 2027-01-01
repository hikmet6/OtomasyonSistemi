using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// Windows stays in the program of the desktop app and its test project: the server runs on Linux, the screens in a browser, and what the desktop
/// app decides (Otomasyon.Desktop.Core) is built and tested without a window.
/// </summary>
public sealed class WindowsBoundaryTests
{
    [Fact]
    public void Only_the_desktop_program_and_its_tests_are_built_for_windows() =>
        Assert.Equal(
            [SolutionLayout.Desktop, "Otomasyon.Desktop.Tests"],
            SolutionLayout.SourceProjects.Concat(SolutionLayout.TestProjects).Where(NeedsWindows).Select(project => project.Name));

    /// <summary>By the target framework, or by WPF or Windows Forms in any of the ways a project can ask for them.</summary>
    private static bool NeedsWindows(ProjectFile project) =>
        XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, project.RelativePath)).Descendants().Any(element => element.Name.LocalName switch
        {
            "TargetFramework" or "TargetFrameworks" => element.Value.Contains("-windows", StringComparison.OrdinalIgnoreCase),
            "UseWPF" or "UseWindowsForms" => element.Value.Trim().Equals("true", StringComparison.OrdinalIgnoreCase),
            "FrameworkReference" => ((string?)element.Attribute("Include"))?.StartsWith("Microsoft.WindowsDesktop", StringComparison.OrdinalIgnoreCase) == true,
            _ => false,
        });
}
