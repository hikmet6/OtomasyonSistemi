using System.IO;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Start;

/// <summary>
/// What the program was started with: another data folder ("--veri" and the folder behind it), which tests and trials need, and a word it only says to itself.
/// </summary>
/// <param name="StaysBehind">It restarted by itself while the person was in another program, and is not to come in between there.</param>
public sealed record StartOptions(string? DataFolder, bool StaysBehind, IReadOnlyList<string> Ignored)
{
    private const string DataFolderWord = "--veri";
    private const string BehindWord = "--arkada";

    public static StartOptions Read(IReadOnlyList<string> arguments)
    {
        string? folder = null;
        var staysBehind = false;
        var ignored = new List<string>();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] == DataFolderWord && i + 1 < arguments.Count && !string.IsNullOrWhiteSpace(arguments[i + 1]))
            {
                // Made whole now: by the time the folder is used the current one may be another.
                folder = Path.GetFullPath(arguments[++i]);
            }
            else if (arguments[i] == BehindWord)
            {
                staysBehind = true;
            }
            else
            {
                ignored.Add(arguments[i]);
            }
        }

        return new StartOptions(folder, staysBehind, ignored);
    }

    /// <summary>What to start the program with again, so that it works in the same folder.</summary>
    public string[] ForRestart(bool staysBehind) =>
        [.. DataFolder is null ? [] : new[] { DataFolderWord, DataFolder }, .. staysBehind ? [BehindWord] : Array.Empty<string>()];

    /// <summary>Said as soon as there is a log: it lies in the folder that is read here.</summary>
    public void LogIgnored(ILogger logger)
    {
        if (Ignored.Count > 0)
        {
            logger.LogWarning("The program was started with words it does not know and goes on without them: {Words}", string.Join(' ', Ignored));
        }
    }
}
