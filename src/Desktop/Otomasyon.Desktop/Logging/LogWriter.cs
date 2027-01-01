using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Desktop.Logging;

internal sealed record LogEntry(DateTimeOffset Time, LogLevel Level, string Category, string Message, Exception? Exception)
{
    /// <summary>So many directly before this one found no room in the log.</summary>
    public int MissingBefore { get; init; }
}

/// <summary>
/// Writes what is said on all threads on one of its own, so nobody who says something waits for the disk, the window least of all. While the disk does not take
/// it, it keeps what comes, up to a bound that the memory can bear, and counts the rest. What comes again and again is counted too, not written.
/// </summary>
internal sealed class LogWriter : IDisposable
{
    private const int MostWaiting = 10_000;

    /// <summary>Of the messages, 50 MB of memory. An exception is put into words only when it is written.</summary>
    private const int MostCharactersWaiting = 25_000_000;

    /// <summary>Room that only the error gets that ends the program: the log is full exactly when something else goes wrong again and again.</summary>
    private const int ForTheEnd = 100;

    private const int MostAtOnce = 64 * 1024;
    private const int MostOfOne = 200_000;
    private static readonly TimeSpan CountSaidAfter = TimeSpan.FromMinutes(1);
    private static readonly TimeSpan NextTry = TimeSpan.FromSeconds(1);

    /// <summary>Somebody who waits for the log is about to end, and is not held up for longer by a disk that does not answer.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(2);

    /// <summary>Entries, and between them marks of those who want everything before them written.</summary>
    private readonly BlockingCollection<object> waiting = [];

    private readonly LogFolder files;
    private readonly TimeProvider clock;
    private readonly ITimer countIsDue;
    private readonly Thread thread;

    /// <summary>For what waits, and for the count of those that found no room since the last one that did. Nobody has it for longer than a moment.</summary>
    private readonly Lock gate = new();
    private long characters;
    private int missing;

    // From here on the writer's thread alone.
    private readonly StringBuilder text = new();
    private DateOnly day;
    private string? last;
    private DateTimeOffset repeatedAt;
    private int repeats;
    private int missingToSay;

