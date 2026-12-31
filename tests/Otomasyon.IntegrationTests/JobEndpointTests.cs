using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Identity.Persistence;
using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The scheduled jobs over HTTP (T2-14, R8-R11): who reaches them, what a save and a start by hand are refused for, the
/// preview and the history.
/// </summary>
public sealed class JobEndpointTests(JobsApiFactory factory) : IClassFixture<JobsApiFactory>, IAsyncLifetime
{
    private const string Changed = "Ayarlar bu arada değişti. Güncel ayarlara bakıp yeniden deneyin.";
    private const string NotSaved = $"{Changed} Pencereyi kapatıp yeniden açın.";
    private const string Busy = "Bu iş şu anda çalışıyor. Bitmesini bekleyin.";
    private const string Unknown = "Böyle bir zamanlanmış iş yok.";
    private const string SettingRange = "Yaşı 30 ile 365 gün arasında olmalı.";

    /// <summary>Only a broken test waits this long.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private HttpClient admin = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string Key => factory.Job.Definition.Key;

    private string Url => $"/api/jobs/{Key}";

    public async ValueTask InitializeAsync()
    {
        admin = await factory.SignedInAsAdministratorAsync();
        await factory.ResetAsync(Ct);
    }

    public ValueTask DisposeAsync()
    {
        admin.Dispose();
        return ValueTask.CompletedTask;
    }

    private static SaveJobRequest Daily(byte[]? rowVersion = null, bool enabled = true, int? setting = 60, TimeOnly? time = null) =>
        new(enabled, JobFrequency.Daily, null, null, time ?? new TimeOnly(3, 0), setting, rowVersion);

    private Task<HttpResponseMessage> PutAsync(SaveJobRequest request) => admin.PutAsJsonAsync(Url, request, Ct);

