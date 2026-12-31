using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Retention;
using Otomasyon.Modules.Jobs;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Jobs.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>The two jobs that delete old records (T2-14): what goes, what stays, and in which steps.</summary>
public sealed class RetentionJobTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    /// <summary>00:30 of 16 March 2027 in Istanbul, still the 15th in UTC.</summary>
    private static readonly DateTimeOffset Now = new(2027, 3, 15, 21, 30, 0, TimeSpan.Zero);

    /// <summary>One month before: the start of 16 February in Istanbul.</summary>
    private static readonly DateTimeOffset ListCutoff = new(2027, 2, 15, 21, 0, 0, TimeSpan.Zero);

    /// <summary>Thirty days before: the start of 14 February in Istanbul.</summary>
    private static readonly DateTimeOffset NotificationCutoff = new(2027, 2, 13, 21, 0, 0, TimeSpan.Zero);

    private static readonly TimeSpan Moment = TimeSpan.FromMilliseconds(1);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly List<int> totals = [];

    [Fact]
    public async Task Both_jobs_start_off_with_12_months_and_90_days()
    {
        var registry = factory.Services.GetRequiredService<JobRegistry>();
        await using var scope = factory.Services.CreateAsyncScope();

        Assert.Equal(new JobSetting("Kapanışından bu yana", "ay", 1, 120, 12), registry.Find("inventory.distribution-lists")!.Setting);
        Assert.Equal(new JobSetting("Bildirimin yaşı", "gün", 30, 3650, 90), registry.Find("inventory.notifications")!.Setting);
        // No row is a job that is off (R2).
        Assert.False(await scope.ServiceProvider.GetRequiredService<JobsDbContext>().Schedules.AnyAsync(Ct));
    }

    [Fact]
    public async Task Lists_closed_before_the_cutoff_go_with_their_rows()
    {
        var world = await EmptyWorldAsync();
        var old = await ListAsync(world, ListCutoff.AddYears(-1));
        var recent = await ListAsync(world, ListCutoff.AddDays(1));

        await RunAsync<ClosedDistributionListsJob>(1);

        Assert.Equal([recent], await ListsAsync(world));
        Assert.Equal((2, 2), await RowsOfAsync(world, recent));
        Assert.Equal((0, 0), await RowsOfAsync(world, old));
        Assert.Equal([1], totals);
    }

    [Fact]
    public async Task An_open_list_stays_however_old()
    {
        var world = await EmptyWorldAsync();
        var open = await ListAsync(world, closedAt: null, createdAt: Now.AddYears(-20));

        await RunAsync<ClosedDistributionListsJob>(1);

        Assert.Equal([open], await ListsAsync(world));
        Assert.Equal((2, 2), await RowsOfAsync(world, open));
        Assert.Empty(totals);
    }

    [Fact]
    public async Task The_cutoff_is_the_start_of_the_Istanbul_day()
    {
        var world = await EmptyWorldAsync();
        await ListAsync(world, ListCutoff - Moment);
        var list = await ListAsync(world, ListCutoff);
        await NoteAsync(world, NotificationCutoff - Moment);
        var note = await NoteAsync(world, NotificationCutoff);

        await RunAsync<ClosedDistributionListsJob>(1);
        await RunAsync<OldNotificationsJob>(30);

        Assert.Equal([list], await ListsAsync(world));
        Assert.Equal([note], (await world.NotificationsAsync()).Select(n => n.Id));
    }

    [Fact]
    public async Task Old_notifications_go_with_their_reads()
    {
        var world = await EmptyWorldAsync();
        await NoteAsync(world, NotificationCutoff.AddYears(-1));
        var recent = await NoteAsync(world, NotificationCutoff.AddDays(1));

        await RunAsync<OldNotificationsJob>(30);

        Assert.Equal([recent], (await world.NotificationsAsync()).Select(n => n.Id));
        Assert.Equal([recent], await world.InventoryAsync(db => db.NotificationReads.Select(r => r.NotificationId).ToListAsync(Ct)));
        Assert.Equal([1], totals);
    }

    /// <summary>Records on both sides of the cutoff, at it, and lists that are open: what the preview counts is what the run deletes.</summary>
    [Theory]
    [InlineData(ClosedDistributionListsJob.Key)]
    [InlineData(OldNotificationsJob.Key)]
    public async Task Preview_counts_what_the_run_deletes(string key)
    {
        var world = await EmptyWorldAsync();
        var lists = key == ClosedDistributionListsJob.Key;
        var cutoff = lists ? ListCutoff : NotificationCutoff;
        foreach (var at in new[] { cutoff.AddYears(-3), cutoff.AddDays(-1), cutoff - Moment, cutoff, cutoff.AddDays(1) })
        {
            await (lists ? (Task)ListAsync(world, at) : NoteAsync(world, at));
        }

        if (lists)
        {
            await ListAsync(world, closedAt: null, createdAt: cutoff.AddYears(-5));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetServices<IScheduledJob>().Single(j => j.Definition.Key == key);
        var setting = job.Definition.Setting!.Min;

        var before = await job.PreviewAsync(setting, Now, Ct);
        Assert.Equal(new JobPreview(3, cutoff.AddYears(-3)), before);

        await job.RunAsync(setting, Now, Report, Ct);

        Assert.Equal([before.Count], totals);
        Assert.Equal(new JobPreview(0, null), await job.PreviewAsync(setting, Now, Ct));
    }

    [Fact]
    public async Task Batches_delete_everything_and_report_the_total()
    {
        var world = await EmptyWorldAsync();
        for (var i = 1; i <= 5; i++)
        {
            await ListAsync(world, ListCutoff.AddDays(-i));
            await NoteAsync(world, NotificationCutoff.AddDays(-i));
        }

        await RunAsync<ClosedDistributionListsJob>(1, job => job.BatchSize = 2);
        Assert.Equal([2, 4, 5], totals);
        Assert.Empty(await ListsAsync(world));

        totals.Clear();
        await RunAsync<OldNotificationsJob>(30, job => job.BatchSize = 2);
        Assert.Equal([2, 4, 5], totals);
        Assert.Empty(await world.NotificationsAsync());
    }

    /// <summary>The server stops after the first batch: the run ends with an error (the engine writes it as cut), the oldest are gone and the rest are whole.</summary>
    [Fact]
    public async Task A_stop_between_batches_leaves_whole_documents()
    {
        var world = await EmptyWorldAsync();
        var lists = new List<Guid>();
        var notes = new List<long>();
        for (var i = 1; i <= 5; i++)
        {
            lists.Add(await ListAsync(world, ListCutoff.AddDays(-i)));
            notes.Add(await NoteAsync(world, NotificationCutoff.AddDays(-i)));
        }

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync<ClosedDistributionListsJob>(1, job => job.BatchSize = 2, stopAfterFirst: true));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync<OldNotificationsJob>(30, job => job.BatchSize = 2, stopAfterFirst: true));

        Assert.Equal([2, 2], totals);
        Assert.Equal(lists.Take(3).Order(), (await ListsAsync(world)).Order());
        foreach (var list in lists.Take(3))
        {
            Assert.Equal((2, 2), await RowsOfAsync(world, list));
        }

        Assert.Equal(notes.Take(3).Order(), (await world.NotificationsAsync()).Select(n => n.Id));
        Assert.Equal(3, await world.InventoryAsync(db => db.NotificationReads.CountAsync(Ct)));
    }

    /// <summary>A stop that comes when the last record is gone is still no run that finished by itself.</summary>
    [Fact]
    public async Task A_stopped_run_deletes_nothing_more_and_never_ends_as_finished()
    {
        var world = await EmptyWorldAsync();
        var list = await ListAsync(world, ListCutoff.AddDays(-1));
        using var stopped = new CancellationTokenSource();
        await stopped.CancelAsync();
        await using var scope = factory.Services.CreateAsyncScope();

        foreach (var job in scope.ServiceProvider.GetServices<IScheduledJob>())
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => job.RunAsync(job.Definition.Setting!.Min, Now, Report, stopped.Token));
        }

        Assert.Equal([list], await ListsAsync(world));
        Assert.Empty(totals);
    }

    /// <summary>A period of nought or less would reach recent records: the job refuses it whoever calls.</summary>
    [Fact]
    public async Task A_period_outside_the_limits_deletes_nothing()
    {
        var world = await EmptyWorldAsync();
        var list = await ListAsync(world, Now.AddDays(-10));
        var note = await NoteAsync(world, Now.AddDays(-10));
        await using var scope = factory.Services.CreateAsyncScope();

        foreach (var job in scope.ServiceProvider.GetServices<IScheduledJob>())
        {
            foreach (var setting in new int?[] { null, -1, 0, job.Definition.Setting!.Min - 1, job.Definition.Setting.Max + 1 })
            {
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => job.RunAsync(setting, Now, Report, Ct));
                await Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => job.PreviewAsync(setting, Now, Ct));
            }
        }

        Assert.Equal([list], await ListsAsync(world));
        Assert.Equal([note], (await world.NotificationsAsync()).Select(n => n.Id));
    }

    private Task Report(int total, CancellationToken cancellationToken)
    {
        totals.Add(total);
        return Task.CompletedTask;
    }

    private async Task RunAsync<TJob>(int setting, Action<TJob>? change = null, bool stopAfterFirst = false) where TJob : IScheduledJob
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var job = scope.ServiceProvider.GetServices<IScheduledJob>().OfType<TJob>().Single();
        change?.Invoke(job);
        using var stopping = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        await job.RunAsync(setting, Now, async (total, ct) =>
        {
            await Report(total, ct);
            if (stopAfterFirst)
            {
                await stopping.CancelAsync();
            }
        }, stopping.Token);
    }

    /// <summary>A location with the only lists and notifications of the database: the jobs work on all of them.</summary>
    private async Task<StockWorld> EmptyWorldAsync()
    {
        var world = await StockWorld.CreateAsync(factory);
        await world.InventoryAsync(async db => await db.DistributionLists.ExecuteDeleteAsync(Ct) + await db.Notifications.ExecuteDeleteAsync(Ct));
        return world;
    }

    /// <summary>A list of two orders with one product each, straight into the tables.</summary>
    private static async Task<Guid> ListAsync(StockWorld world, DateTimeOffset? closedAt, DateTimeOffset? createdAt = null)
    {
        var product = Guid.NewGuid();
        Guid[] orders = [await world.WriteOrderAsync(product, 1, 0), await world.WriteOrderAsync(product, 1, 0)];
        return await world.InventoryAsync(async db =>
        {
            var list = new DistributionList
            {
                Id = Guid.CreateVersion7(), CompanyId = world.Branch.Id, Code = await db.NextDistributionListCodeAsync(Ct), BranchId = world.Branch.Id,
                RequestHash = new byte[32], CreatedAt = createdAt ?? closedAt!.Value.AddHours(-2), ClosedAt = closedAt,
            };
            db.Add(list);
            foreach (var (order, i) in orders.Select((o, i) => (o, i)))
            {
                db.Add(new DistributionListOrder { ListId = list.Id, OrderId = order, Position = i + 1, IsOpen = closedAt is null });
                db.Add(new DistributionListLine { ListId = list.Id, OrderId = order, ProductId = product, Quantity = 1 });
            }

            await db.SaveChangesAsync(Ct);
            return list.Id;
        });
    }

    /// <summary>A notification one person has read.</summary>
    private static async Task<long> NoteAsync(StockWorld world, DateTimeOffset at)
    {
        var note = await world.NoteAsync(NotificationKind.UrgentOrder, DocumentKind.CustomerOrder, Guid.NewGuid(), at: at);
        return await world.InventoryAsync(async db =>
        {
            db.Add(new NotificationRead { NotificationId = note.Id, UserId = world.AdminId, ReadAt = at });
            await db.SaveChangesAsync(Ct);
            return note.Id;
        });
    }

    private static Task<List<Guid>> ListsAsync(StockWorld world) => world.InventoryAsync(db => db.DistributionLists.Select(l => l.Id).ToListAsync(Ct));

    private static Task<(int Orders, int Lines)> RowsOfAsync(StockWorld world, Guid list) => world.InventoryAsync(async db =>
        (await db.DistributionListOrders.CountAsync(o => o.ListId == list, Ct), await db.DistributionListLines.CountAsync(l => l.ListId == list, Ct)));
}
