namespace Otomasyon.Modules.Jobs.Contracts;

/// <summary>The one whole number a person sets for a job (a retention period): its label, unit, limits and starting value.</summary>
public sealed record JobSetting(string Label, string Unit, int Min, int Max, int Default);

/// <summary>
/// What a job type is. <paramref name="Key"/> is stored with its schedule and history and never changes;
/// <paramref name="Description"/> says what is deleted and what is never touched; <paramref name="EmptiedTables"/> names every
/// table the job deletes from as <c>schema.Table</c>, the cascaded ones included (never sent to a client).
/// </summary>
public sealed record JobDefinition(string Key, string Name, string Description, JobSetting? Setting, IReadOnlyList<string> EmptiedTables);

/// <summary>What a run would delete now, and how old the oldest of it is.</summary>
public sealed record JobPreview(int Count, DateTimeOffset? Oldest);

/// <summary>
/// A job type a module offers (T2-14): registered as a scoped <see cref="IScheduledJob"/>, planned and run by the Jobs module.
/// The preview and the run choose their records by the same query.
/// </summary>
public interface IScheduledJob
{
    JobDefinition Definition { get; }

    Task<JobPreview> PreviewAsync(int? setting, DateTimeOffset now, CancellationToken cancellationToken);

    /// <summary>
    /// Works in short batches, each its own transaction, and reports the total so far to <paramref name="progress"/> after each.
    /// Throws when the token is cancelled between batches: a run that returns counts as finished.
    /// </summary>
    Task RunAsync(int? setting, DateTimeOffset now, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken);
}
