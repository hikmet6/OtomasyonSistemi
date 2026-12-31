using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Jobs;

internal enum JobStartOutcome
{
    Started,

    /// <summary>No job type has the key.</summary>
    Unknown,

    /// <summary>The schedule is not the one the caller saw.</summary>
    Changed,

    /// <summary>The job runs already.</summary>
    Running,
}

/// <summary>
/// The answer to a start by hand. When started, <paramref name="Run"/> is the row as it was written at the start and
/// <paramref name="Completion"/> ends, without ever failing, once the run's end is written and its lock released.
/// </summary>
internal sealed record JobStart(JobStartOutcome Outcome, JobRun? Run = null, Task? Completion = null);

/// <summary>
/// Claims and executes the runs of the scheduled jobs (T2-14, R5, R6). A run holds its job's <see cref="JobLock"/> from before
/// its row is written until its end is, so a row still "running" whose lock can be taken belongs to a run that died.
/// </summary>
internal sealed partial class JobEngine : IDisposable
{
    private readonly JobRegistry registry;
    private readonly IServiceScopeFactory scopes;
    private readonly ILiveSignals live;
    private readonly TimeProvider clock;
    private readonly ILogger<JobEngine> logger;
    private readonly string connectionString;
    private readonly CancellationTokenSource stopping;

    private readonly List<Task> running = [];
    private readonly Lock runningGate = new();

    public JobEngine(
        JobRegistry registry,
        IServiceScopeFactory scopes,
        ILiveSignals live,
        TimeProvider clock,
        IConfiguration configuration,
        IHostApplicationLifetime lifetime,
        ILogger<JobEngine> logger)
    {
        this.registry = registry;
        this.scopes = scopes;
        this.live = live;
        this.clock = clock;
        this.logger = logger;
        connectionString = configuration.GetConnectionString("Otomasyon")
            ?? throw new InvalidOperationException("ConnectionStrings:Otomasyon is not configured.");
        stopping = CancellationTokenSource.CreateLinkedTokenSource(lifetime.ApplicationStopping);
    }

    /// <summary>One pass: marks the runs that died, then starts every due job. Returns the runs it started, without waiting for them.</summary>
    public async Task<IReadOnlyList<Task>> RunDueAsync(CancellationToken cancellationToken)
    {
        // A stopping server claims nothing: the run would be cut at once, and its due time used up.
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping.Token);
        var token = linked.Token;
        List<Task> started = [];
        try
        {
            token.ThrowIfCancellationRequested();
            await RepairAsync(token);
            foreach (var due in await DueAsync(token))
            {
                try
                {
                    if (await ClaimAsync(due, token) is { } run)
                    {
                        started.Add(run);
                    }
                }
                catch (Exception exception) when (!token.IsCancellationRequested)
                {
                    ClaimFailed(logger, exception, due.JobKey);
                }
            }
        }
        catch (Exception) when (token.IsCancellationRequested)
        {
            // What was claimed before the stop is tracked and ends with it.
        }

