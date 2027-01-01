using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;

namespace Otomasyon.Desktop.Logging;

/// <summary>
/// The files of the log: one a day ("2027-01-01.log"), 14 days and 20 MB together at most, and the oldest go first. For one thread; what the disk refuses is
/// thrown, and the writer above tries again.
/// </summary>
internal sealed class LogFolder(string folder)
{
    private const int MostDays = 14;
    private const long MostBytes = 20 * 1024 * 1024;

    /// <summary>Today has so much in any case, also beside files that somebody holds open and that therefore cannot go.</summary>
    private const long LeastOfToday = 1024 * 1024;

    private const string DayFormat = "yyyy-MM-dd";
    private const string Extension = ".log";

    private FileStream? file;
    private DateOnly day;
    private long others;

    public void Append(DateOnly today, ReadOnlySpan<byte> text)
    {
        if (file is null || day != today)
        {
            Open(today);
            MakeRoom(file, text.Length);
        }
        else if (others + file.Length + text.Length > MostBytes)
        {
            MakeRoom(file, text.Length);
        }

        file.Write(text);
    }

    public void Close()
    {
        file?.Dispose();
        file = null;
    }

    [MemberNotNull(nameof(file))]
    private void Open(DateOnly today)
    {
        Close();
        day = today;
        Directory.CreateDirectory(folder);

        // Known from now on to whoever closes it when one of the next lines fails: forgotten, it would keep the log itself out of its file.
        file = new FileStream(
            Path.Combine(folder, today.ToString(DayFormat, CultureInfo.InvariantCulture) + Extension),
            FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read, bufferSize: 0);
        if (file.Length > 0)
        {
            file.Seek(-1, SeekOrigin.End);
            if (file.ReadByte() != '\n')
            {
                file.WriteByte((byte)'\n'); // The program was killed in the middle of a line: the next one does not go on in it.
            }
        }
    }

    /// <summary>Deletes what is too old, and then the oldest until there is room. A file somebody holds open stays, and counts.</summary>
    private void MakeRoom(FileStream current, long needed)
    {
        var old = new DirectoryInfo(folder).EnumerateFiles("*" + Extension)
            .Select(found => (File: found, Day: DayOf(found), found.Length))
            .Where(found => found.Day is not null && found.Day != day)
            .OrderBy(found => found.Day)
            .ToList();
        others = old.Sum(found => found.Length);
        foreach (var (oldest, its, length) in old)
        {
            if (its > day.AddDays(-MostDays) && others + current.Length + needed <= MostBytes)
            {
                break;
            }

            if (TryDelete(oldest))
            {
                others -= length;
            }
        }

        var most = Math.Max(MostBytes - others, LeastOfToday);
        if (current.Length + needed > most)
        {
            // Half of what it may have, so the next lines do not each ask for room again.
            KeepNewest(current, Math.Max(0, most - needed) / 2);
        }
    }

    /// <summary>A day that alone writes more than all may have: its own oldest lines go.</summary>
    private static void KeepNewest(FileStream current, long bytes)
    {
        var newest = new byte[bytes];
        current.Seek(-bytes, SeekOrigin.End);
        current.ReadExactly(newest);
        var wholeLines = newest.AsSpan(newest.AsSpan().IndexOf((byte)'\n') + 1);

        // Written over the front first and cut off then: killed in between, the program has lost nothing that was to stay.
        current.Position = 0;
        current.Write(wholeLines);
        current.SetLength(wholeLines.Length);
    }

    /// <summary>Null for a file that is none of the log's: it is left alone.</summary>
    private static DateOnly? DayOf(FileInfo found) =>
        DateOnly.TryParseExact(Path.GetFileNameWithoutExtension(found.Name), DayFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var its) ? its : null;

    private static bool TryDelete(FileInfo old)
    {
        try
        {
            old.Delete();
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
