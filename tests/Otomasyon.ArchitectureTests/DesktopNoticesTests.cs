using System.Text.Json;
using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// The desktop app goes out to other computers with everything it needs inside, .NET too. The licences of those parts ask that their text goes
/// along, so each has a section in THIRD-PARTY-NOTICES.txt with its version, and the file lies beside the program.
/// </summary>
public sealed class DesktopNoticesTests
{
    private static readonly string Notices = ReadText(Path.Combine(SolutionLayout.RepoRoot, "THIRD-PARTY-NOTICES.txt"));

    /// <summary>After an update of a package its section gets the new version; look whether its licence is still the same.</summary>
    [Theory]
    [InlineData("Microsoft.AspNetCore.Components.WebView", ".NET", "(MIT)")]
    [InlineData("MudBlazor", "MudBlazor", "(MIT)")]
    [InlineData("Microsoft.Web.WebView2", "Microsoft WebView2 SDK", "(BSD-3-Clause)")]
    [InlineData("Velopack", "Velopack", "(MIT)")]
    public void The_notices_name_the_version_that_goes_out(string package, string title, string licence)
    {
        var version = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "Directory.Packages.props")).Descendants("PackageVersion")
            .Single(item => (string?)item.Attribute("Include") == package).Attribute("Version")!.Value;

        Assert.Contains($"\n{title} {version} {licence}", Notices, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("MudBlazor", "LICENSE")]
    [InlineData("Microsoft.Web.WebView2", "LICENSE.txt")]
    [InlineData("Microsoft.Web.WebView2", "NOTICE.txt")]
    public void The_text_is_that_of_the_package(string package, string file) =>
        Assert.Contains(ReadText(Path.Combine(FolderOf(package), file)).Trim(), Notices, StringComparison.Ordinal);

    /// <summary>A package that joins later belongs to one of these, or brings a section of its own.</summary>
    [Fact]
    public void No_package_goes_out_without_a_section()
    {
        string[] covered = ["Microsoft.AspNetCore.", "Microsoft.Extensions.", "Microsoft.JSInterop", "MudBlazor", "Microsoft.Web.WebView2", "Velopack"];

        Assert.DoesNotContain(Packages().Select(package => package.Name), name => !covered.Any(start => name.StartsWith(start, StringComparison.Ordinal)));
    }

    [Fact]
    public void The_file_lies_beside_the_program()
    {
        var published = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "src", "Desktop", SolutionLayout.Desktop, $"{SolutionLayout.Desktop}.csproj")).Descendants()
            .Single(item => ((string?)item.Attribute("Include"))?.EndsWith("THIRD-PARTY-NOTICES.txt", StringComparison.Ordinal) == true);

        Assert.Equal("PreserveNewest", (string?)published.Attribute("CopyToPublishDirectory"));
    }

    private static string FolderOf(string package)
    {
        using var assets = Assets();
        var path = Packages().Single(item => item.Name == package).Path;
        return assets.RootElement.GetProperty("packageFolders").EnumerateObject().Select(folder => Path.Combine(folder.Name, path)).Single(Directory.Exists);
    }

    /// <summary>What was restored for the program, its projects' packages included.</summary>
    private static List<(string Name, string Path)> Packages()
    {
        using var assets = Assets();
        return assets.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(library => library.Value.GetProperty("type").GetString() == "package")
            .Select(library => (library.Name.Split('/')[0], library.Value.GetProperty("path").GetString()!))
            .ToList();
    }

    private static JsonDocument Assets()
    {
        var file = Path.Combine(SolutionLayout.RepoRoot, "src", "Desktop", SolutionLayout.Desktop, "obj", "project.assets.json");
        Assert.True(File.Exists(file), "Restore the solution first.");
        return JsonDocument.Parse(File.ReadAllText(file));
    }

    private static string ReadText(string file) => File.ReadAllText(file).ReplaceLineEndings("\n");
}
