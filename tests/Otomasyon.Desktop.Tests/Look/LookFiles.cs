using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The files the look and the windows are written in, for rules that cannot be seen in what they make.</summary>
internal static class LookFiles
{
    /// <summary>The names of the files in which something like this stands.</summary>
    public static IEnumerable<string?> With(Regex what) => Folders().SelectMany(folder => Directory.GetFiles(folder))
        .Where(file => what.IsMatch(File.ReadAllText(file))).Select(Path.GetFileName);

    private static IEnumerable<string> Folders()
    {
        var program = Program();
        return [program, .. new[] { "Look", "Settings", "SignIn", "Start", "Windows" }.Select(name => Path.Combine(program, name))];
    }

    private static string Program()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Otomasyon.slnx")))
            {
                return Path.Combine(folder.FullName, "src", "Desktop", "Otomasyon.Desktop");
            }
        }

        throw new InvalidOperationException("The repository (Otomasyon.slnx) was not found above the test's folder.");
    }
}
