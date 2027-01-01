using System.Text.RegularExpressions;

namespace Otomasyon.Desktop.Tests.Look;

/// <summary>The files the windows are written in, for rules that cannot be seen in what they make. The pages in the tabs are no part of them.</summary>
internal static class WindowFiles
{
    private static readonly string[] Others = ["bin", "obj", "Pages", "wwwroot"];

    /// <summary>The names of the files in which something like this stands.</summary>
    public static IEnumerable<string?> With(Regex what)
    {
        var program = Path.Combine(Repository.Root, "src", "Desktop", "Otomasyon.Desktop");
        return Directory.GetDirectories(program)
            .Where(folder => !Others.Contains(Path.GetFileName(folder)))
            .SelectMany(folder => Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            .Concat(Directory.GetFiles(program, "*.xaml*"))
            .Where(file => what.IsMatch(File.ReadAllText(file)))
            .Select(Path.GetFileName);
    }
}
