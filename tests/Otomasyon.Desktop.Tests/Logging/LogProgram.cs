using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Tests.Start;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>The programs of <see cref="LogUnderLoadTests"/> that end badly, each method a different one.</summary>
internal static class LogProgram
{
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

    /// <summary>As the updater ends the program: without a Dispose anywhere.</summary>
    public static void Ends_in_the_middle_of_its_work()
    {
        Say5000Lines(new LogFileProvider(ChildProgram.Folder));
        Environment.Exit(0);
    }

    private static void Say5000Lines(LogFileProvider log)
    {
        var logger = log.CreateLogger("K");
        for (var i = 0; i < 5000; i++)
        {
            logger.LogInformation("{Number}", i);
        }
    }
}
