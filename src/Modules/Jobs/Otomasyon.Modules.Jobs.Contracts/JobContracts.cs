namespace Otomasyon.Modules.Jobs.Contracts;

/// <summary>The permission keys of the scheduled jobs.</summary>
public static class JobsPermissions
{
    public const string Manage = "Jobs.Schedules.Manage";
}

/// <summary>How often a job runs. Stored as a number: never renumber.</summary>
public enum JobFrequency
{
    Daily = 1,
    Weekly = 2,
    Monthly = 3,
}

/// <summary>What started a run. Stored as a number: never renumber.</summary>
public enum JobRunTrigger
{
    Scheduled = 1,
    Manual = 2,
}

/// <summary>How a run stands. Stored as a number: never renumber.</summary>
public enum JobRunStatus
{
    Running = 1,
    Succeeded = 2,
    Failed = 3,

    /// <summary>The server stopped before the run ended; what it deleted stays deleted.</summary>
    Interrupted = 4,
}

/// <summary>
/// A job type with its schedule and last run. <paramref name="RowVersion"/> is null until the schedule is saved for the first
/// time; <paramref name="Failing"/> means switched on and the last run failed or was interrupted.
/// </summary>
public sealed record JobSummary(
    string Key,
    string Name,
    string Description,
    JobSetting? Setting,
    bool Enabled,
    JobFrequency Frequency,
    DayOfWeek? Weekday,
    int? DayOfMonth,
    TimeOnly Time,
    int? SettingValue,
    DateTimeOffset? NextRunAt,
    byte[]? RowVersion,
    JobRunItem? LastRun,
    bool Failing);

/// <summary>One run in the history. <paramref name="StartedBy"/> is the name of who started it by hand; <paramref name="Late"/>: well after its planned time.</summary>
public sealed record JobRunItem(
    long Id,
    JobRunTrigger Trigger,
    string? StartedBy,
    DateTimeOffset? PlannedFor,
    DateTimeOffset StartedAt,
    DateTimeOffset? FinishedAt,
    JobRunStatus Status,
    int Count,
    int? Setting,
    string? Error,
    bool Late);

/// <summary>A page of the history, newest first; <paramref name="Next"/> is what to ask the next page with, null on the last.</summary>
public sealed record JobRunPage(IReadOnlyList<JobRunItem> Items, long? Next);

/// <summary>
/// A schedule to save; <paramref name="Time"/> is Istanbul time (null, a time not given, is refused),
/// <paramref name="RowVersion"/> the one the screen read.
/// </summary>
public sealed record SaveJobRequest(
    bool Enabled,
    JobFrequency Frequency,
    DayOfWeek? Weekday,
    int? DayOfMonth,
    TimeOnly? Time,
    int? Setting,
    byte[]? RowVersion);

/// <summary>Runs a job now with its saved setting, if that is still the one the screen showed.</summary>
public sealed record RunJobRequest(byte[]? RowVersion);
