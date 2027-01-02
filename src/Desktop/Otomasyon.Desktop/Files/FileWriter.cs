using System.IO;

namespace Otomasyon.Desktop.Files;

/// <summary>Why a file was not written.</summary>
/// <param name="Why">What Windows said.</param>
/// <param name="Left">The name of what lies beside the place now, where one may make files but not take them away; else null.</param>
internal sealed record Refusal(Exception Why, string? Left);

/// <summary>Writes a file where the person wants it, whole or not at all.</summary>
internal static class FileWriter
{
    /// <returns>What Windows refused; null when it is written. Then nothing has changed at the place: a file that was there is the one it was.</returns>
    /// <param name="make">Makes the file the bytes are written into first.</param>
    public static Refusal? Write(string path, byte[] content, Func<string, FileStream>? make = null)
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
            using (var file = (make ?? MakeNew)(beside))
            {
                unfinished = beside;
                file.Write(content);
                // A full disk, or a stick that is pulled out, shows itself here at the latest.
                file.Flush(flushToDisk: true);
            }

            PutInPlace(beside, path);
            return null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return new(exception, unfinished is not null && !IsDeleted(unfinished) ? Path.GetFileName(unfinished) : null);
        }
    }

    private static FileStream MakeNew(string path) => new(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);

    private static void PutInPlace(string written, string path)
    {
        if (File.Exists(path))
        {
            try
            {
                // Keeps who may read the old one, and whether it is hidden.
                File.Replace(written, path, destinationBackupFileName: null, ignoreMetadataErrors: true);
                return;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Not every disk can do that, and where it fails halfway the old file may be gone already: the new one has to take its place either way.
            }
        }

        File.Move(written, path, overwrite: true);
    }

    private static bool IsDeleted(string unfinished)
    {
        try
        {
            File.Delete(unfinished);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Or the place itself is gone, and it with it.
            return !File.Exists(unfinished);
        }
    }
}
