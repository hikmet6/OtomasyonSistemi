using System.IO;

namespace Otomasyon.Desktop.Start;

/// <summary>Why nothing can be kept in the data folder, in a word the window has a sentence for.</summary>
public enum DataFolderProblem
{
    NoRight,
    DiskFull,
    NotThere,
}

/// <summary>
/// What the program keeps on this computer. Not in the folder it is installed in: an update or a removal leaves this one alone (ADR 0035).
/// </summary>
public sealed class DataFolder(string? path = null)
{
    public string Root { get; } = path ?? Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify), "Otomasyon", "Masaustu");

    public string Log => Path.Combine(Root, "Gunluk");

    public string WebView => Path.Combine(Root, "WebView2");

    public string DeviceToken => Path.Combine(Root, "cihaz.bin");

    public string WindowPlacement => Path.Combine(Root, "pencere.json");

    /// <summary>Makes the folder and writes in it once; null when the program can work with it.</summary>
    public DataFolderProblem? Prepare()
    {
        try
        {
            Directory.CreateDirectory(Root);

            // Goes when it is closed, also if the program dies here. Not a few bytes only: those find a place on a full disk too, in the folder's own list.
            using var trial = new FileStream(
                Path.Combine(Root, Path.GetRandomFileName()), FileMode.CreateNew, FileAccess.Write, FileShare.None, bufferSize: 0, FileOptions.DeleteOnClose);
            trial.Write(new byte[64 * 1024]);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return ProblemOf(exception);
        }
    }

    /// <summary>The word for an error of the disk, by the number Windows gave it.</summary>
    public static DataFolderProblem ProblemOf(Exception exception) => (exception.HResult & 0xFFFF) switch
    {
        5 or 19 => DataFolderProblem.NoRight, // Access denied, write-protected.
        39 or 112 or 1295 => DataFolderProblem.DiskFull, // Full, or this person's share of it is used up.
        _ => DataFolderProblem.NotThere,
    };
}