        return started;
    }

    /// <summary>
    /// Takes the due time of a schedule as a pass read it and starts its run; null when somebody else took it, the schedule
    /// changed meanwhile, or the job still runs (the due time is then skipped, not queued).
    /// </summary>
    internal async Task<Task?> ClaimAsync(JobSchedule seen, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
        var now = clock.GetUtcNow();
        var next = ScheduleCalculator.Next(seen.Frequency, seen.Weekday, seen.DayOfMonth, seen.TimeOfDay, now);
        var due = db.Schedules.Where(s => s.JobKey == seen.JobKey && s.Enabled && s.NextRunAt == seen.NextRunAt);

        var held = await JobLock.TryTakeAsync(connectionString, seen.JobKey, cancellationToken);
        if (held is null)
        {
            // A lock without a running row is held only for a moment (a start being written or refused, a repair): the time stays due.
            await due.Where(s => db.Runs.Any(r => r.JobKey == s.JobKey && r.Status == JobRunStatus.Running))
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextRunAt, next), cancellationToken);
            return null;
        }

        var started = await BeginAsync(db, held, async () =>
        {
            var claimed = await due.Where(s => s.RowVersion == seen.RowVersion)
                .ExecuteUpdateAsync(set => set.SetProperty(s => s.NextRunAt, next), cancellationToken);
            return claimed == 0 ? null : new JobRun
            {
                JobKey = seen.JobKey, Trigger = JobRunTrigger.Scheduled, PlannedFor = seen.NextRunAt, StartedAt = now,
                Status = JobRunStatus.Running, Setting = registry.Find(seen.JobKey)!.Setting is null ? null : seen.Setting,
            };
        }, cancellationToken);
        return started?.Completion;
    }

    /// <summary>Runs a job now with its saved setting, or its default when it was never saved; its plan stays as it is.</summary>
    /// <param name="rowVersion">The schedule the caller saw; null for a job without one.</param>
    public async Task<JobStart> StartAsync(string key, byte[]? rowVersion, Guid? userId, CancellationToken cancellationToken)
    {
        if (registry.Find(key) is not { } definition)
        {
            return new(JobStartOutcome.Unknown);
        }

        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
        if (!await UnchangedAsync())
        {
            return new(JobStartOutcome.Changed);
        }

        if (await JobLock.TryTakeAsync(connectionString, key, cancellationToken) is not { } held)
        {
            return new(JobStartOutcome.Running);
        }

        JobSchedule? schedule = null;
        try
        {
            return await BeginAsync(db, held, async () => !await UnchangedAsync() ? null : new JobRun
            {
                JobKey = key, Trigger = JobRunTrigger.Manual, StartedByUserId = userId, StartedAt = clock.GetUtcNow(), Status = JobRunStatus.Running,
                Setting = definition.Setting is null ? null : schedule is null ? definition.Setting.Default : schedule.Setting,
            }, cancellationToken) ?? new(JobStartOutcome.Changed);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return new(JobStartOutcome.Running);
        }

        async Task<bool> UnchangedAsync()
        {
            schedule = await db.Schedules.AsNoTracking().SingleOrDefaultAsync(s => s.JobKey == key, cancellationToken);
            return schedule is null ? rowVersion is null : rowVersion is not null && schedule.RowVersion.AsSpan().SequenceEqual(rowVersion);
        }
    }

    /// <summary>Asks the runs still going to stop and waits for them, as long as the host allows.</summary>
    public async Task StopAsync(CancellationToken cancellationToken)
    {
        try
        {
            await stopping.CancelAsync();
        }
        catch (ObjectDisposedException)
        {
            // Stopped and disposed by whoever stops the same host, too.
        }

        // A run that does not stop in time dies with the process; the first pass after the start marks it.
        await RunningAsync().WaitAsync(cancellationToken).ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
    }

    /// <summary>Ends when every run now going has ended.</summary>
    internal Task RunningAsync()
    {
        lock (runningGate)
        {
            return Task.WhenAll(running);
        }
    }

    public void Dispose() => stopping.Dispose();

    /// <summary>
    /// Writes a run's row in one transaction with what <paramref name="claim"/> does and starts it. Owns the lock from here on:
    /// it goes to the run, or is released when there is none (<paramref name="claim"/> returned null, or anything failed).
    /// </summary>
    private async Task<JobStart?> BeginAsync(JobsDbContext db, JobLock held, Func<Task<JobRun?>> claim, CancellationToken cancellationToken)
    {
        var handedOver = false;
        try
        {
            await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
            if (await claim() is not { } run)
            {
                return null;
            }

            await EndStaleAsync(db, run.JobKey, cancellationToken);
            db.Add(run);
            await db.SaveChangesAsync(cancellationToken);

            // Not cancellable: a commit cut half way might have been made, and leave a running row behind.
            await transaction.CommitAsync(CancellationToken.None);

            var completion = Launch(run, held);
            handedOver = true;
            return new(JobStartOutcome.Started, run, completion);
        }
        finally
        {
            if (!handedOver)
            {
                await held.DisposeAsync();
            }
        }
    }

    private Task Launch(JobRun run, JobLock held)
    {
        Task task;

        // The run outlives the request that asked for it and must not see its HttpContext.
        using (ExecutionContext.SuppressFlow())
        {
            task = Task.Run(() => ExecuteAsync(run, held));
        }

        lock (runningGate)
        {
            running.RemoveAll(t => t.IsCompleted);
            running.Add(task);
        }

        return task;
    }

    /// <summary>The run itself, from its start signal to its end; never throws.</summary>
    private async Task ExecuteAsync(JobRun run, JobLock held)
    {
        try
        {
            Publish();
            var count = 0;
            var (status, error) = await RunJobAsync(run, total => count = total);
            await using var scope = scopes.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Runs
                .Where(r => r.Id == run.Id && r.Status == JobRunStatus.Running)
                .ExecuteUpdateAsync(
                    set => set
                        .SetProperty(r => r.Status, status)
                        .SetProperty(r => r.Error, error)
                        .SetProperty(r => r.Count, count)
                        .SetProperty(r => r.FinishedAt, clock.GetUtcNow()),
                    CancellationToken.None);
        }
        catch (Exception exception)
        {
            // The row stays "running" without a lock: the next pass marks it interrupted.
            EndNotWritten(logger, exception, run.JobKey, run.Id);
        }
        finally
        {
            await held.DisposeAsync();
            Publish();
        }
    }

    private async Task<(JobRunStatus Status, string? Error)> RunJobAsync(JobRun run, Action<int> counted)
    {
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var job = scope.ServiceProvider.GetServices<IScheduledJob>().Single(j => j.Definition.Key == run.JobKey);
            if (!JobRegistry.Accepts(job.Definition, run.Setting))
            {
                return (JobRunStatus.Failed, JobRunErrors.BadSetting);
            }

            var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
            await job.RunAsync(run.Setting, run.StartedAt, ProgressAsync, stopping.Token);
            return (JobRunStatus.Succeeded, null);

            async Task ProgressAsync(int total, CancellationToken cancellationToken)
            {
                counted(total);
                var owned = await db.Runs.Where(r => r.Id == run.Id && r.Status == JobRunStatus.Running)
                    .ExecuteUpdateAsync(set => set.SetProperty(r => r.Count, total), cancellationToken);
                if (owned == 0)
                {
                    // The lock was lost and somebody ended the row; a second run may be going. Nothing more is deleted, and the row stays theirs.
                    throw new InvalidOperationException("The run no longer owns its row.");
                }
            }
        }
        catch (Exception exception) when (stopping.IsCancellationRequested)
        {
            RunStopped(logger, exception, run.JobKey, run.Id);
            return (JobRunStatus.Interrupted, JobRunErrors.Stopped);
        }
        catch (Exception exception)
        {
            RunFailed(logger, exception, run.JobKey, run.Id);
            return (JobRunStatus.Failed, JobRunErrors.Failed);
        }
    }

    /// <summary>Marks the runs whose process died: their row says "running", but nobody holds the lock.</summary>
    private async Task RepairAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<JobsDbContext>();
        var keys = await db.Runs.Where(r => r.Status == JobRunStatus.Running).Select(r => r.JobKey).ToListAsync(cancellationToken);
        foreach (var key in keys.Where(key => registry.Find(key) is not null))
        {
            try
            {
                if (await JobLock.TryTakeAsync(connectionString, key, cancellationToken) is not { } held)
                {
                    continue;
                }

                await using (held)
                {
                    if (await EndStaleAsync(db, key, cancellationToken) > 0)
                    {
                        Publish();
                    }
                }
            }
            catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
            {
                RepairFailed(logger, exception, key);
            }
        }
    }

    /// <summary>Only for the holder of the job's lock, who knows that no run is going.</summary>
    private Task<int> EndStaleAsync(JobsDbContext db, string key, CancellationToken cancellationToken) =>
        db.Runs.Where(r => r.JobKey == key && r.Status == JobRunStatus.Running).ExecuteUpdateAsync(
            set => set
                .SetProperty(r => r.Status, JobRunStatus.Interrupted)
                .SetProperty(r => r.Error, JobRunErrors.Stale)
                .SetProperty(r => r.FinishedAt, clock.GetUtcNow()),
            cancellationToken);

    private async Task<IReadOnlyList<JobSchedule>> DueAsync(CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        var now = clock.GetUtcNow();
        var due = await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Schedules.AsNoTracking()
            .Where(s => s.Enabled && s.NextRunAt <= now).OrderBy(s => s.NextRunAt).ToListAsync(cancellationToken);

        // The row of a type the application no longer has stays, unread.
        return [.. due.Where(s => registry.Find(s.JobKey) is not null)];
    }

    private void Publish() => live.Publish(new LiveSignal(LiveTopic.Jobs, [], [], []));

    [LoggerMessage(Level = LogLevel.Error, Message = "Starting the due scheduled job {JobKey} failed; the next pass tries again.")]
    private static partial void ClaimFailed(ILogger logger, Exception exception, string jobKey);

    [LoggerMessage(Level = LogLevel.Error, Message = "Marking the dead run of the scheduled job {JobKey} failed; the next pass tries again.")]
    private static partial void RepairFailed(ILogger logger, Exception exception, string jobKey);

    [LoggerMessage(Level = LogLevel.Error, Message = "Run {RunId} of the scheduled job {JobKey} failed.")]
    private static partial void RunFailed(ILogger logger, Exception exception, string jobKey, long runId);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Run {RunId} of the scheduled job {JobKey} was cut by the stopping server.")]
    private static partial void RunStopped(ILogger logger, Exception exception, string jobKey, long runId);

    [LoggerMessage(Level = LogLevel.Error, Message = "The end of run {RunId} of the scheduled job {JobKey} could not be written.")]
    private static partial void EndNotWritten(ILogger logger, Exception exception, string jobKey, long runId);
}
