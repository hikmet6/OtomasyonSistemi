using Otomasyon.Modules.Jobs.Contracts;

namespace Otomasyon.Modules.Inventory.Retention;

/// <summary>What the jobs that delete old records share (T2-14).</summary>
internal static class RetentionBatches
{
    /// <summary>
    /// Deletes batch after batch until <paramref name="nextAsync"/> finds nothing. Each batch is one statement, so one short
    /// transaction: a run that is cut leaves whole records behind. Throws when the server stops between two batches.
    /// </summary>
    public static async Task RunAsync<TId>(
        Func<Task<List<TId>>> nextAsync, Func<List<TId>, Task<int>> deleteAsync, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        var total = 0;
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var ids = await nextAsync();
            if (ids.Count == 0)
            {
                return;
            }

            total += await deleteAsync(ids);
            await progress(total, cancellationToken);
        }
    }

    /// <summary>The saved period; one outside the job's limits is refused here too, because a short or negative one would delete recent records.</summary>
    public static int Period(JobDefinition definition, int? setting) =>
        setting is { } period && definition.Setting is { } limits && period >= limits.Min && period <= limits.Max
            ? period
            : throw new ArgumentOutOfRangeException(nameof(setting), setting, $"The period of the scheduled job '{definition.Key}' is outside its limits.");
}
