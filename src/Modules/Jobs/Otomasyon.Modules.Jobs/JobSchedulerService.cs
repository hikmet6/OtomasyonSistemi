using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Otomasyon.Modules.Jobs;

/// <summary>
/// Looks for due jobs every half minute (T2-14, R14). A failing pass is logged and the loop goes on. Stopping, it ends the
/// runs still going, also those started by hand where the loop itself is switched off (<c>Jobs:SchedulerEnabled</c>).
/// </summary>
internal sealed partial class JobSchedulerService(
    JobEngine engine, IConfiguration configuration, TimeProvider clock, ILogger<JobSchedulerService> logger) : BackgroundService
{
    private static readonly TimeSpan Tick = TimeSpan.FromSeconds(30);

    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        await base.StopAsync(cancellationToken);
        await engine.StopAsync(cancellationToken);
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!configuration.GetValue("Jobs:SchedulerEnabled", true))
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await engine.RunDueAsync(stoppingToken);
            }
            catch (Exception exception)
            {
                PassFailed(logger, exception);
            }

            try
            {
                await Task.Delay(Tick, clock, stoppingToken);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Error, Message = "Looking for due scheduled jobs failed; the next pass tries again.")]
    private static partial void PassFailed(ILogger logger, Exception exception);
}
