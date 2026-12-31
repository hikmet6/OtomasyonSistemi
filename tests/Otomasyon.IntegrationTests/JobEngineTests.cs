using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The engine of the scheduled jobs (T2-14, R5, R6, R8, R14): one run per due time, never two at once, every run's end
/// written. A test drives one pass itself and waits for the runs the pass returns.
/// </summary>
public sealed class JobEngineTests(JobsApiFactory factory) : IClassFixture<JobsApiFactory>, IAsyncLifetime
{
    /// <summary>Only a broken test waits this long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private JobEngine Engine => factory.Engine;

    private FakeJob Job => factory.Job;

    public async ValueTask InitializeAsync() => await factory.ResetAsync(Ct);

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    /// <summary>A daily schedule at 03:00, due since a minute ago unless told otherwise.</summary>
    private Task<JobSchedule> PlannedAsync(string key, DateTimeOffset? next = null, bool enabled = true, int? setting = 60) =>
        PlannedAsync(factory, key, next, enabled, setting);

    private static async Task<JobSchedule> PlannedAsync(
        JobsApiFactory factory, string key, DateTimeOffset? next = null, bool enabled = true, int? setting = 60)
    {
        var schedule = new JobSchedule
        {
            JobKey = key, Enabled = enabled, Frequency = JobFrequency.Daily, TimeOfDay = new TimeOnly(3, 0), Setting = setting,
            NextRunAt = next ?? factory.Clock.GetUtcNow().AddMinutes(-1),
        };
        await factory.JobsAsync(db =>
        {
            db.Add(schedule);
            return db.SaveChangesAsync(Ct);
        });
        return schedule;
    }

    private Task<JobSchedule> ScheduleAsync(string key) => factory.JobsAsync(db => db.Schedules.AsNoTracking().SingleAsync(s => s.JobKey == key, Ct));

    private Task<List<JobRun>> RunsAsync() => RunsAsync(factory);

    private static Task<List<JobRun>> RunsAsync(JobsApiFactory factory) =>
        factory.JobsAsync(db => db.Runs.AsNoTracking().OrderBy(r => r.Id).ToListAsync(Ct));

    /// <summary>One pass and the end of every run it started; the number of runs.</summary>
    private async Task<int> PassAsync()
    {
        var runs = await Engine.RunDueAsync(Ct);
        await Task.WhenAll(runs).WaitAsync(Patience, Ct);
        return runs.Count;
    }

    private async Task<JobRun> StaleRunAsync()
    {
        var stale = new JobRun
        {
            JobKey = Job.Definition.Key, Trigger = JobRunTrigger.Scheduled, StartedAt = factory.Clock.GetUtcNow().AddHours(-1), Status = JobRunStatus.Running, Count = 7,
        };
        await factory.JobsAsync(db =>
        {
            db.Add(stale);
            return db.SaveChangesAsync(Ct);
        });
        return stale;
    }

    private static DateTimeOffset NextAfter(DateTimeOffset instant) => ScheduleCalculator.Next(JobFrequency.Daily, null, null, new TimeOnly(3, 0), instant);

    [Fact]
    public async Task A_due_job_runs_once_and_gets_the_next_time()
    {
        var planned = await PlannedAsync(Job.Definition.Key);
        Job.Body = async call =>
        {
            await call.Progress(500, call.Stopping);
            await call.Progress(620, call.Stopping);
        };

        Assert.Equal(1, await PassAsync());
        Assert.Equal(0, await PassAsync());

        var run = Assert.Single(await RunsAsync());
        Assert.Equal(
            (JobRunTrigger.Scheduled, JobRunStatus.Succeeded, 620, 60, planned.NextRunAt, null, null, false),
            (run.Trigger, run.Status, run.Count, run.Setting, run.PlannedFor, run.StartedByUserId, run.Error, run.Late));
        Assert.True(run.FinishedAt >= run.StartedAt);
        var call = Assert.Single(Job.Calls);
        Assert.Equal((60, run.StartedAt), (call.Setting, call.Now));
        var after = await ScheduleAsync(Job.Definition.Key);
        Assert.Equal(NextAfter(run.StartedAt), after.NextRunAt);
        Assert.Equal(planned.RowVersion, after.RowVersion);
        Assert.Equal(2, factory.Signals.Count);
    }

