using System.Text;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>Fourteen days and twenty megabytes together, the oldest go first; the clock stands on 1 January 2027.</summary>
public sealed class LogLimitsTests : IDisposable
{
    private const int Megabyte = 1024 * 1024;

    private readonly TempFolder temp = new();
    private readonly ManualClock clock = new();

    public LogLimitsTests() => Directory.CreateDirectory(temp.Of("Gunluk"));

    public void Dispose() => temp.Dispose();

    [Fact]
    public void Of_twenty_days_the_last_fourteen_stay()
    {
        foreach (var back in Enumerable.Range(1, 20))
        {
            Write(new DateOnly(2027, 1, 1).AddDays(-back), "eski");
        }

        Log("bugün");

        Assert.Equal(14, Files().Length);
        Assert.Equal(("2026-12-19.log", "2027-01-01.log"), (Files()[0], Files()[^1]));
    }

    [Fact]
    public void Over_midnight_the_day_that_has_become_too_old_goes_while_the_program_runs()
    {
        Write(new DateOnly(2026, 12, 19), "on dördüncü gün");
        using var log = new LogFileProvider(temp.Of("Gunluk"), clock);
        log.CreateLogger("K").LogInformation("bugün");
        log.WriteOut();
        Assert.Equal(["2026-12-19.log", "2027-01-01.log"], Files());

        clock.Advance(TimeSpan.FromHours(9));
        log.CreateLogger("K").LogInformation("yarın");
        log.WriteOut();

        Assert.Equal(["2027-01-01.log", "2027-01-02.log"], Files());
    }

    [Fact]
    public void Of_too_many_megabytes_the_oldest_days_go()
    {
        foreach (var back in Enumerable.Range(1, 5))
        {
            Write(new DateOnly(2027, 1, 1).AddDays(-back), 6 * Megabyte);
        }

        Log("bugün");

        Assert.Equal(["2026-12-29.log", "2026-12-30.log", "2026-12-31.log", "2027-01-01.log"], Files());
    }

