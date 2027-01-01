using System.IO;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Start;

/// <summary>
/// What the program was started with. It knows one thing, another data folder ("--veri" and the folder behind it): tests and trials need one of their own.
/// </summary>
public sealed record StartOptions(string? DataFolder, IReadOnlyList<string> Ignored)
{
    private const string DataFolderWord = "--veri";

    public static StartOptions Read(IReadOnlyList<string> arguments)
    {
        string? folder = null;
        var ignored = new List<string>();
        for (var i = 0; i < arguments.Count; i++)
        {
            if (arguments[i] == DataFolderWord && i + 1 < arguments.Count && !string.IsNullOrWhiteSpace(arguments[i + 1]))
            {
                // Made whole now: by the time the folder is used the current one may be another.
                folder = Path.GetFullPath(arguments[++i]);
            }
            else
            {
                ignored.Add(arguments[i]);
            }
        }

        return new StartOptions(folder, ignored);
    }

    /// <summary>Said as soon as there is a log: it lies in the folder that is read here.</summary>
    public void LogIgnored(ILogger logger)
    {
        if (Ignored.Count > 0)
        {
            logger.LogWarning("The program was started with words it does not know and goes on without them: {Words}", string.Join(' ', Ignored));
        }
    }
}
