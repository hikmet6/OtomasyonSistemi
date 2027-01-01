using System.IO;

namespace Otomasyon.Desktop.Files;

/// <summary>Writes a file where the person wants it, whole or not at all.</summary>
internal static class FileWriter
{
    /// <returns>What Windows refused; null when it is written. Then nothing has changed at the place: a file that was there is the one it was.</returns>
    public static Exception? Write(string path, byte[] content)
    {
        string? unfinished = null;
        try
        {
            if (File.Exists(path))
            {
                // Asked of the file itself: when it is exchanged below, Windows says of one that is open only that it is not allowed.
                using var there = new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            }

            var beside = Path.Combine(Path.GetDirectoryName(path)!, Path.GetRandomFileName());
            using (var file = new FileStream(beside, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                unfinished = beside;
                file.Write(content);
                // A full disk, or a stick that is pulled out, shows itself here at the latest.
                file.Flush(flushToDisk: true);
            }

            File.Move(beside, path, overwrite: true);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            Delete(unfinished);
            return exception;
        }
    }

    private static void Delete(string? unfinished)
    {
        try
        {
            if (unfinished is not null)
            {
                File.Delete(unfinished);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The place itself is gone.
        }
    }
}
