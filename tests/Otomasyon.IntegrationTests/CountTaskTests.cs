using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The count task (T2-05, K5, K6, K11): every approved count of the shelf closes it and nothing else about a count does, a
/// shelf made inactive closes it too, and its list says what waits without a quantity.
/// </summary>
public sealed class CountTaskTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A world whose shelf AA01 holds 10 of a card and has a task, opened by a mark on a pick list.</summary>
    private async Task<(StockWorld World, Guid Product, PickListDetail List)> MarkedAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.GreaseAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var list = await world.ListedAsync((product.Id, 3));
        return (world, product.Id, await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id));
    }

    private static Task<CountTask> TaskAsync(StockWorld world) =>
        world.InventoryAsync(db => db.CountTasks.AsNoTracking().SingleAsync(t => t.BranchId == world.Branch.Id, Ct));

    private static async Task<ApproveCountRequest> ApprovalAsync(StockWorld world, Guid count) => new(
        StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(count)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id);

    [Fact]
    public async Task Finishing_without_a_difference_closes_it_with_the_count()
    {
        var (world, product, list) = await MarkedAsync();

        var (count, approval) = await world.CountedAndApprovedAsync("AA01", Pile(product, 10));

        Assert.Null(approval);
        var task = await TaskAsync(world);
        Assert.Equal((CountTaskCloseKind.Counted, count.Header.Id, world.AdminId), (task.CloseKind, task.CountId!.Value, task.ClosedBy!.Value));
        var miss = (await world.Admin.PickListAsync(list.Header.Id)).Lines[0].Misses.Single();
        Assert.Equal((false, CountTaskCloseKind.Counted, count.Header.Code), (miss.IsTaskOpen, miss.CloseKind, miss.CountCode));

        using var late = await world.Admin.WithdrawMissAsync(list.Header.Id, miss.Id);
        Assert.Equal(HttpStatusCode.Conflict, late.StatusCode);
    }

    [Fact]
    public async Task Approving_a_difference_closes_it_and_waiting_for_it_does_not()
    {
        var (world, product, _) = await MarkedAsync();
        var count = (await world.Admin.StartedAsync(world.Bin("AA01").Id)).Header.Id;
        await world.Admin.CountedAsync(count, Pile(product, 7));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count)).Status);
        Assert.Null((await TaskAsync(world)).ClosedAt);
        using (await world.Admin.ReturnCountAsync(count, "Yeniden say"))
        {
            Assert.Null((await TaskAsync(world)).ClosedAt);
        }

        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count)).Status);
        using var approver = await world.OperatorAsync(Approver);
        await approver.ApprovedAsync(count, await ApprovalAsync(world, count));

        var task = await TaskAsync(world);
        Assert.Equal((CountTaskCloseKind.Counted, count), (task.CloseKind, task.CountId));
        Assert.NotEqual(world.AdminId, task.ClosedBy);
        Assert.Equal(7, await world.QuantityAsync(product, "AA01"));
    }

    /// <summary>The difference is gone when it is approved: the count closes without a movement, and the task with it.</summary>
    [Fact]
    public async Task Approving_without_a_movement_closes_it()
    {
        var (world, product, _) = await MarkedAsync();
        var count = (await world.Admin.StartedAsync(world.Bin("AA01").Id)).Header.Id;
        await world.Admin.CountedAsync(count, Pile(product, 12));
        await world.Admin.SubmittedAsync(count);
        await world.InventoryAsync(db => db.StockQuants.Where(q => q.BinId == world.Bin("AA01").Id).ExecuteUpdateAsync(s => s.SetProperty(q => q.Quantity, 12m), Ct));

        var approval = await world.Admin.ApprovedAsync(count, await ApprovalAsync(world, count));

        Assert.Null(approval.MovementId);
        Assert.Equal((CountTaskCloseKind.Counted, count), ((await TaskAsync(world)).CloseKind, (await TaskAsync(world)).CountId));
    }

    [Fact]
    public async Task A_cancelled_count_leaves_it_and_one_started_before_the_mark_closes_it()
    {
        var (world, product, list) = await MarkedAsync();
        var cancelled = (await world.Admin.StartedAsync(world.Bin("AA01").Id)).Header.Id;
        using (await world.Admin.CancelCountAsync(cancelled))
        {
            Assert.Null((await TaskAsync(world)).ClosedAt);
        }

        await world.Admin.WithdrawnMissAsync(list.Header.Id, list.Lines[0].Misses.Single().Id);
        var early = (await world.Admin.StartedAsync(world.Bin("AA01").Id)).Header.Id;
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        await world.Admin.CountedAsync(early, Pile(product, 10));
        await world.Admin.SubmittedAsync(early);

        var tasks = await world.InventoryAsync(db => db.CountTasks.AsNoTracking().Where(t => t.BranchId == world.Branch.Id).OrderBy(t => t.CreatedAt).ToListAsync(Ct));
        Assert.Equal([(CountTaskCloseKind.Withdrawn, null), (CountTaskCloseKind.Counted, early)], tasks.Select(t => (t.CloseKind!.Value, t.CountId)));
    }

    /// <summary>The withdrawal of the last mark while the shelf is counted leaves the count running (K3).</summary>
    [Fact]
    public async Task Withdrawing_the_last_mark_leaves_a_running_count_alone()
    {
        var (world, product, list) = await MarkedAsync();
        var count = (await world.Admin.StartedAsync(world.Bin("AA01").Id)).Header.Id;

        await world.Admin.WithdrawnMissAsync(list.Header.Id, list.Lines[0].Misses.Single().Id);
        await world.Admin.CountedAsync(count, Pile(product, 10));

        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(count)).Status);
        Assert.Equal((CountTaskCloseKind.Withdrawn, null), ((await TaskAsync(world)).CloseKind, (await TaskAsync(world)).CountId));
    }

    [Fact]
    public async Task A_shelf_made_inactive_closes_it_and_a_shelf_with_a_task_is_never_deleted()
    {
        var (world, product, list) = await MarkedAsync();
        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product, 10, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Bin("AA02").Id))]));

        using var updated = await world.Admin.PutAsJsonAsync($"/api/bins/{world.Bin("AA01").Id}", new UpdateBinRequest("AA01", null, false), Ct);
        updated.EnsureSuccessStatusCode();

        var task = await TaskAsync(world);
        Assert.Equal((CountTaskCloseKind.BinClosed, null, world.AdminId), (task.CloseKind, task.CountId, task.ClosedBy));
        Assert.Equal(CountTaskCloseKind.BinClosed, (await world.Admin.PickListAsync(list.Header.Id)).Lines[0].Misses.Single().CloseKind);

        // A shelf that has a task had goods; should one ever have none, the database keeps it all the same.
        var bare = await StockWorld.CreateAsync(factory, true, "BB01");
        await bare.InventoryAsync(async db =>
        {
            db.Add(new CountTask { Id = Guid.NewGuid(), CompanyId = Guid.NewGuid(), BranchId = bare.Branch.Id, BinId = bare.Bin("BB01").Id, CreatedAt = DateTimeOffset.UtcNow });
            return await db.SaveChangesAsync(Ct);
        });
        using var deleted = await bare.Admin.DeleteAsync($"/api/bins/{bare.Bin("BB01").Id}", Ct);
        Assert.Contains("Bu rafın stok geçmişi var", await deleted.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_task_list_names_the_shelf_the_cards_and_its_open_count_the_oldest_first()
    {
        var (world, product, _) = await MarkedAsync();
        var bearing = await world.BearingAsync("6204 2RS");
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        await world.ReceiveAsync(bearing.Id, "AA02", 5);
        var list = await world.ListedAsync((bearing.Id, 7));
        foreach (var line in list.Lines)
        {
            await world.Admin.MarkedMissingAsync(list.Header.Id, line, line.SuggestedBinId!.Value);
        }

        var count = await world.Admin.StartedAsync(world.Bin("AA02").Id);
        using var counter = await world.OperatorAsync(Counter);

        var tasks = await counter.CountTasksAsync($"?branchId={world.Branch.Id}");

        Assert.Equal((2, 2), (tasks.Total, tasks.Items.Count));
        var (first, second) = (tasks.Items[0], tasks.Items[1]);
        Assert.Equal(("AA01", world.Branch.Id, world.Branch.Code, 2, null, null), (first.BinCode, first.BranchId, first.BranchCode, first.MissCount, first.OpenCountId, first.OpenCountStatus));
        Assert.Equal(2, first.Products.Count);
        Assert.Contains("6204 2RS", first.Products);
        Assert.NotNull(first.OpenedByName);
        Assert.Equal(("AA02", 1, count.Header.Id, count.Header.Code, CountStatus.Counting), (second.BinCode, second.MissCount, second.OpenCountId, second.OpenCountCode, second.OpenCountStatus));
        Assert.Equal("AA02", Assert.Single((await counter.CountTasksAsync($"?branchId={world.Branch.Id}&skip=1&take=1")).Items).BinCode);

        // The counter of work leaves out the shelf that is being counted (K12); it is back when the count is cancelled.
        var summary = await counter.CountSummaryAsync(world.Branch.Id);
        Assert.Equal((2, 1), (summary.OpenTasks, summary.TasksToCount));
        using (await world.Admin.CancelCountAsync(count.Header.Id))
        {
            Assert.Equal((2, 2), ((await counter.CountSummaryAsync()).OpenTasks, (await counter.CountSummaryAsync()).TasksToCount));
        }

        await world.CountedAndApprovedAsync("AA02", Pile(bearing.Id, 5, list.Lines[0].ConditionId));
        Assert.Equal((1, 1), ((await counter.CountSummaryAsync()).OpenTasks, (await counter.CountSummaryAsync()).TasksToCount));
        Assert.Equal("AA01", Assert.Single((await counter.CountTasksAsync(string.Empty)).Items).BinCode);
        Assert.NotEqual(Guid.Empty, product);
    }

    [Fact]
    public async Task The_task_list_needs_the_permission_and_shows_only_the_callers_locations()
    {
        var (world, _, _) = await MarkedAsync();
        var elsewhere = await StockWorld.CreateAsync(factory, true, "CC01");
        using var nobody = await world.OperatorAsync([InventoryPermissions.StockView]);
        using var stranger = await elsewhere.OperatorAsync(Counter);

        async Task<HttpStatusCode> Status(HttpClient client, string query)
        {
            using var response = await client.GetAsync("/api/counts/tasks" + query, Ct);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await Status(nobody, string.Empty));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(stranger, $"?branchId={world.Branch.Id}"));
        Assert.Equal((HttpStatusCode.BadRequest, HttpStatusCode.BadRequest), (await Status(stranger, "?skip=-1"), await Status(stranger, "?take=201")));
        Assert.Equal(0, (await stranger.CountTasksAsync(string.Empty)).Total);
        Assert.Equal(0, (await stranger.CountSummaryAsync()).OpenTasks);
    }
}
