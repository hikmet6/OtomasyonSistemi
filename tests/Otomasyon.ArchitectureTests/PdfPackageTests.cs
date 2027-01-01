using System.Security.Cryptography;
using System.Text.Json;
using System.Xml.Linq;

namespace Otomasyon.ArchitectureTests;

/// <summary>
/// The PDF library of the quotes (ADR 0031) stays at 6.2.4, the last version under MIT: 6.5.0 and later are AGPL-3.0 or paid, and an
/// ordinary package update would go there without a word. Only the Crm module uses it.
/// </summary>
public sealed class PdfPackageTests
{
    private const string Version = "6.2.4";
    private const string Module = "Otomasyon.Modules.Crm";

    private static readonly string[] Packages = ["PDFsharp", "PDFsharp-MigraDoc"];

    [Fact]
    public void Only_the_crm_module_references_the_pdf_packages()
    {
        var references = SolutionLayout.SourceProjects.Concat(SolutionLayout.TestProjects)
            .SelectMany(project => project.PackageReferences.Where(IsPdfPackage).Select(package => $"{project.Name} -> {package}"));

        Assert.Equal(Packages.Select(package => $"{Module} -> {package}"), references.Order(StringComparer.Ordinal));
    }

    [Fact]
    public void The_packages_are_pinned_to_exactly_the_last_mit_version()
    {
        var pinned = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "Directory.Packages.props")).Descendants("PackageVersion")
            .Where(item => IsPdfPackage((string)item.Attribute("Include")!))
            .ToDictionary(item => (string)item.Attribute("Include")!, item => (string)item.Attribute("Version")!);

        Assert.Equal(Packages.ToDictionary(package => package, _ => $"[{Version}]"), pinned);
    }

    /// <summary>What was restored for the server, and the licence written in the packages themselves.</summary>
    [Fact]
    public void The_api_restores_that_version_and_its_licence_is_mit()
    {
        var assets = Path.Combine(SolutionLayout.RepoRoot, "src", "Host", "Otomasyon.Api", "obj", "project.assets.json");
        Assert.True(File.Exists(assets), "Restore the solution first.");
        using var json = JsonDocument.Parse(File.ReadAllText(assets));
        var folders = json.RootElement.GetProperty("packageFolders").EnumerateObject().Select(folder => folder.Name).ToList();
        var restored = json.RootElement.GetProperty("libraries").EnumerateObject()
            .Where(library => IsPdfPackage(library.Name) || library.Name.StartsWith("empira", StringComparison.OrdinalIgnoreCase)).ToList();

        Assert.Equal(Packages.Select(package => $"{package}/{Version}").Order(StringComparer.Ordinal), restored.Select(library => library.Name).Order(StringComparer.Ordinal));
        Assert.All(restored, library =>
        {
            var package = folders.Select(folder => Path.Combine(folder, library.Value.GetProperty("path").GetString()!)).Single(Directory.Exists);
            var licence = XDocument.Load(Directory.GetFiles(package, "*.nuspec").Single()).Descendants().Single(element => element.Name.LocalName == "license");
            Assert.Equal(("expression", "MIT"), ((string)licence.Attribute("type")!, licence.Value));
        });
    }

    /// <summary>The embedded fonts are the published files, and their licence (SIL OFL 1.1) lies beside them.</summary>
    [Theory]
    [InlineData("NotoSans-Regular.ttf", "478c558ea716033cd60c03438f628dfa75694dcf6b5f6d505a2f05fd2b4f3823")]
    [InlineData("NotoSans-Bold.ttf", "1df075a380fc7cb898acf64c1f7b3b4dd780de3caa860178bf929de35817a913")]
    [InlineData("OFL.txt", "cee9892f9f0cc8fe882c9e9537ee6a89621d86ee7ceaf70b02e2b2b1c25c061a")]
    public void The_fonts_and_their_licence_are_as_published(string file, string sha256) =>
        Assert.Equal(sha256, Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(
            Path.Combine(SolutionLayout.RepoRoot, "src", "Modules", "Crm", Module, "Quotes", "Pdf", "Fonts", file)))));

    /// <summary>Both licences ask that their text goes along with every copy, so the published files carry it.</summary>
    [Fact]
    public void The_notices_of_the_library_and_the_font_are_published()
    {
        static string Text(params string[] path) => File.ReadAllText(Path.Combine([SolutionLayout.RepoRoot, .. path])).ReplaceLineEndings("\n");
        var notices = Text("THIRD-PARTY-NOTICES.txt");

        Assert.Contains("PDFsharp " + Version, notices, StringComparison.Ordinal);
        Assert.Contains("empira Software GmbH", notices, StringComparison.Ordinal);
        Assert.Contains("The above copyright notice and this permission notice shall be included", notices, StringComparison.Ordinal);
        Assert.Contains(Text("src", "Modules", "Crm", Module, "Quotes", "Pdf", "Fonts", "OFL.txt"), notices, StringComparison.Ordinal);
        var published = XDocument.Load(Path.Combine(SolutionLayout.RepoRoot, "src", "Host", "Otomasyon.Api", "Otomasyon.Api.csproj")).Descendants()
            .Single(item => ((string?)item.Attribute("Include"))?.EndsWith("THIRD-PARTY-NOTICES.txt", StringComparison.Ordinal) == true);
        Assert.Equal("PreserveNewest", (string?)published.Attribute("CopyToPublishDirectory"));
    }

    private static bool IsPdfPackage(string package) =>
        package.Contains("PDFsharp", StringComparison.OrdinalIgnoreCase) || package.Contains("MigraDoc", StringComparison.OrdinalIgnoreCase);
}