    public LogWriter(string folder, TimeProvider clock)
    {
        files = new LogFolder(folder);
        this.clock = clock;
        day = DayOf(clock.GetLocalNow()); // From the start: what is written first may be a count of missing entries.
        countIsDue = clock.CreateTimer(_ => Offer(new TaskCompletionSource()), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        thread = new Thread(Run) { IsBackground = true, Name = "Log" };
        thread.Start();
    }

    public void Add(LogEntry entry)
    {
        lock (gate)
        {
            // The next one that finds room takes the count along, so it is said where they are missing.
            if (HasRoomFor(entry) && Offer(entry with { MissingBefore = missing }))
            {
                missing = 0;
                characters += entry.Message.Length;
            }
            else
            {
                missing++;
            }
        }
    }

    /// <summary>Waits until everything said so far is written, a short while at most.</summary>
    public void WriteOut()
    {
        var written = new TaskCompletionSource();
        if (Offer(written))
        {
            written.Task.Wait(Patience);
        }
    }

    public void Dispose()
    {
        waiting.CompleteAdding();
        thread.Join(Patience);
        countIsDue.Dispose();
    }

    private bool HasRoomFor(LogEntry entry)
    {
        if (entry.Level == LogLevel.Critical)
        {
            return waiting.Count < MostWaiting + ForTheEnd;
        }

        // Once it is full, nothing gets in until half is written: one gap and then many in a row, not a gap before every one.
        var share = missing == 0 ? 1 : 2;
        return waiting.Count < MostWaiting / share && characters < MostCharactersWaiting / share;
    }

    private bool Offer(object next)
    {
        try
        {
            waiting.Add(next);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false; // The log has ended; whoever still says something must not notice.
        }
    }

    private void Run()
    {
        foreach (var next in waiting.GetConsumingEnumerable())
        {
            var mark = next as TaskCompletionSource;
            if (next is LogEntry entry)
            {
                Take(entry);
                lock (gate)
                {
                    characters -= entry.Message.Length;
                }
            }

            var isLast = waiting.Count == 0;
            if (isLast)
            {
                TakeOverMissing();
            }

            if (mark is not null || (isLast && missingToSay > 0))
            {
                SayRepeats();
                SayMissing(clock.GetLocalNow());
            }

            if (mark is not null || isLast || text.Length >= MostAtOnce)
            {
                Save();
            }

            mark?.SetResult();
        }

        TakeOverMissing();
        SayRepeats();
        SayMissing(clock.GetLocalNow());
        Save();
        files.Close();
    }

    /// <summary>When nobody came after them who would have taken the count along.</summary>
    private void TakeOverMissing()
    {
        lock (gate)
        {
            missingToSay += missing;
            missing = 0;
        }
    }

    private void Take(LogEntry entry)
    {
        var today = DayOf(entry.Time);
        if (today != day)
        {
            SayRepeats();
            Save();

            // Each file can be read alone: what goes on over midnight stands in the new one in full once more.
            (day, last) = (today, null);
        }

        var words = Secrets.TakeOut($"{entry.Level} {entry.Category}: {entry.Message.ReplaceLineEndings(" ")}{Below(entry.Exception)}");
        if (words.Length > MostOfOne)
        {
            words = $"{words[..MostOfOne]} (cut: it had {words.Length} characters)"; // One alone must not fill what the whole log may have.
        }

        missingToSay += entry.MissingBefore;
        if (words == last)
        {
            repeatedAt = entry.Time;
            if (repeats++ == 0)
            {
                countIsDue.Change(CountSaidAfter, Timeout.InfiniteTimeSpan);
            }

            return;
        }

        SayRepeats();
        SayMissing(entry.Time);
        last = words;
        Line(entry.Time, words);
    }

    private void SayRepeats()
    {
        if (repeats > 0)
        {
            Line(repeatedAt, $"(the entry above came {repeats} times more)");
            repeats = 0;
        }
    }

    private void SayMissing(DateTimeOffset at)
    {
        if (missingToSay > 0)
        {
            Line(at, $"({missingToSay} entries are missing here: they came faster than they could be written)");
            (missingToSay, last) = (0, null); // "The entry above" is this line now.
        }
    }

    private void Save()
    {
        if (text.Length == 0)
        {
            return;
        }

        var bytes = Encoding.UTF8.GetBytes(text.ToString());
        text.Clear();
        while (!TryAppend(bytes) && !waiting.IsAddingCompleted)
        {
            var today = DayOf(clock.GetLocalNow());
            if (day == today)
            {
                Thread.Sleep(NextTry);
            }

            // A file may refuse for good. What is left of a day that is over goes to the next one's then; every line has its date.
            day = today;
        }
    }

    private bool TryAppend(byte[] bytes)
    {
        try
        {
            files.Append(day, bytes);
            return true;
        }
        catch (Exception)
        {
            // Full, gone, held by another program: there is no place left to say it. The file is opened anew for the next try.
            files.Close();
            return false;
        }
    }

    private static DateOnly DayOf(DateTimeOffset time) => DateOnly.FromDateTime(time.DateTime);

    private void Line(DateTimeOffset time, string words) =>
        text.Append(time.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture)).Append(' ').AppendLine(words);

    /// <summary>Set in, so that a line that begins with a time is always an entry.</summary>
    private static string Below(Exception? exception)
    {
        if (exception is null)
        {
            return "";
        }

        string words;
        try
        {
            words = exception.ToString();
        }
        catch (Exception failure)
        {
            words = $"{exception.GetType()} ({failure.GetType()} while it was put into words)";
        }

        var newLine = Environment.NewLine + "    ";
        return newLine + words.ReplaceLineEndings(newLine);
    }
}
