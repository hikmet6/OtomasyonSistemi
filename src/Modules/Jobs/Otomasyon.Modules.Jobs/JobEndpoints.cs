using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;
using Otomasyon.SharedKernel;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.Modules.Jobs;

/// <summary>Zamanlanmış İşler (T2-14): the job types with their schedules, saving one, what a run would delete, a start by hand and the history.</summary>
internal static class JobEndpoints
{
    private const int DefaultTake = 20;
    private const int MaxTake = 50;
    private const int MaxDayOfMonth = 28;

    public static void Map(IEndpointRouteBuilder api)
    {
        var jobs = api.MapGroup("/jobs").RequireAuthorization(PermissionPolicy.For(JobsPermissions.Manage));
        jobs.MapGet("/", ListAsync);
        jobs.MapPut("/{key}", SaveAsync);
        jobs.MapGet("/{key}/preview", PreviewAsync);
        jobs.MapPost("/{key}/run", RunAsync);
        jobs.MapGet("/{key}/runs", HistoryAsync);
    }

    private static async Task<IResult> ListAsync(JobRegistry registry, JobsDbContext db, IUserDirectory users, CancellationToken cancellationToken) =>
        Results.Ok(await SummariesAsync([.. registry.All], db, users, cancellationToken));

    private static async Task<IResult> SaveAsync(
        string key,
        SaveJobRequest request,
        JobRegistry registry,
        JobsDbContext db,
        IUserDirectory users,
        ILiveSignals live,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (registry.Find(key) is not { } definition)
        {
            return Unknown();
        }

        if (Check(definition, request) is { } problem)
        {
            return problem;
        }

        var schedule = await db.Schedules.SingleOrDefaultAsync(s => s.JobKey == key, cancellationToken);
        if (schedule is null ? request.RowVersion is not null : !schedule.RowVersion.AsSpan().SequenceEqual(request.RowVersion))
        {
            return NotSaved();
        }

        if (schedule is null)
        {
            schedule = Unsaved(definition);
            db.Add(schedule);
        }

        schedule.Enabled = request.Enabled;
        schedule.Frequency = request.Frequency;
        schedule.Weekday = request.Frequency == JobFrequency.Weekly ? request.Weekday : null;
        schedule.DayOfMonth = request.Frequency == JobFrequency.Monthly ? request.DayOfMonth : null;
        schedule.TimeOfDay = request.Time!.Value;
        schedule.Setting = definition.Setting is null ? null : request.Setting;
        schedule.RowVersion = JobSchedule.NewRowVersion();

        // Planned from now on at every save: a job switched on never catches up older times.
        schedule.NextRunAt = schedule.Enabled
            ? ScheduleCalculator.Next(schedule.Frequency, schedule.Weekday, schedule.DayOfMonth, schedule.TimeOfDay, clock.GetUtcNow())
            : null;
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception)
            when (exception is DbUpdateConcurrencyException || exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            // Another person saved between the check above and this save, perhaps the first row.
            return NotSaved();
        }