    [Fact]
    public async Task Missed_times_make_one_late_run()
    {
        await PlannedAsync(Job.Definition.Key, factory.Clock.GetUtcNow().AddDays(-5));

        Assert.Equal(1, await PassAsync());
        Assert.Equal(0, await PassAsync());

        var run = Assert.Single(await RunsAsync());
        Assert.True(run.Late);
        Assert.True((await ScheduleAsync(Job.Definition.Key)).NextRunAt > factory.Clock.GetUtcNow());

        factory.Clock.Offset = TimeSpan.FromDays(1);
        Assert.Equal(1, await PassAsync());
    }

    [Fact]
    public async Task A_job_that_is_off_never_runs()
    {
        await PlannedAsync(Job.Definition.Key, enabled: false);

        Assert.Equal(0, await PassAsync());
        Assert.Empty(await RunsAsync());
    }

    [Fact]
    public async Task Two_passes_at_once_make_one_run()
    {
        var gate = Job.Hold();
        await PlannedAsync(Job.Definition.Key);

        var passes = await Task.WhenAll(Engine.RunDueAsync(Ct), Engine.RunDueAsync(Ct), Engine.RunDueAsync(Ct));

        var run = Assert.Single(passes.SelectMany(runs => runs));
        gate.Opened.SetResult();
        await run.WaitAsync(Patience, Ct);
        Assert.Single(await RunsAsync());
        Assert.Single(Job.Calls);
    }

    [Fact]
    public async Task A_due_time_read_before_another_pass_took_it_is_not_run_again()
    {
        var seen = await PlannedAsync(Job.Definition.Key);
        Assert.Equal(1, await PassAsync());

        Assert.Null(await Engine.ClaimAsync(seen, Ct));
        Assert.Single(await RunsAsync());
        Assert.Equal(1, await FreeAsync());
    }

    [Fact]
    public async Task A_schedule_saved_after_the_pass_read_it_is_not_claimed()
    {
        var seen = await PlannedAsync(Job.Definition.Key);
        await factory.JobsAsync(db => db.Schedules.ExecuteUpdateAsync(set => set.SetProperty(s => s.RowVersion, JobSchedule.NewRowVersion()), Ct));

        Assert.Null(await Engine.ClaimAsync(seen, Ct));
        Assert.Empty(await RunsAsync());
        Assert.Equal(1, await PassAsync());
    }

    [Fact]
    public async Task A_due_time_while_it_runs_is_skipped()
    {
        var gate = Job.Hold();
        var started = await Engine.StartAsync(Job.Definition.Key, null, null, Ct);
        await gate.Started.Task.WaitAsync(Patience, Ct);
        await PlannedAsync(Job.Definition.Key);

        Assert.Equal(0, await PassAsync());

        Assert.True((await ScheduleAsync(Job.Definition.Key)).NextRunAt > factory.Clock.GetUtcNow());
        gate.Opened.SetResult();
        await started.Completion!.WaitAsync(Patience, Ct);
        Assert.Equal(0, await PassAsync());
        Assert.Equal(JobRunStatus.Succeeded, Assert.Single(await RunsAsync()).Status);
    }

    [Fact]
    public async Task A_held_lock_stops_a_second_run()
    {
        var planned = await PlannedAsync(Job.Definition.Key);
        await using (var held = await factory.LockAsync(Job, Ct))
        {
            Assert.NotNull(held);
            Assert.Null(await factory.LockAsync(Job, Ct));
            Assert.Equal(0, await PassAsync());
            Assert.Equal(JobStartOutcome.Running, (await Engine.StartAsync(Job.Definition.Key, planned.RowVersion, null, Ct)).Outcome);
        }

        // Nothing ran, so the due time was not used up.
        Assert.Empty(await RunsAsync());
        Assert.Equal(1, await PassAsync());
    }

