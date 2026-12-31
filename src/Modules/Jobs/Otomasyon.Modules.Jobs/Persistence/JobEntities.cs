using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.SharedKernel;

namespace Otomasyon.Modules.Jobs.Persistence;

/// <summary>When a job type runs and with what setting: one row per type, from the first save on.</summary>
internal sealed class JobSchedule : IAuditable
{
    public const int KeyLength = 100;
    public const int RowVersionLength = 8;

    public required string JobKey { get; set; }

    public bool Enabled { get; set; }

    public JobFrequency Frequency { get; set; }

    /// <summary>The day of a weekly job, null for the others.</summary>
    public DayOfWeek? Weekday { get; set; }

    /// <summary>The day (1-28) of a monthly job, null for the others.</summary>
    public int? DayOfMonth { get; set; }

    /// <summary>Istanbul time.</summary>
    public TimeOnly TimeOfDay { get; set; }

    public int? Setting { get; set; }

    /// <summary>Null when the job is off.</summary>
    public DateTimeOffset? NextRunAt { get; set; }

    /// <summary>
    /// Changes only when a person saves: a SQL Server rowversion would also change when a run is claimed, and refuse the screen
    /// for nothing.
    /// </summary>
    public byte[] RowVersion { get; set; } = NewRowVersion();

    public DateTimeOffset CreatedAt { get; set; }

    public Guid? CreatedBy { get; set; }

    public DateTimeOffset? UpdatedAt { get; set; }

    public Guid? UpdatedBy { get; set; }

    public static byte[] NewRowVersion() => System.Security.Cryptography.RandomNumberGenerator.GetBytes(RowVersionLength);
}

/// <summary>One run of a job: the history.</summary>
internal sealed class JobRun
{
    public const int ErrorLength = 500;

    private static readonly TimeSpan LateAfter = TimeSpan.FromMinutes(5);

    public long Id { get; set; }

    public required string JobKey { get; set; }

    public JobRunTrigger Trigger { get; set; }

    /// <summary>Who started it by hand.</summary>
    public Guid? StartedByUserId { get; set; }

    /// <summary>The time a scheduled run was planned for.</summary>
    public DateTimeOffset? PlannedFor { get; set; }

    public DateTimeOffset StartedAt { get; set; }

    public DateTimeOffset? FinishedAt { get; set; }

    public JobRunStatus Status { get; set; }

    /// <summary>The records deleted so far.</summary>
    public int Count { get; set; }

    /// <summary>The setting the run used.</summary>
    public int? Setting { get; set; }

    /// <summary>One of <see cref="JobRunErrors"/>; the detail is in the log.</summary>
    public string? Error { get; set; }

    public bool Late => StartedAt - PlannedFor > LateAfter;
}
