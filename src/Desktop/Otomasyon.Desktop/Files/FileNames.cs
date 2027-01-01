using System.IO;

namespace Otomasyon.Desktop.Files;

/// <summary>Makes of the name the server gave a file one that Windows takes.</summary>
internal static class FileNames
{
    /// <summary>A path may have 259 letters, and the folder takes its part of them.</summary>
    private const int Longest = 120;

    /// <summary>These are devices, in every folder and with every ending.</summary>
    private static readonly HashSet<string> Devices = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    public static string Clean(string name)
    {
        var allowed = string.Concat(name.Select(letter => char.IsControl(letter) || Path.GetInvalidFileNameChars().Contains(letter) ? '_' : letter));
        // Windows takes dots and spaces away at the end, and a name that begins with a space is hard to find.
        allowed = allowed.Trim().TrimEnd('.', ' ');
        if (allowed.Length == 0)
        {
            return "dosya";
        }

        if (Devices.Contains(allowed.Split('.')[0].TrimEnd()))
        {
            allowed = "_" + allowed;
        }

        if (allowed.Length <= Longest)
        {
            return allowed;
        }

        var ending = Path.GetExtension(allowed);
        ending = ending.Length <= 10 ? ending : "";
        return allowed[..(Longest - ending.Length)].TrimEnd('.', ' ') + ending;
    }
}
