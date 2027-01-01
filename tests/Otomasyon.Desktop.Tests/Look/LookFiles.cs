using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The files the look is written in, for rules that cannot be seen in what they make.</summary>
internal static class LookFiles
{
    /// <summary>The names of the files in which something like this stands.</summary>
    public static IEnumerable<string?> With(Regex what) =>
        Directory.GetFiles(Folder(), "*.*", SearchOption.AllDirectories).Where(file => what.IsMatch(File.ReadAllText(file))).Select(Path.GetFileName);

    private static string Folder()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Otomasyon.slnx")))
            {
                return Path.Combine(folder.FullName, "src", "Desktop", "Otomasyon.Desktop", "Look");
            }
        }

        throw new InvalidOperationException("The repository (Otomasyon.slnx) was not found above the test's folder.");
    }
}