    private async Task<JobSummary> SaveAsync(SaveJobRequest request)
    {
        using var response = await PutAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<JobSummary>(Ct))!;
    }

    private Task<HttpResponseMessage> RunAsync(byte[]? rowVersion) => admin.PostAsJsonAsync($"{Url}/run", new RunJobRequest(rowVersion), Ct);

    private async Task<JobSummary> JobAsync() =>
        Assert.Single((await admin.GetFromJsonAsync<List<JobSummary>>("/api/jobs", Ct))!, job => job.Key == Key);

    private async Task<JobRunPage> HistoryAsync(string query = "") => (await admin.GetFromJsonAsync<JobRunPage>($"{Url}/runs{query}", Ct))!;

    private async Task AddRunsAsync(params JobRunStatus[] statuses)
    {
        foreach (var status in statuses)
        {
            await factory.JobsAsync(db =>
            {
                var now = factory.Clock.GetUtcNow();
                db.Add(new JobRun
                {
                    JobKey = Key, Trigger = JobRunTrigger.Scheduled, PlannedFor = now.AddHours(-1), StartedAt = now,
                    FinishedAt = status == JobRunStatus.Running ? null : now, Status = status, Setting = 60,
                });
                return db.SaveChangesAsync(Ct);
            });
        }
    }

    private static async Task RefusedAsync(HttpResponseMessage response, HttpStatusCode status, string message)
    {
        Assert.Equal(status, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        Assert.Equal(message, problem.GetProperty(status == HttpStatusCode.NotFound ? "title" : "detail").GetString());
    }

    private static async Task InvalidAsync(HttpResponseMessage response, string field, string message)
    {
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
        var error = Assert.Single(problem.GetProperty("errors").EnumerateObject());
        Assert.Equal((field, message), (error.Name, error.Value[0].GetString()));
    }

    [Fact]
    public async Task Only_the_permission_reaches_the_jobs()
    {
        var (_, other) = await factory.SignedInWithAsync(admin, "is-goremez", [IdentityPermissions.UsersManage]);
        var (_, manager) = await factory.SignedInWithAsync(admin, "is-yonetir", [JobsPermissions.Manage]);
        using var anonymous = factory.CreateClient();
        using (other)
        using (manager)
        {
            foreach (var (client, expected) in new[]
            {
                (anonymous, HttpStatusCode.Unauthorized), (other, HttpStatusCode.Forbidden), (manager, HttpStatusCode.OK),
            })
            {
                foreach (var path in new[] { "/api/jobs", $"{Url}/preview", $"{Url}/runs" })
                {
                    using var read = await client.GetAsync(path, Ct);
                    Assert.Equal(expected, read.StatusCode);
                }

                using var save = await client.PutAsJsonAsync(Url, Daily(), Ct);
                Assert.Equal(expected, save.StatusCode);
                var rowVersion = expected == HttpStatusCode.OK ? (await JobAsync()).RowVersion : null;
                using var run = await client.PostAsJsonAsync($"{Url}/run", new RunJobRequest(rowVersion), Ct);
                Assert.Equal(expected == HttpStatusCode.OK ? HttpStatusCode.Accepted : expected, run.StatusCode);
            }
        }

        await factory.Engine.RunningAsync().WaitAsync(Patience, Ct);
        Assert.Single(factory.Job.Calls);
    }

    [Fact]
    public async Task The_administrator_of_an_existing_database_gets_it()
    {
        // The database as the version before the jobs left it; then this version starts.
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<IdentityModuleDbContext>();
            Assert.Equal(1, await db.Permissions.Where(p => p.Key == JobsPermissions.Manage).ExecuteDeleteAsync(Ct));
        }

        await factory.Services.InitializeIdentityModuleAsync(Ct);

        var roles = await admin.GetFromJsonAsync<List<RoleSummary>>("/api/roles", Ct);
        Assert.Equal(
            [(StartingRoles.Administrator, Channels.All)],
            roles!.SelectMany(r => r.Permissions.Where(g => g.Key == JobsPermissions.Manage).Select(g => (r.Name, g.Channels))));
        using var response = await admin.GetAsync("/api/jobs", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task A_type_without_a_row_is_off_with_its_defaults()
    {
        var jobs = await admin.GetFromJsonAsync<List<JobSummary>>("/api/jobs", Ct);

        Assert.Equal(factory.Services.GetRequiredService<JobRegistry>().All.Select(d => d.Key), jobs!.Select(j => j.Key));
        var definition = factory.Job.Definition;
        Assert.Equal(
            new JobSummary(
                Key, definition.Name, definition.Description, definition.Setting, false, JobFrequency.Daily, null, null, new TimeOnly(3, 0), 90,
                null, null, null, false),
            jobs!.Single(j => j.Key == Key));
        var other = jobs!.Single(j => j.Key == factory.Other.Definition.Key);
        Assert.Equal((null, null), (other.Setting, other.SettingValue));
    }

    [Fact]
    public async Task A_saved_schedule_is_shown_and_keeps_only_the_day_of_its_frequency()
    {
        var weekly = await SaveAsync(new(true, JobFrequency.Weekly, DayOfWeek.Sunday, 40, new TimeOnly(4, 30), 45, null));

        Assert.Equal(
            (true, JobFrequency.Weekly, DayOfWeek.Sunday, null, new TimeOnly(4, 30), 45),
            (weekly.Enabled, weekly.Frequency, weekly.Weekday, weekly.DayOfMonth, weekly.Time, weekly.SettingValue));
        Assert.Equal(DayOfWeek.Sunday, IstanbulTime.Of(weekly.NextRunAt!.Value).DayOfWeek);
        var read = await JobAsync();
        Assert.Equal(weekly.RowVersion, read.RowVersion);
        Assert.Equal(weekly with { RowVersion = null }, read with { RowVersion = null });

        var monthly = await SaveAsync(new(false, JobFrequency.Monthly, DayOfWeek.Sunday, 28, new TimeOnly(4, 30), 45, weekly.RowVersion));
        Assert.Equal((false, null, 28, null), (monthly.Enabled, monthly.Weekday, monthly.DayOfMonth, monthly.NextRunAt));
        Assert.NotEqual(weekly.RowVersion, monthly.RowVersion);

        // A job without a setting stores none.
        using var other = await admin.PutAsJsonAsync($"/api/jobs/{factory.Other.Definition.Key}", Daily(setting: 5), Ct);
        Assert.Null((await other.Content.ReadFromJsonAsync<JobSummary>(Ct))!.SettingValue);
    }

    [Theory]
    [InlineData("""{"time":"03:00","setting":60}""", "frequency", "Sıklığı seçin.")]
    [InlineData("""{"frequency":9,"time":"03:00","setting":60}""", "frequency", "Sıklığı seçin.")]
    [InlineData("""{"frequency":2,"time":"03:00","setting":60}""", "weekday", "Haftanın gününü seçin.")]
    [InlineData("""{"frequency":2,"weekday":7,"time":"03:00","setting":60}""", "weekday", "Haftanın gününü seçin.")]
    [InlineData("""{"frequency":3,"time":"03:00","setting":60}""", "dayOfMonth", "Ayın günü 1 ile 28 arasında olmalı.")]
    [InlineData("""{"frequency":3,"dayOfMonth":0,"time":"03:00","setting":60}""", "dayOfMonth", "Ayın günü 1 ile 28 arasında olmalı.")]
    [InlineData("""{"frequency":3,"dayOfMonth":29,"time":"03:00","setting":60}""", "dayOfMonth", "Ayın günü 1 ile 28 arasında olmalı.")]
    [InlineData("""{"frequency":1,"setting":60}""", "time", "Saati saat ve dakika olarak yazın.")]
    [InlineData("""{"frequency":1,"time":null,"setting":60}""", "time", "Saati saat ve dakika olarak yazın.")]
    [InlineData("""{"frequency":1,"time":"03:00:30","setting":60}""", "time", "Saati saat ve dakika olarak yazın.")]
    [InlineData("""{"frequency":1,"time":"03:00:00.5","setting":60}""", "time", "Saati saat ve dakika olarak yazın.")]
    [InlineData("""{"frequency":1,"time":"03:00"}""", "setting", SettingRange)]
    [InlineData("""{"frequency":1,"time":"03:00","setting":29}""", "setting", SettingRange)]
    [InlineData("""{"frequency":1,"time":"03:00","setting":366}""", "setting", SettingRange)]
    public async Task Saving_checks_each_field(string body, string field, string message)
    {
        using var response = await admin.PutAsync(Url, Json(body), Ct);

        await InvalidAsync(response, field, message);
        Assert.Equal(0, await factory.JobsAsync(db => db.Schedules.CountAsync(Ct)));
        Assert.Empty(factory.Signals);
    }

    [Theory]
    [InlineData("")]
    [InlineData("null")]
    [InlineData("""{"frequency":"Daily","time":"03:00","setting":60}""")]
    [InlineData("""{"frequency":1,"time":"25:00","setting":60}""")]
    [InlineData("""{"frequency":1,"time":"03:00","setting":60,"rowVersion":"?"}""")]
    public async Task A_body_that_cannot_be_read_is_a_bad_request(string body)
    {
        using var save = await admin.PutAsync(Url, Json(body), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, save.StatusCode);
    }

    private static StringContent Json(string body) => new(body, Encoding.UTF8, "application/json");

    [Fact]
    public async Task An_unknown_key_is_not_found()
    {
        using var save = await admin.PutAsJsonAsync("/api/jobs/test.removed", Daily(), Ct);
        using var run = await admin.PostAsJsonAsync("/api/jobs/test.removed/run", new RunJobRequest(null), Ct);
        using var preview = await admin.GetAsync("/api/jobs/test.removed/preview", Ct);
        using var runs = await admin.GetAsync("/api/jobs/test.removed/runs", Ct);

        foreach (var response in new[] { save, run, preview, runs })
        {
            await RefusedAsync(response, HttpStatusCode.NotFound, Unknown);
        }
    }

    [Fact]
    public async Task Enabling_never_plans_a_past_time()
    {
        // Yesterday's or today's hour of a minute ago: the next one is ahead whatever the time is now.
        var now = factory.Clock.GetUtcNow();
        var passed = IstanbulTime.Of(now).AddMinutes(-1);
        var time = new TimeOnly(passed.Hour, passed.Minute);
        var off = await SaveAsync(Daily(enabled: false, time: time));
        Assert.Null(off.NextRunAt);

        var on = await SaveAsync(Daily(off.RowVersion, time: time));
        AssertAhead(on, now);

        // Its times passed while the server was off; the save plans from now and catches nothing up.
        factory.Clock.Offset = TimeSpan.FromDays(3);
        admin.Dispose();
        admin = await factory.SignedInAsAdministratorAsync(); // the session ended meanwhile
        var later = await SaveAsync(Daily(on.RowVersion, time: time));
        AssertAhead(later, factory.Clock.GetUtcNow().AddMinutes(-1));
        Assert.Empty(await factory.Engine.RunDueAsync(Ct));

        void AssertAhead(JobSummary job, DateTimeOffset after)
        {
            Assert.InRange(job.NextRunAt!.Value, after, after.AddDays(1).AddMinutes(2));
            Assert.True(job.NextRunAt > factory.Clock.GetUtcNow());
            var planned = IstanbulTime.Of(job.NextRunAt.Value);
            Assert.Equal((time.Hour, time.Minute), (planned.Hour, planned.Minute));
        }
    }

    [Fact]
    public async Task A_stale_row_version_is_refused_on_save_and_on_run()
    {
        // The screen saw a schedule where there is none.
        var never = JobSchedule.NewRowVersion();
        await RefusedBothAsync(never);

        var first = await SaveAsync(Daily());
        var second = await SaveAsync(Daily(first.RowVersion, setting: 61));
        await RefusedBothAsync(null);
        await RefusedBothAsync([]);
        await RefusedBothAsync(first.RowVersion);

        Assert.Equal((61, second.NextRunAt), ((await JobAsync()).SettingValue, (await JobAsync()).NextRunAt));
        Assert.Empty(factory.Job.Calls);

        async Task RefusedBothAsync(byte[]? rowVersion)
        {
            using var save = await PutAsync(Daily(rowVersion, setting: 62));
            await RefusedAsync(save, HttpStatusCode.Conflict, NotSaved);
            using var run = await RunAsync(rowVersion);
            await RefusedAsync(run, HttpStatusCode.Conflict, Changed);
        }
    }

    /// <summary>The run has started: a person who leaves the page does not turn its answer into an error.</summary>
    [Fact]
    public async Task The_answer_to_a_started_run_is_not_cut()
    {
        factory.NameReads.Clear();

        using var response = await RunAsync(null);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(Assert.Single(factory.NameReads).CanBeCanceled);
        await factory.Engine.RunningAsync().WaitAsync(Patience, Ct);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Of_two_people_saving_at_once_the_second_is_refused(bool saved)
    {
        // Both screens read the same state; the other person's save lands between this one's check and its write.
        var seen = saved ? (await SaveAsync(Daily())).RowVersion : null;
        factory.Hook.BeforeNextSave(async () => await SaveAsync(Daily(seen, setting: 100)));

        using var response = await PutAsync(Daily(seen, setting: 200));

        await RefusedAsync(response, HttpStatusCode.Conflict, NotSaved);
        Assert.Equal(100, (await JobAsync()).SettingValue);
    }

    [Fact]
    public async Task A_run_while_it_runs_is_refused()
    {
        var gate = factory.Job.Hold();
        using (var first = await RunAsync(null))
        {
            Assert.Equal(HttpStatusCode.Accepted, first.StatusCode);
        }

        await gate.Started.Task.WaitAsync(Patience, Ct);
        using var second = await RunAsync(null);
        await RefusedAsync(second, HttpStatusCode.Conflict, Busy);
        Assert.Equal(JobRunStatus.Running, (await JobAsync()).LastRun!.Status);

        // Saving meanwhile is allowed; the run keeps its setting.
        await SaveAsync(Daily(setting: 61));
        gate.Opened.SetResult();
        await factory.Engine.RunningAsync().WaitAsync(Patience, Ct);
        Assert.Equal((JobRunStatus.Succeeded, 90), ((await JobAsync()).LastRun!.Status, (await JobAsync()).LastRun!.Setting));
    }

    [Fact]
    public async Task A_job_that_is_off_runs_by_hand_and_names_who()
    {
        var off = await SaveAsync(Daily(enabled: false, setting: 45));

        using var response = await RunAsync(off.RowVersion);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var started = (await response.Content.ReadFromJsonAsync<JobRunItem>(Ct))!;
        Assert.Equal(
            (JobRunTrigger.Manual, JobRunStatus.Running, "Test Yönetici", 45, null),
            (started.Trigger, started.Status, started.StartedBy, started.Setting, started.PlannedFor));
        await factory.Engine.RunningAsync().WaitAsync(Patience, Ct);
        var run = Assert.Single((await HistoryAsync()).Items);
        Assert.Equal((started.Id, JobRunStatus.Succeeded, "Test Yönetici"), (run.Id, run.Status, run.StartedBy));
        var job = await JobAsync();
        Assert.Equal(run, job.LastRun);
        Assert.Equal((false, null), (job.Enabled, job.NextRunAt));
    }

    [Fact]
    public async Task The_preview_takes_an_unsaved_value()
    {
        Assert.Equal(90, await CountAsync());
        await SaveAsync(Daily(setting: 45));
        Assert.Equal(45, await CountAsync());
        Assert.Equal(31, await CountAsync("?setting=31"));

        foreach (var outside in new[] { 29, 366, -1 })
        {
            using var response = await admin.GetAsync($"{Url}/preview?setting={outside}", Ct);
            await InvalidAsync(response, "setting", SettingRange);
        }

        using var word = await admin.GetAsync($"{Url}/preview?setting=x", Ct);
        Assert.Equal(HttpStatusCode.BadRequest, word.StatusCode);
        Assert.Equal([90, 45, 31], factory.Job.Previews);
        Assert.Empty(factory.Job.Calls);

        // A saved value the job no longer takes is refused too, not handed to it.
        await factory.JobsAsync(db => db.Schedules.ExecuteUpdateAsync(set => set.SetProperty(s => s.Setting, 10), Ct));
        using var outdated = await admin.GetAsync($"{Url}/preview", Ct);
        await InvalidAsync(outdated, "setting", SettingRange);

        // A job without a setting gets none, whatever is asked.
        using var other = await admin.GetAsync($"/api/jobs/{factory.Other.Definition.Key}/preview?setting=5", Ct);
        Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        Assert.Null(Assert.Single(factory.Other.Previews));

        async Task<int> CountAsync(string query = "") => (await admin.GetFromJsonAsync<JobPreview>($"{Url}/preview{query}", Ct))!.Count;
    }

    [Fact]
    public async Task History_pages_newest_first()
    {
        await AddRunsAsync([.. Enumerable.Repeat(JobRunStatus.Succeeded, 52)]);
        await factory.JobsAsync(db =>
        {
            db.Add(new JobRun { JobKey = factory.Other.Definition.Key, StartedAt = DateTimeOffset.UtcNow, Trigger = JobRunTrigger.Manual, Status = JobRunStatus.Succeeded });
            return db.SaveChangesAsync(Ct);
        });
        var ids = await factory.JobsAsync(db => db.Runs.Where(r => r.JobKey == Key).OrderByDescending(r => r.Id).Select(r => r.Id).ToListAsync(Ct));

        var first = await HistoryAsync();
        Assert.Equal(ids.Take(20), first.Items.Select(r => r.Id));
        Assert.True(first.Items[0].Late);
        var second = await HistoryAsync($"?before={first.Next}&take=30");
        Assert.Equal(ids.Skip(20).Take(30), second.Items.Select(r => r.Id));
        var last = await HistoryAsync($"?before={second.Next}&take=2");
        Assert.Equal(ids.Skip(50), last.Items.Select(r => r.Id));
        Assert.Null(last.Next);

        Assert.Equal(50, (await HistoryAsync("?take=1000")).Items.Count);
        Assert.Single((await HistoryAsync("?take=0")).Items);
        foreach (var before in new[] { 0, -5 })
        {
            using var response = await admin.GetAsync($"{Url}/runs?before={before}", Ct);
            await InvalidAsync(response, "before", "Bir çalışmanın numarası olmalı.");
        }
    }

    [Fact]
    public async Task Failing_needs_enabled_and_a_bad_last_run()
    {
        await AddRunsAsync(JobRunStatus.Failed);
        Assert.False((await JobAsync()).Failing);

        var on = await SaveAsync(Daily());
        Assert.True(on.Failing);
        Assert.Equal(JobRunStatus.Failed, on.LastRun!.Status);
        await AddRunsAsync(JobRunStatus.Succeeded);
        Assert.False((await JobAsync()).Failing);
        await AddRunsAsync(JobRunStatus.Interrupted);
        Assert.True((await JobAsync()).Failing);
        await AddRunsAsync(JobRunStatus.Running);
        Assert.False((await JobAsync()).Failing);

        await factory.JobsAsync(db => db.Runs.Where(r => r.Status == JobRunStatus.Running).ExecuteDeleteAsync(Ct));
        Assert.False((await SaveAsync(Daily(on.RowVersion, enabled: false))).Failing);
    }

    [Fact]
    public async Task Saving_and_running_send_the_jobs_signal()
    {
        var saved = await SaveAsync(Daily());
        var signal = Assert.Single(factory.Signals);
        Assert.Equal(LiveTopic.Jobs, signal.Topic);
        Assert.Empty(signal.BranchIds);

        using (var refused = await PutAsync(Daily()))
        {
            Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        }

        Assert.Single(factory.Signals);
        using var run = await RunAsync(saved.RowVersion);
        await factory.Engine.RunningAsync().WaitAsync(Patience, Ct);
        Assert.Equal(3, factory.Signals.Count);
    }
}
