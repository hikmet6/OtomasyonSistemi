using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Jobs.Contracts;

namespace Otomasyon.Modules.Inventory.Retention;

/// <summary>Deletes the notifications older than the period, who read them with them (T2-14); the documents they tell of stay.</summary>
internal sealed class OldNotificationsJob(InventoryDbContext db) : IScheduledJob
{
    public const string Key = "inventory.notifications";

    private static readonly JobDefinition Job = new(
        Key,
        "Eski bildirimleri sil",
        "Seçilen süreden eski bildirimleri okundu bilgileriyle siler. Bildirimin anlattığı belgeye dokunmaz.",
        new JobSetting("Bildirimin yaşı", "gün", Min: 30, Max: 3650, Default: 90),
        ["inventory.Notifications", "inventory.NotificationReads"]);

    public JobDefinition Definition => Job;

    /// <summary>Notifications deleted by one statement.</summary>
    internal int BatchSize { get; set; } = 500;

    public async Task<JobPreview> PreviewAsync(int? setting, DateTimeOffset now, CancellationToken cancellationToken) =>
        await Old(Cutoff(setting, now)).GroupBy(_ => 1).Select(g => new JobPreview(g.Count(), g.Min(n => n.CreatedAt))).SingleOrDefaultAsync(cancellationToken)
            ?? new JobPreview(0, null);

    public Task RunAsync(int? setting, DateTimeOffset now, Func<int, CancellationToken, Task> progress, CancellationToken cancellationToken)
    {
        var old = Old(Cutoff(setting, now));
        return RetentionBatches.RunAsync(
            () => old.OrderBy(n => n.CreatedAt).ThenBy(n => n.Id).Take(BatchSize).Select(n => n.Id).ToListAsync(cancellationToken),
            ids => old.Where(n => ids.Contains(n.Id)).ExecuteDeleteAsync(cancellationToken),
            progress, cancellationToken);
    }

    /// <summary>The start of the Istanbul day so many days ago.</summary>
    private static DateTimeOffset Cutoff(int? setting, DateTimeOffset now) =>
        IstanbulDate.StartOf(IstanbulDate.Of(now).AddDays(-RetentionBatches.Period(Job, setting)));

    /// <summary>The one condition of the preview, the choice of a batch and the deletion itself.</summary>
    private IQueryable<Notification> Old(DateTimeOffset cutoff) => db.Notifications.Where(n => n.CreatedAt < cutoff);
}
