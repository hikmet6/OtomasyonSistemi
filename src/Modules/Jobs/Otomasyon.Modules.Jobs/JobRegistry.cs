using System.Diagnostics.CodeAnalysis;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;

namespace Otomasyon.Modules.Jobs;

/// <summary>The job types the modules offer, read once; a duplicate key or a bad definition is a programming error and stops the start.</summary>
internal sealed class JobRegistry
{
    private readonly Dictionary<string, JobDefinition> byKey = new(StringComparer.Ordinal);

    public JobRegistry(IServiceScopeFactory scopes)
    {
        using var scope = scopes.CreateScope();
        foreach (var definition in scope.ServiceProvider.GetServices<IScheduledJob>().Select(job => job.Definition))
        {
            if (string.IsNullOrWhiteSpace(definition.Key) || definition.Key.Length > JobSchedule.KeyLength)
            {
                throw new InvalidOperationException($"The scheduled job key '{definition.Key}' is empty or too long.");
            }

            if (definition.Setting is { } setting && !InRange(setting, setting.Default))
            {
                throw new InvalidOperationException($"The default setting of the scheduled job '{definition.Key}' is outside its limits.");
            }

            if (!byKey.TryAdd(definition.Key, definition))
            {
                throw new InvalidOperationException($"Two scheduled jobs have the key '{definition.Key}'.");
            }
        }
    }

    /// <summary>Every type in the order the modules registered them.</summary>
    public IReadOnlyCollection<JobDefinition> All => byKey.Values;

    public JobDefinition? Find(string key) => byKey.GetValueOrDefault(key);

    /// <summary>Whether the job can run with this value: a job without a setting takes none.</summary>
    public static bool Accepts(JobDefinition definition, int? setting) =>
        definition.Setting is { } limits ? InRange(limits, setting) : setting is null;

    private static bool InRange(JobSetting setting, [NotNullWhen(true)] int? value) => value >= setting.Min && value <= setting.Max;
}
