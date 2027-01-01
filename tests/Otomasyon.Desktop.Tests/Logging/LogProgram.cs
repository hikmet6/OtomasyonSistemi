using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Tests.Start;
using Otomasyon.Desktop.Tests.Windows;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>The programs of <see cref="LogUnderLoadTests"/> and <see cref="UnhandledErrorsTests"/> that end badly, each method a different one.</summary>
internal static class LogProgram
{
    private const uint WithoutDialog = 0x8003;

    public static void Writes_on_eight_threads_until_it_is_killed()
    {
        var log = new LogFileProvider(ChildProgram.Folder);
        for (var thread = 0; thread < 8; thread++)
        {
            var logger = log.CreateLogger($"Thread{thread}");
            new Thread(() =>
            {
                for (var i = 0; ; i++)
                {
                    logger.LogInformation("{Number}", i);
                    if (i % 100 == 0)
                    {
                        Thread.Sleep(1); // As much as the disk takes: this is about the kill, the flood has a test of its own.
                    }
                }
            }) { IsBackground = true }.Start();
        }

        Thread.Sleep(500);
        ChildProgram.Say("hazir");
        ChildProgram.StayUntilKilled();
    }

    /// <summary>On one core, and with more right to it than the thread of the log: that one has its first turn when everything is said.</summary>
    public static void Says_more_than_the_log_keeps_before_that_has_a_turn()
    {
        using var self = Process.GetCurrentProcess();
        self.ProcessorAffinity = 1;
        Thread.CurrentThread.Priority = ThreadPriority.Highest;
        using var log = new LogFileProvider(ChildProgram.Folder);
        Say(log, 20_000);
    }

    /// <summary>As the updater ends the program: without a Dispose anywhere.</summary>
    public static void Ends_in_the_middle_of_its_work()
    {
        Say(new LogFileProvider(ChildProgram.Folder), 5000);
        Environment.Exit(0);
    }

    public static void Dies_of_an_error_nobody_caught()
    {
        SetErrorMode(WithoutDialog);
        var log = new LogFileProvider(ChildProgram.Folder);
        var errors = new UnhandledErrors(new UiThread().Dispatcher, new LoggerFactory([log]).CreateLogger<UnhandledErrors>(), log.WriteOut);
        Say(log, 5000);
        new Thread(() => throw new InvalidOperationException("ölümcül")).Start();
        ChildProgram.StayUntilKilled();
        GC.KeepAlive(errors);
    }

    /// <summary>It logs without a pause, and another program has the file: the log is full. Shortly after the error the file is free again.</summary>
    public static void Dies_while_its_log_is_full()
    {
        SetErrorMode(WithoutDialog);
        var held = new FileStream(Path.Combine(ChildProgram.Folder, $"{DateTime.Now:yyyy-MM-dd}.log"), FileMode.Create, FileAccess.Write, FileShare.None);
        AppDomain.CurrentDomain.UnhandledException += (_, _) => new Thread(() =>
        {
            Thread.Sleep(200);
            held.Dispose();
        }).Start();
        var log = new LogFileProvider(ChildProgram.Folder);
        var errors = new UnhandledErrors(new UiThread().Dispatcher, new LoggerFactory([log]).CreateLogger<UnhandledErrors>(), log.WriteOut);
        new Thread(() => Say(log, int.MaxValue)) { IsBackground = true }.Start();
        Thread.Sleep(500);
        new Thread(() => throw new InvalidOperationException("ölümcül")).Start();
        ChildProgram.StayUntilKilled();
        GC.KeepAlive(errors);
    }

    private static void Say(LogFileProvider log, int lines)
    {
        var logger = log.CreateLogger("K");
        for (var i = 0; i < lines; i++)
        {
            logger.LogInformation("{Number}", i);
        }
    }

    [DllImport("kernel32.dll")]
    private static extern uint SetErrorMode(uint mode);
}
