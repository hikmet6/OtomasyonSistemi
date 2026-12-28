namespace Otomasyon.IntegrationTests;

/// <summary>Files of the repository, for tests that read sources (PWA, layout CSS) rather than run them.</summary>
internal static class RepoFiles
{
    public static readonly string Root = FindRoot();

    public static readonly string WebRoot = Path.Combine(Root, "src", "Web", "Otomasyon.Web.Client", "wwwroot");

    public static readonly string WebUi = Path.Combine(Root, "src", "Web", "Otomasyon.Web.Ui");

    /// <summary>Every page, dialog and part of the shared UI.</summary>
    public static IEnumerable<string> UiPages() => Directory.EnumerateFiles(WebUi, "*.razor", SearchOption.AllDirectories)
        .Where(f => !f.Split(Path.DirectorySeparatorChar).Any(p => p is "bin" or "obj"));

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Otomasyon.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("The repository root (Otomasyon.slnx) was not found above the test's folder.");
    }
}