    [Fact]
    public void While_it_writes_a_lot_the_oldest_days_go_and_then_its_own_first_lines()
    {
        Write(new DateOnly(2026, 12, 30), 9 * Megabyte);
        Write(new DateOnly(2026, 12, 31), 9 * Megabyte);
        using var log = new LogFileProvider(temp.Of("Gunluk"), clock);
        var logger = log.CreateLogger("K");
        var filler = new string('x', 100_000);

        Fill(from: 0, to: 15); // 18 MB + 1.5 MB
        Assert.Equal(3, Files().Length);

        Fill(from: 15, to: 30);
        Assert.Equal(["2026-12-31.log", "2027-01-01.log"], Files());

        Fill(from: 30, to: 1000);
        Assert.Equal(["2027-01-01.log"], Files());

        // What stays are whole lines, the newest without a gap.
        var numbers = LogReader.Lines(temp.Of("Gunluk", "2027-01-01.log")).Select(line => int.Parse(line.Split(": ")[1].Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(numbers[0], 1000 - numbers[0]), numbers);
        Assert.InRange(numbers.Length, 90, 210);

        void Fill(int from, int to)
        {
            for (var i = from; i < to; i++)
            {
                logger.LogInformation("{Number} {Filler}", i, filler);
                log.WriteOut();
                Assert.InRange(Size(), 0, 20 * Megabyte);
            }
        }
    }

    [Fact]
    public void Each_line_of_the_new_half_is_whole()
    {
        // Today's file is full before the program starts: it grew up to here in an earlier run.
        var line = "2027-01-01 08:00:00.000 Information K: ğüşiöç 0123456789\r\n";
        Write(new DateOnly(2027, 1, 1), string.Concat(Enumerable.Repeat(line, (20 * Megabyte / Encoding.UTF8.GetByteCount(line)) + 1)));

        Log("yeni");

        var lines = LogReader.Lines(temp.Of("Gunluk", "2027-01-01.log"));
        Assert.All(lines[..^1], kept => Assert.Equal(line, kept + "\r\n"));
        Assert.EndsWith("yeni", lines[^1], StringComparison.Ordinal);
        Assert.InRange(Size(), 9 * Megabyte, 11 * Megabyte);
    }

    [Fact]
    public void A_file_somebody_holds_open_stays_and_counts()
    {
        Write(new DateOnly(2026, 11, 1), 8 * Megabyte);
        Write(new DateOnly(2026, 12, 30), 8 * Megabyte);
        Write(new DateOnly(2026, 12, 31), 8 * Megabyte);
        using (new FileStream(temp.Of("Gunluk", "2026-11-01.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            Log("bugün");
            Assert.Equal(["2026-11-01.log", "2026-12-31.log", "2027-01-01.log"], Files());
        }

        Log("sonra");
        Assert.Equal(["2026-12-31.log", "2027-01-01.log"], Files());
    }

    /// <summary>They cannot go, and there is no room beside them: today's own lines are the last that may be given up for that.</summary>
    [Fact]
    public void Beside_files_that_somebody_holds_open_today_keeps_a_little_room()
    {
        Write(new DateOnly(2026, 12, 31), 20 * Megabyte);
        using var held = new FileStream(temp.Of("Gunluk", "2026-12-31.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var log = new LogFileProvider(temp.Of("Gunluk"), clock);
        for (var i = 0; i < 50; i++)
        {
            log.CreateLogger("K").LogInformation("{Number} {Filler}", i, new string('x', 100_000));
            log.WriteOut();
        }

        var numbers = LogReader.Lines(temp.Of("Gunluk", "2027-01-01.log")).Select(line => int.Parse(line.Split(": ")[1].Split(' ')[0])).ToArray();
        Assert.Equal(Enumerable.Range(numbers[0], 50 - numbers[0]), numbers);
        Assert.InRange(numbers.Length, 4, 10);
    }

    [Fact]
    public void What_is_not_the_logs_own_is_left_alone()
    {
        File.WriteAllBytes(temp.Of("Gunluk", "not.log"), new byte[21 * Megabyte]);
        File.WriteAllBytes(temp.Of("Gunluk", "2020-01-01.txt"), new byte[1]);
        File.WriteAllBytes(temp.Of("Gunluk", "2020-01-01 kopya.log"), new byte[1]);
        Write(new DateOnly(2026, 12, 31), "dün");

        Log("bugün");

        Assert.Equal(["2020-01-01 kopya.log", "2020-01-01.txt", "2026-12-31.log", "2027-01-01.log", "not.log"], Files());
    }

    /// <summary>The line the program was killed in stays as it is, and the next one is not lost in it.</summary>
    [Fact]
    public void After_a_line_that_was_cut_a_new_one_begins()
    {
        Write(new DateOnly(2027, 1, 1), "2027-01-01 08:00:00.000 Information K: yarım ka");

        Log("bugün");
        Log("bir daha");

        Assert.Equal(
            "2027-01-01 08:00:00.000 Information K: yarım ka\n2027-01-01 15:20:01.123 Information K: bugün\r\n2027-01-01 15:20:01.123 Information K: bir daha\r\n",
            LogReader.Text(temp.Of("Gunluk", "2027-01-01.log")));
    }

    /// <summary>A full disk does not take even the end of the line that was cut. As soon as there is room, the log goes on.</summary>
    [Fact]
    public async Task What_goes_wrong_right_after_its_file_is_opened_does_not_lock_the_log_out_of_it()
    {
        const string Cut = "2027-01-01 08:00:00.000 Information K: yarım ka";
        Write(new DateOnly(2027, 1, 1), Cut);
        using var log = new LogFileProvider(temp.Of("Gunluk"), clock);
        using (var other = new FileStream(temp.Of("Gunluk", "2027-01-01.log"), FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            other.Lock(other.Length, 1000); // Nothing can be written behind the line.
            log.CreateLogger("K").LogInformation("bugün");
            log.WriteOut(); // Gives up after a while.
        }

        var lines = await LogReader.WaitForAsync(temp.Of("Gunluk", "2027-01-01.log"), lines => lines.Length == 1);
        Assert.Equal([$"{Cut}\n2027-01-01 15:20:01.123 Information K: bugün"], lines);
    }

    private void Log(string words)
    {
        using var log = new LogFileProvider(temp.Of("Gunluk"), clock);
        log.CreateLogger("K").LogInformation("{Words}", words);
    }

    private void Write(DateOnly day, string words) => File.WriteAllText(temp.Of("Gunluk", $"{day:yyyy-MM-dd}.log"), words);

    private void Write(DateOnly day, int bytes)
    {
        using var file = File.Create(temp.Of("Gunluk", $"{day:yyyy-MM-dd}.log"));
        file.SetLength(bytes);
    }

    private string[] Files() => temp.Files("Gunluk");

    private long Size() => Files().Sum(name => new FileInfo(temp.Of("Gunluk", name)).Length);
}
