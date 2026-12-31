using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Jobs.Contracts;

namespace Otomasyon.Modules.Inventory.Retention;

/// <summary>Deletes the distribution lists closed longer ago than the period, their orders and goods with them (T2-14). An open list has no age.</summary>
internal sealed class ClosedDistributionListsJob(InventoryDbContext db) : IScheduledJob
{
    public const string Key = "inventory.distribution-lists";

    private static readonly JobDefinition Job = new(
        Key,
        "Eski dağıtım listelerini sil",
        "Kapanışının üzerinden seçilen süre geçmiş dağıtım listelerini satırlarıyla siler. Açık listelere, siparişlere, teslim fişlerine ve stok hareketlerine dokunmaz.",
        new JobSetting("Kapanışından bu yana", "ay", Min: 1, Max: 120, Default: 12),
        ["inventory.DistributionLists", "inventory.DistributionListOrders", "inventory.DistributionListItems"]);

    public JobDefinition Definition => Job;

    /// <summary>Lists deleted by one statement: few, because each takes its orders and goods along, so that a table lock, if it comes to one, is short.</summary>
    internal int BatchSize { get; set; } = 100;

    public async Task<JobPreview> PreviewAsync(int? setting, DateTimeOffset now, CancellationToken cancellationToken) =>
        await Old(Cutoff(setting, now)).GroupBy(_ => 1).Select(g => new JobPreview(g.Count(), g.Min(l => l.ClosedAt))).SingleOrDefaultAsync(cancellationToken)
            ?? new JobPreview(0, null);

    public Task RunAsync(int? setting, DateTimeOffset now, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        var old = Old(Cutoff(setting, now));
        return RetentionBatches.RunAsync(
            () => old.OrderBy(l => l.ClosedAt).ThenBy(l => l.Id).Take(BatchSize).Select(l => l.Id).ToListAsync(cancellationToken),
            ids => old.Where(l => ids.Contains(l.Id)).ExecuteDeleteAsync(cancellationToken),
            progress, cancellationToken);
    }

    /// <summary>The start of the Istanbul day so many months ago.</summary>
    private static DateTimeOffset Cutoff(int? setting, DateTimeOffset now) =>
        IstanbulDate.StartOf(IstanbulDate.Of(now).AddMonths(-RetentionBatches.Period(Job, setting)));

    /// <summary>The one condition of the preview, the choice of a batch and the deletion itself.</summary>
    private IQueryable<DistributionList> Old(DateTimeOffset cutoff) => db.DistributionLists.Where(l => l.ClosedAt != null && l.ClosedAt < cutoff);
}
