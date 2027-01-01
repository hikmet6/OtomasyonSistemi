namespace Otomasyon.Desktop.Tests;

/// <summary>Files of the repository that are no part of the program.</summary>
internal static class Repository
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var folder = AppContext.BaseDirectory;
        while (!File.Exists(Path.Combine(folder, "Otomasyon.slnx")))
        {
            folder = Path.GetDirectoryName(folder) ?? throw new InvalidOperationException($"Otomasyon.slnx was not found above {AppContext.BaseDirectory}.");
        }

        return folder;
    }
}