        live.Publish(new LiveSignal(LiveTopic.Jobs, [], [], []));
        return Results.Ok((await SummariesAsync([definition], db, users, cancellationToken))[0]);
    }

    /// <summary>What a run would delete now, with the value given or else the saved one.</summary>
    private static async Task<IResult> PreviewAsync(
        string key,
        int? setting,
        JobRegistry registry,
        IEnumerable<IScheduledJob> jobs,
        JobsDbContext db,
        TimeProvider clock,
        CancellationToken cancellationToken)
    {
        if (registry.Find(key) is not { } definition)
        {
            return Unknown();
        }

        int? used = null;
        if (definition.Setting is not null)
        {
            used = setting
                ?? (await db.Schedules.AsNoTracking().SingleOrDefaultAsync(s => s.JobKey == key, cancellationToken) ?? Unsaved(definition)).Setting;
            if (!JobRegistry.Accepts(definition, used))
            {
                return BadSetting(definition.Setting);
            }
        }

        return Results.Ok(await jobs.Single(j => j.Definition.Key == key).PreviewAsync(used, clock.GetUtcNow(), cancellationToken));
    }

    private static async Task<IResult> RunAsync(
        string key, RunJobRequest request, JobEngine engine, ICurrentUser user, IUserDirectory users, CancellationToken cancellationToken)
    {
        var start = await engine.StartAsync(key, request.RowVersion, user.UserId, cancellationToken);
        return start.Outcome switch
        {
            // Not cancellable: the run has started, and the answer must not say otherwise.
            JobStartOutcome.Started => Results.Accepted(value: (await ItemsAsync([start.Run!], users, CancellationToken.None))[0]),
            JobStartOutcome.Unknown => Unknown(),
            JobStartOutcome.Changed => Changed(),
            JobStartOutcome.Running => Conflict("Bu iş şu anda çalışıyor. Bitmesini bekleyin."),
            _ => throw new InvalidOperationException($"Unexpected outcome {start.Outcome}."),
        };
    }

    private static async Task<IResult> HistoryAsync(
        string key, long? before, int? take, JobRegistry registry, JobsDbContext db, IUserDirectory users, CancellationToken cancellationToken)
    {
        if (registry.Find(key) is null)
        {
            return Unknown();
        }

        if (before <= 0)
        {
            return Validation(nameof(before), "Bir çalışmanın numarası olmalı.");
        }

        var size = Math.Clamp(take ?? DefaultTake, 1, MaxTake);
        var runs = db.Runs.AsNoTracking().Where(r => r.JobKey == key);
        if (before is { } last)
        {
            runs = runs.Where(r => r.Id < last);
        }

        var rows = await runs.OrderByDescending(r => r.Id).Take(size + 1).ToListAsync(cancellationToken);
        var more = rows.Count > size;
        rows = [.. rows.Take(size)];
        return Results.Ok(new JobRunPage(await ItemsAsync(rows, users, cancellationToken), more ? rows[^1].Id : null));
    }

    private static async Task<IReadOnlyList<JobSummary>> SummariesAsync(
        IReadOnlyList<JobDefinition> definitions, JobsDbContext db, IUserDirectory users, CancellationToken cancellationToken)
    {
        var keys = definitions.Select(d => d.Key).ToList();
        var schedules = await db.Schedules.AsNoTracking().Where(s => keys.Contains(s.JobKey)).ToDictionaryAsync(s => s.JobKey, cancellationToken);
        var newest = db.Runs.Where(r => keys.Contains(r.JobKey)).GroupBy(r => r.JobKey).Select(g => g.Max(r => r.Id));
        var runs = await db.Runs.AsNoTracking().Where(r => newest.Contains(r.Id)).ToListAsync(cancellationToken);
        var items = runs.Zip(await ItemsAsync(runs, users, cancellationToken)).ToDictionary(pair => pair.First.JobKey, pair => pair.Second);

        return [.. definitions.Select(definition =>
        {
            var saved = schedules.GetValueOrDefault(definition.Key);
            var shown = saved ?? Unsaved(definition);
            var lastRun = items.GetValueOrDefault(definition.Key);
            return new JobSummary(
                definition.Key, definition.Name, definition.Description, definition.Setting, shown.Enabled, shown.Frequency, shown.Weekday,
                shown.DayOfMonth, shown.TimeOfDay, shown.Setting, shown.NextRunAt, saved?.RowVersion, lastRun,
                shown.Enabled && lastRun?.Status is JobRunStatus.Failed or JobRunStatus.Interrupted);
        })];
    }

    private static async Task<IReadOnlyList<JobRunItem>> ItemsAsync(IReadOnlyList<JobRun> runs, IUserDirectory users, CancellationToken cancellationToken)
    {
        var names = await users.FindManyAsync([.. runs.Select(r => r.StartedByUserId).OfType<Guid>().Distinct()], cancellationToken);
        return [.. runs.Select(r => new JobRunItem(
            r.Id, r.Trigger, r.StartedByUserId is { } by ? names.GetValueOrDefault(by)?.FullName : null, r.PlannedFor, r.StartedAt, r.FinishedAt,
            r.Status, r.Count, r.Setting, r.Error, r.Late))];
    }

    /// <summary>The schedule of a type nobody saved yet: off, daily at 03:00, its default setting.</summary>
    private static JobSchedule Unsaved(JobDefinition definition) => new()
    {
        JobKey = definition.Key, Frequency = JobFrequency.Daily, TimeOfDay = new TimeOnly(3, 0), Setting = definition.Setting?.Default,
    };

    private static IResult? Check(JobDefinition definition, SaveJobRequest request)
    {
        if (!Enum.IsDefined(request.Frequency))
        {
            return Validation("frequency", "Sıklığı seçin.");
        }

        if (request.Frequency == JobFrequency.Weekly && (request.Weekday is not { } weekday || !Enum.IsDefined(weekday)))
        {
            return Validation("weekday", "Haftanın gününü seçin.");
        }

        if (request.Frequency == JobFrequency.Monthly && request.DayOfMonth is not (>= 1 and <= MaxDayOfMonth))
        {
            return Validation("dayOfMonth", $"Ayın günü 1 ile {MaxDayOfMonth} arasında olmalı.");
        }

        if (request.Time is not { } time || time.Ticks % TimeSpan.TicksPerMinute != 0)
        {
            return Validation("time", "Saati saat ve dakika olarak yazın.");
        }

        return definition.Setting is { } setting && !JobRegistry.Accepts(definition, request.Setting) ? BadSetting(setting) : null;
    }

    private static IResult BadSetting(JobSetting setting) =>
        Validation("setting", $"{setting.Label} {setting.Min} ile {setting.Max} {setting.Unit} arasında olmalı.");

    private static IResult Validation(string field, string message) =>
        Results.ValidationProblem(new Dictionary<string, string[]> { [field] = [message] });

    private static IResult Unknown() => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: "Böyle bir zamanlanmış iş yok.");

    private const string ChangedText = "Ayarlar bu arada değişti. Güncel ayarlara bakıp yeniden deneyin.";

    private static IResult Changed() => Conflict(ChangedText);

    /// <summary>The window of the settings keeps the row version it was opened with, so it can only be refused again.</summary>
    private static IResult NotSaved() => Conflict($"{ChangedText} Pencereyi kapatıp yeniden açın.");

    private static IResult Conflict(string message) => Results.Problem(statusCode: StatusCodes.Status409Conflict, detail: message);
}