    [Fact]
    public async Task A_running_row_without_a_lock_is_marked_interrupted()
    {
        var stale = await StaleRunAsync();
        await using (await factory.LockAsync(Job, Ct))
        {
            Assert.Equal(0, await PassAsync());
            Assert.Equal(JobRunStatus.Running, Assert.Single(await RunsAsync()).Status);
        }

        Assert.Equal(0, await PassAsync());

        var run = Assert.Single(await RunsAsync());
        Assert.Equal((stale.Id, JobRunStatus.Interrupted, 7, JobRunErrors.Stale), (run.Id, run.Status, run.Count, run.Error));
        Assert.NotNull(run.FinishedAt);
        Assert.Single(factory.Signals);
        Assert.Equal(1, await FreeAsync());
    }

    /// <summary>A row that cannot be repaired holds up its own job only.</summary>
    [Fact]
    public async Task A_repair_that_fails_does_not_stop_the_other_jobs()
    {
        await StaleRunAsync();
        await PlannedAsync(factory.Other.Definition.Key);
        await factory.JobsAsync(db => db.Database.ExecuteSqlAsync(
            $"ALTER TABLE jobs.JobRuns WITH NOCHECK ADD CONSTRAINT CK_Test_Refuse CHECK (JobKey <> 'test.cleaning' OR FinishedAt IS NULL)", Ct));
        try
        {
            Assert.Equal(1, await PassAsync());
            Assert.Equal(1, await FreeAsync());
        }
        finally
        {
            await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"ALTER TABLE jobs.JobRuns DROP CONSTRAINT CK_Test_Refuse", CancellationToken.None));
        }

        Assert.Equal(
            [(Job.Definition.Key, JobRunStatus.Running), (factory.Other.Definition.Key, JobRunStatus.Succeeded)],
            (await RunsAsync()).Select(r => (r.JobKey, r.Status)));
        Assert.Equal(0, await PassAsync());
        Assert.Equal(JobRunStatus.Interrupted, (await RunsAsync())[0].Status);
    }

    /// <summary>The lock was lost and another pass took the run for dead: it stops after its batch and leaves the row as that pass wrote it.</summary>
    [Fact]
    public async Task A_run_that_no_longer_owns_its_row_stops_and_overwrites_nothing()
    {
        var wentOn = false;
        Job.Body = async call =>
        {
            await call.Progress(100, call.Stopping);
            await factory.JobsAsync(db => db.Runs.ExecuteUpdateAsync(
                set => set
                    .SetProperty(r => r.Status, JobRunStatus.Interrupted)
                    .SetProperty(r => r.Error, JobRunErrors.Stale)
                    .SetProperty(r => r.FinishedAt, r => r.StartedAt),
                Ct));
            await call.Progress(200, call.Stopping);
            wentOn = true;
        };

        var start = await Engine.StartAsync(Job.Definition.Key, null, null, Ct);
        await start.Completion!.WaitAsync(Patience, Ct);

        Assert.False(wentOn);
        var run = Assert.Single(await RunsAsync());
        Assert.Equal((JobRunStatus.Interrupted, 100, JobRunErrors.Stale, run.StartedAt), (run.Status, run.Count, run.Error, run.FinishedAt!.Value));
        Assert.Equal(1, await FreeAsync());
    }

    [Fact]
    public async Task A_start_by_hand_marks_the_stale_row_and_runs()
    {
        var stale = await StaleRunAsync();

        var start = await Engine.StartAsync(Job.Definition.Key, null, null, Ct);
        await start.Completion!.WaitAsync(Patience, Ct);

        Assert.Equal(
            [(stale.Id, JobRunStatus.Interrupted), (start.Run!.Id, JobRunStatus.Succeeded)],
            (await RunsAsync()).Select(r => (r.Id, r.Status)));
    }

    /// <summary>Two may stop one host at once (a test host and the program in it): the slower one finds the engine gone.</summary>
    [Fact]
    public async Task Stopping_an_engine_that_is_gone_already_is_no_error()
    {
        var engine = ActivatorUtilities.CreateInstance<JobEngine>(factory.Services);
        engine.Dispose();

        await engine.StopAsync(Ct);
    }

    [Fact]
    public async Task A_stopping_server_ends_the_run_as_interrupted()
    {
        await using var own = new JobsApiFactory();
        var gate = own.Job.Hold(deletedBefore: 200);
        var start = await own.Engine.StartAsync(own.Job.Definition.Key, null, null, Ct);
        await gate.Started.Task.WaitAsync(Patience, Ct);
        var due = await PlannedAsync(own, own.Other.Definition.Key);

        await Scheduler(own).StopAsync(Ct);

        Assert.True(start.Completion!.IsCompletedSuccessfully);
        var run = Assert.Single(await RunsAsync(own));
        Assert.Equal((JobRunStatus.Interrupted, 200, JobRunErrors.Stopped), (run.Status, run.Count, run.Error));
        Assert.NotNull(run.FinishedAt);
        await using var free = await own.LockAsync(own.Job, Ct);
        Assert.NotNull(free);

        // A stopping server takes no due time: it would only be cut, and the next start would not make up for it.
        Assert.Empty(await own.Engine.RunDueAsync(Ct));
        Assert.Equal(due.NextRunAt, await own.JobsAsync(db => db.Schedules.Select(s => s.NextRunAt).SingleAsync(Ct)));
    }

    [Fact]
    public async Task A_failure_keeps_the_count_and_a_plain_text()
    {
        await PlannedAsync(Job.Definition.Key);
        Job.Body = async call =>
        {
            await call.Progress(500, call.Stopping);
            throw new InvalidOperationException("DELETE FROM inventory.DistributionLists");
        };

        Assert.Equal(1, await PassAsync());

        var run = Assert.Single(await RunsAsync());
        Assert.Equal((JobRunStatus.Failed, 500, JobRunErrors.Failed), (run.Status, run.Count, run.Error));
        Assert.NotNull(run.FinishedAt);

        // Not started again by itself, and the lock is free.
        Assert.Equal(0, await PassAsync());
        Assert.Equal(1, await FreeAsync());
    }

    [Fact]
    public async Task A_row_of_an_unknown_key_is_ignored()
    {
        var gone = await PlannedAsync("test.removed");
        await PlannedAsync(Job.Definition.Key);

        Assert.Equal(1, await PassAsync());

        Assert.Equal(Job.Definition.Key, Assert.Single(await RunsAsync()).JobKey);
        Assert.Equal(gone.NextRunAt, (await ScheduleAsync("test.removed")).NextRunAt);
        Assert.Equal(JobStartOutcome.Unknown, (await Engine.StartAsync("test.removed", gone.RowVersion, null, Ct)).Outcome);
    }

    [Theory]
    [InlineData(29)]
    [InlineData(366)]
    [InlineData(null)]
    public async Task A_setting_out_of_range_fails_without_calling_the_job(int? setting)
    {
        await PlannedAsync(Job.Definition.Key, setting: setting);

        Assert.Equal(1, await PassAsync());

        var run = Assert.Single(await RunsAsync());
        Assert.Equal((JobRunStatus.Failed, setting, JobRunErrors.BadSetting), (run.Status, run.Setting, run.Error));
        Assert.Empty(Job.Calls);
    }

    [Fact]
    public async Task One_failing_job_does_not_stop_the_others()
    {
        await PlannedAsync(Job.Definition.Key, factory.Clock.GetUtcNow().AddMinutes(-2));
        await PlannedAsync(factory.Other.Definition.Key);
        Job.Body = _ => throw new InvalidOperationException("broken");

        Assert.Equal(2, await PassAsync());

        Assert.Equal(
            [(Job.Definition.Key, JobRunStatus.Failed), (factory.Other.Definition.Key, JobRunStatus.Succeeded)],
            (await RunsAsync()).Select(r => (r.JobKey, r.Status)));
        // A job without a setting gets none, whatever the row says.
        Assert.Null(Assert.Single(factory.Other.Calls).Setting);
    }

    [Fact]
    public async Task A_start_by_hand_uses_the_saved_setting_and_leaves_the_plan()
    {
        var planned = await PlannedAsync(Job.Definition.Key, enabled: false, setting: 45);
        var user = Guid.NewGuid();

        var start = await Engine.StartAsync(Job.Definition.Key, planned.RowVersion, user, Ct);
        await start.Completion!.WaitAsync(Patience, Ct);

        var run = Assert.Single(await RunsAsync());
        Assert.Equal((JobStartOutcome.Started, run.Id), (start.Outcome, start.Run!.Id));
        Assert.Equal(
            (JobRunTrigger.Manual, JobRunStatus.Succeeded, user, null, 45, false),
            (run.Trigger, run.Status, run.StartedByUserId, run.PlannedFor, run.Setting, run.Late));
        Assert.Equal(planned.NextRunAt, (await ScheduleAsync(Job.Definition.Key)).NextRunAt);
        Assert.Equal(JobStartOutcome.Changed, (await Engine.StartAsync(Job.Definition.Key, null, user, Ct)).Outcome);
        Assert.Equal(JobStartOutcome.Changed, (await Engine.StartAsync(Job.Definition.Key, JobSchedule.NewRowVersion(), user, Ct)).Outcome);
        Assert.Equal(1, await FreeAsync());
    }

    [Fact]
    public async Task A_start_without_a_saved_schedule_uses_the_default()
    {
        Assert.Equal(JobStartOutcome.Changed, (await Engine.StartAsync(Job.Definition.Key, JobSchedule.NewRowVersion(), null, Ct)).Outcome);

        var start = await Engine.StartAsync(Job.Definition.Key, null, null, Ct);
        await start.Completion!.WaitAsync(Patience, Ct);

        Assert.Equal(90, Assert.Single(Job.Calls).Setting);
    }

    /// <summary>The run outlives the request that asked for it, so it must not see that request's context.</summary>
    [Fact]
    public async Task A_run_does_not_carry_the_context_of_who_started_it()
    {
        var context = new AsyncLocal<string?> { Value = "request" };
        string? seen = "never ran";
        Job.Body = _ =>
        {
            seen = context.Value;
            return Task.CompletedTask;
        };

        var start = await Engine.StartAsync(Job.Definition.Key, null, null, Ct);
        await start.Completion!.WaitAsync(Patience, Ct);

        Assert.Null(seen);
    }

    /// <summary>A4: whatever fails between the lock and the start leaves neither a lock nor a running row, and the time stays due.</summary>
    [Fact]
    public async Task A_claim_that_fails_releases_the_lock_and_leaves_no_row()
    {
        var planned = await PlannedAsync(Job.Definition.Key);
        await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"ALTER TABLE jobs.JobRuns WITH NOCHECK ADD CONSTRAINT CK_Test_Refuse CHECK (Id < 0)", Ct));
        try
        {
            Assert.Equal(0, await PassAsync());
            Assert.Equal(1, await FreeAsync());
            await Assert.ThrowsAsync<DbUpdateException>(() => Engine.StartAsync(Job.Definition.Key, planned.RowVersion, null, Ct));
            Assert.Equal(1, await FreeAsync());
        }
        finally
        {
            await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"ALTER TABLE jobs.JobRuns DROP CONSTRAINT CK_Test_Refuse", Ct));
        }

        Assert.Empty(await RunsAsync());
        Assert.Empty(Job.Calls);
        Assert.Equal(1, await PassAsync());
    }

    [Fact]
    public async Task The_scheduler_is_off_in_tests()
    {
        await PlannedAsync(Job.Definition.Key);

        // Off means the loop has returned; on, it would never end by itself.
        await Scheduler(factory).ExecuteTask!.WaitAsync(Patience, Ct);

        Assert.Empty(await RunsAsync());
    }

    [Fact]
    public async Task The_loop_goes_on_after_a_pass_that_failed()
    {
        var clock = new TickClock();
        using var scheduler = new JobSchedulerService(
            Engine, new ConfigurationBuilder().Build(), clock, NullLogger<JobSchedulerService>.Instance);
        var gate = Job.Hold();
        await PlannedAsync(Job.Definition.Key);
        await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"EXEC sp_rename 'jobs.JobSchedules', 'JobSchedulesAway'", Ct));
        var renamed = true;
        try
        {
            await scheduler.StartAsync(Ct);
            var tick = await clock.NextAsync(Patience, Ct);
            await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"EXEC sp_rename 'jobs.JobSchedulesAway', 'JobSchedules'", Ct));
            renamed = false;
            Assert.Empty(Job.Calls);

            tick();
            await gate.Started.Task.WaitAsync(Patience, Ct);

            // The next wait begins while the run is still held: the loop does not wait for a run.
            await clock.NextAsync(Patience, Ct);
            gate.Opened.SetResult();
            await Engine.RunningAsync().WaitAsync(Patience, Ct);
        }
        finally
        {
            if (renamed)
            {
                await factory.JobsAsync(db => db.Database.ExecuteSqlAsync($"EXEC sp_rename 'jobs.JobSchedulesAway', 'JobSchedules'", CancellationToken.None));
            }
        }
    }

    [Fact]
    public void A_duplicate_key_or_a_bad_definition_stops_the_start()
    {
        static JobRegistry Registry(params IScheduledJob[] jobs)
        {
            var services = new ServiceCollection();
            foreach (var job in jobs)
            {
                services.AddSingleton(job);
            }

            return new JobRegistry(services.BuildServiceProvider().GetRequiredService<IServiceScopeFactory>());
        }

        Assert.NotNull(Registry(new FakeJob("a", null), new FakeJob("b", new JobSetting("Yaşı", "gün", 1, 5, 5))).Find("b"));
        Assert.Throws<InvalidOperationException>(() => Registry(new FakeJob("a", null), new FakeJob("a", null)));
        Assert.Throws<InvalidOperationException>(() => Registry(new FakeJob(" ", null)));
        Assert.Throws<InvalidOperationException>(() => Registry(new FakeJob(new string('a', 101), null)));
        Assert.Throws<InvalidOperationException>(() => Registry(new FakeJob("a", new JobSetting("Yaşı", "gün", 1, 5, 6))));
    }

    private static JobSchedulerService Scheduler(JobsApiFactory factory) =>
        factory.Services.GetServices<IHostedService>().OfType<JobSchedulerService>().Single();

    /// <summary>1 when the job's lock can be taken.</summary>
    private async Task<int> FreeAsync()
    {
        await using var taken = await factory.LockAsync(Job, Ct);
        return taken is null ? 0 : 1;
    }

    /// <summary>The real time, with timers that ring only when the test says.</summary>
    private sealed class TickClock : TimeProvider
    {
        private readonly BlockingCollection<Action> waiting = [];

        /// <summary>Waits until the loop waits, and returns what ends that wait.</summary>
        public Task<Action> NextAsync(TimeSpan patience, CancellationToken cancellationToken) =>
            Task.Run(() => waiting.TryTake(out var ring, patience) ? ring : throw new TimeoutException("The loop did not come round."), cancellationToken);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            waiting.Add(() => callback(state));
            return new Silent();
        }

        private sealed class Silent : ITimer
        {
            public bool Change(TimeSpan dueTime, TimeSpan period) => true;

            public void Dispose()
            {
            }

            public ValueTask DisposeAsync() => ValueTask.CompletedTask;
        }
    }
}
