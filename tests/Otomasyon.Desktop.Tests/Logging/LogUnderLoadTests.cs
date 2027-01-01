using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Tests.Start;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>The log on a bad day: more than the disk takes, a disk that takes nothing, a program that dies.</summary>
public sealed partial class LogUnderLoadTests : IDisposable
{
    private readonly TempFolder temp = new();

    private string Folder => temp.Of("Gunluk");

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => temp.Dispose();

    [Fact]
    public void A_flood_from_eight_threads_holds_nobody_up_and_what_is_missing_is_counted()
    {
        const int Each = 50_000;
        var clock = new ManualClock();
        var longest = new long[8];
        using (var log = new LogFileProvider(Folder, clock))
        {
            var threads = Enumerable.Range(0, 8).Select(thread => new Thread(() =>
            {
                var logger = log.CreateLogger($"Thread{thread}");
                for (var i = 0; i < Each; i++)
                {
                    var before = Stopwatch.GetTimestamp();
                    logger.LogInformation("{Number}", i);
                    longest[thread] = Math.Max(longest[thread], Stopwatch.GetTimestamp() - before);
                }
            })).ToList();
            threads.ForEach(thread => thread.Start());
            threads.ForEach(thread => thread.Join());
        }

        var lines = LogReader.Lines(Path.Combine(Folder, "2027-01-01.log"));
        var (written, missing) = Count(lines);
        var gaps = lines.Length - written;
        TestContext.Current.TestOutputHelper!.WriteLine(
            $"written {written}, missing {missing} in {gaps} places, longest call {longest.Max() * 1000.0 / Stopwatch.Frequency:0.0} ms");
        Assert.Equal(8 * Each, written + missing);
        Assert.InRange(gaps, 0, written / 5_000);
        Assert.InRange(TimeSpan.FromSeconds((double)longest.Max() / Stopwatch.Frequency), TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    /// <summary>Another program, a virus scanner say, has the file to itself for a while.</summary>
    [Fact]
    public async Task What_cannot_be_written_now_holds_nobody_up_and_is_written_later()
    {
        const int Said = 20_000;
        var file = Path.Combine(Folder, "2027-01-01.log");
        Directory.CreateDirectory(Folder);
        using var log = new LogFileProvider(Folder, new ManualClock());
        await using (new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            AssertNobodyIsHeldUp(log.CreateLogger("Thread0"), Said);
            log.WriteOut(); // Gives up after a while.
        }

        await LogReader.WaitForAsync(file, lines => lines.Any(line => line.Contains("missing", StringComparison.Ordinal)));
        log.WriteOut();
        var (written, missing) = Count(LogReader.Lines(file));

        TestContext.Current.TestOutputHelper!.WriteLine($"written {written}, missing {missing}");
        Assert.Equal(Said, written + missing);
        Assert.InRange(written, 10_000, Said - 1);
    }

    /// <summary>Protected, or held by a program that does not end: that is no reason for the next days to be without a log.</summary>
    [Fact]
    public async Task What_the_file_of_a_day_does_not_take_goes_to_the_next_when_the_day_is_over()
    {
        var clock = new ManualClock();
        Directory.CreateDirectory(Folder);
        using var log = new LogFileProvider(Folder, clock);
        await using var held = new FileStream(Path.Combine(Folder, "2027-01-01.log"), FileMode.Create, FileAccess.Write, FileShare.None);
        log.CreateLogger("K").LogInformation("Akşam");
        log.WriteOut(); // Gives up after a while.

        clock.Advance(TimeSpan.FromHours(9));
        log.CreateLogger("K").LogInformation("Sabah");

        Assert.Equal(
            ["2027-01-01 15:20:01.123 Information K: Akşam", "2027-01-02 00:20:01.123 Information K: Sabah"],
            await LogReader.WaitForAsync(Path.Combine(Folder, "2027-01-02.log"), lines => lines.Length == 2));
    }

    /// <summary>Ten thousand entries of everyday size are little, ten thousand as long as an entry may be are four gigabytes.</summary>
    [Fact]
    public async Task What_waits_for_the_disk_is_bounded_by_its_size_too()
    {
        const int Said = 2_000;
        var file = Path.Combine(Folder, "2027-01-01.log");
        Directory.CreateDirectory(Folder);
        using var log = new LogFileProvider(Folder, new ManualClock());
        var logger = log.CreateLogger("K");
        var page = new string('x', 200_000);
        await using (new FileStream(file, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            for (var i = 0; i < Said; i++)
            {
                logger.Log(LogLevel.Information, 0, page, exception: null, (words, _) => words);
            }
        }

        string? missing = null;
        await LogReader.WaitForAsync(file, lines => (missing = lines.FirstOrDefault(line => Missing().IsMatch(line))) is not null);
        Assert.InRange(int.Parse(Missing().Match(missing!).Groups[1].Value), Said - 130, Said - 120);
    }

    /// <summary>Whoever reads the log looks for what is missing where the line about it stands.</summary>
    [Fact]
    public async Task What_is_missing_is_said_where_it_is_missing()
    {
        using var log = new LogFileProvider(Folder, new ManualClock());
        var logger = log.CreateLogger("K");
        var (first, second, third) = (new Gate(), new Gate(), new Gate());

        // While the writer stands at the first gate, 10 000 find room: 5000 numbers, the second gate and 4999 numbers.
        logger.LogError(first, "Kapı");
        await first.Reached.WaitAsync(Ct);
        Say(0, 5_000);
        logger.LogError(second, "Kapı");
        Say(5_000, 15_000);

        // Now half of them, so the next one finds room before the writer has come to the end of the others.
        first.Open();
        await second.Reached.WaitAsync(Ct);
        Say(15_000, 15_001);
        second.Open();

        // And once more with nobody after them.
        logger.LogError(third, "Kapı");
        await third.Reached.WaitAsync(Ct);
        Say(15_001, 30_000);
        third.Open();
        log.WriteOut();

        var lines = LogReader.Lines(Path.Combine(Folder, "2027-01-01.log")).Where(line => !line.EndsWith("kapı", StringComparison.OrdinalIgnoreCase)).Select(Words).ToArray();
        Assert.Equal(
            [
                .. Numbers(0, 9_999), "(5001 entries are missing here", .. Numbers(15_000, 25_001), "(4999 entries are missing here",
            ],
            lines);

        void Say(int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                logger.LogInformation("{Number}", i);
            }
        }

        static IEnumerable<string> Numbers(int from, int to) => Enumerable.Range(from, to - from).Select(number => $"Information K: {number}");

        static string Words(string line) => line["2027-01-01 15:20:01.123 ".Length..].Split(": they")[0];
    }

    /// <summary>On a busy computer the thread of the log may have to wait for its first turn until more is said than it keeps.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task What_is_said_before_the_log_has_its_first_turn_is_written_or_counted(bool isSecondDay)
    {
        string[] before = isSecondDay ? [$"{DateTime.Now.AddDays(-1):yyyy-MM-dd}.log"] : [];
        Array.ForEach(before, name => File.WriteAllText(temp.Of(name), "dün\r\n"));
        using var program = new ChildProgram(LogProgram.Says_more_than_the_log_keeps_before_that_has_a_turn, temp.Path);
        await program.EndAsync();

        var files = temp.Files();
        Assert.Equal([.. before, $"{DateTime.Now:yyyy-MM-dd}.log"], files);
        var (written, missing) = Count(LogReader.Lines(temp.Of(files[^1])));
        Assert.Equal(20_000, written + missing);
        Assert.NotEqual(0, missing);
    }

    [Fact]
    public void Where_there_is_no_folder_to_be_had_the_program_goes_on()
    {
        File.WriteAllText(Folder, "a file in the way");
        var log = new LogFileProvider(Folder);
        AssertNobodyIsHeldUp(log.CreateLogger("K"), 20_000);

        var clock = Stopwatch.StartNew();
        log.Dispose();

        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(5));
        Assert.Equal("a file in the way", File.ReadAllText(Folder));
    }

    /// <summary>What it said until shortly before is there, every line whole but the one it died in, and the next start goes on below it.</summary>
    [Fact]
    public async Task A_program_that_is_killed_while_it_writes_leaves_whole_lines()
    {
        using var program = new ChildProgram(LogProgram.Writes_on_eight_threads_until_it_is_killed, temp.Path);
        await program.HearAsync("hazir");
        var file = Directory.GetFiles(temp.Path, "*.log").Single();
        var before = LogReader.Lines(file).Length;
        await Task.Delay(100, Ct);
        await program.KillAsync();

        var (written, missing) = Count(LogReader.Lines(file));
        TestContext.Current.TestOutputHelper!.WriteLine($"{before} lines before, {written} after the kill, missing {missing}");
        Assert.True(written > before);
        Assert.Equal(0, missing);

        using (var log = new LogFileProvider(temp.Path))
        {
            log.CreateLogger("K").LogInformation("Bir sonraki başlangıç");
        }

        Assert.EndsWith(" Information K: Bir sonraki başlangıç", LogReader.Lines(file)[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_program_that_ends_itself_without_a_word_to_the_log_has_everything_written()
    {
        using var program = new ChildProgram(LogProgram.Ends_in_the_middle_of_its_work, temp.Path);
        await program.EndAsync();

        Assert.Equal((5000, 0), Count(LogReader.Lines(Directory.GetFiles(temp.Path, "*.log").Single())));
    }

    /// <summary>Says numbered lines, far more than the log keeps when it cannot write; stops when that takes too long, as one that waits would wait for hours.</summary>
    private static void AssertNobodyIsHeldUp(ILogger logger, int lines)
    {
        var clock = Stopwatch.StartNew();
        for (var i = 0; i < lines && clock.Elapsed < TimeSpan.FromSeconds(1); i++)
        {
            logger.LogInformation("{Number}", i);
        }

        Assert.InRange(clock.Elapsed, TimeSpan.Zero, TimeSpan.FromSeconds(1));
    }

    /// <summary>Every line is whole, and each thread's numbers come in their order and without a gap the log does not own up to.</summary>
    private static (int Written, int Missing) Count(string[] lines)
    {
        var missing = 0;
        var next = new Dictionary<string, int>();
        var gaps = 0;
        foreach (var line in lines)
        {
            if (Missing().Match(line) is { Success: true } said)
            {
                missing += int.Parse(said.Groups[1].Value);
                continue;
            }

            var entry = Entry().Match(line);
            Assert.True(entry.Success, $"Not a whole line: \"{line}\"");
            var (thread, number) = (entry.Groups[1].Value, int.Parse(entry.Groups[2].Value));
            Assert.InRange(number, next.GetValueOrDefault(thread), int.MaxValue);
            gaps += number - next.GetValueOrDefault(thread);
            next[thread] = number + 1;
        }

        Assert.InRange(gaps, 0, missing);
        return (lines.Length - lines.Count(line => Missing().IsMatch(line)), missing);
    }

    /// <summary>Holds the thread up that puts it into words, and that is the log's own. What waits for it goes on on another one.</summary>
    private sealed class Gate : Exception
    {
        private readonly TaskCompletionSource reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly ManualResetEventSlim open = new();

        public Task Reached => reached.Task;

        public void Open() => open.Set();

        public override string ToString()
        {
            reached.SetResult();
            open.Wait(TimeSpan.FromSeconds(20));
            return "kapı";
        }
    }

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} Information (\w+): (\d+)$")]
    private static partial Regex Entry();

    [GeneratedRegex(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d\.\d{3} \((\d+) entries are missing here: ")]
    private static partial Regex Missing();
}
