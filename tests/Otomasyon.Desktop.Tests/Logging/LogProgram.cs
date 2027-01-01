using Microsoft.Extensions.Logging;
using Otomasyon.Desktop.Logging;
using Otomasyon.Desktop.Tests.Start;

namespace Otomasyon.Desktop.Tests.Logging;

/// <summary>The programs of <see cref="LogUnderLoadTests"/> that end badly, each explicit "test" a different one.</summary>
public sealed class LogProgram
{
    [Fact(Explicit = true)]
    public void Writes_on_eight_threads_until_it_is_killed()
    {
        if (ChildProgram.Folder is not { } folder)
        {
            return;
        }

        var log = new LogFileProvider(folder);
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
    [Fact(Explicit = true)]
    public void Ends_in_the_middle_of_its_work()
    {
        if (ChildProgram.Folder is not { } folder)
        {
            return;
        }

        var logger = new LogFileProvider(folder).CreateLogger("K");
        for (var i = 0; i < 5000; i++)
        {
            logger.LogInformation("{Number}", i);
        }

        Environment.Exit(0);
    }
}
