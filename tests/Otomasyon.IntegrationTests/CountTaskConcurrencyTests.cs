using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using static Otomasyon.IntegrationTests.CountTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-05 under real SQL Server concurrency (K1, K3, K5, K17): 20 rounds from a barrier each. After every round a shelf has at
/// most one open task, a line at most one live mark in a task, and no open task stands without a live mark; nobody is
/// answered with a deadlock.
/// </summary>
public sealed class CountTaskConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<IReadOnlyList<HttpStatusCode>> StatusesAsync(IEnumerable<HttpResponseMessage> responses, params HttpStatusCode[] allowed)
    {
        var statuses = new List<HttpStatusCode>();
        foreach (var response in responses)
        {
            var text = await response.Content.ReadAsStringAsync(Ct);
            Assert.True(response.IsSuccessStatusCode || allowed.Contains(response.StatusCode), $"{(int)response.StatusCode}: {text}");
            Assert.DoesNotContain(Otomasyon.Modules.Inventory.Stock.StockPosting.BusyMessage, text, StringComparison.Ordinal);
            statuses.Add(response.StatusCode);
            response.Dispose();
        }

        return statuses;
    }

    private static async Task<(List<CountTask> Tasks, List<ShelfMiss> Misses)> HoldsAsync(StockWorld world)
    {
        var tasks = await world.InventoryAsync(db => db.CountTasks.AsNoTracking().Where(t => t.BranchId == world.Branch.Id).OrderBy(t => t.CreatedAt).ToListAsync(Ct));
        var ids = tasks.Select(t => t.Id).ToList();
        var misses = await world.InventoryAsync(db => db.ShelfMisses.AsNoTracking().Where(m => ids.Contains(m.TaskId)).ToListAsync(Ct));
        var live = misses.Where(m => m.WithdrawnAt is null).ToList();
        Assert.All(tasks.Where(t => t.ClosedAt is null).GroupBy(t => t.BinId), g => Assert.Single(g));
        Assert.All(live.GroupBy(m => (m.TaskId, m.LineId)), g => Assert.Single(g));
        Assert.All(tasks.Where(t => t.ClosedAt is null), t => Assert.Contains(live, m => m.TaskId == t.Id));
        return (tasks, misses);
    }

    private static async Task<(Guid ProductId, PickListDetail List)> RoundAsync(StockWorld world, string shelf = "A-01")
    {
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, shelf, 10);
        return (product.Id, await world.ListedAsync((product.Id, 3)));
    }

    /// <summary>Withdraws what a round left, so the next one starts without an open task.</summary>
    private static async Task ClearAsync(StockWorld world, IEnumerable<ShelfMiss> misses, IEnumerable<CountTask> tasks)
    {
        var open = tasks.Where(t => t.ClosedAt is null).Select(t => t.Id).ToHashSet();
        foreach (var miss in misses.Where(m => m.WithdrawnAt is null && open.Contains(m.TaskId)))
        {
            await world.Admin.WithdrawnMissAsync(miss.PickListId, miss.Id);
        }
    }

    [Fact]
    public async Task Two_people_on_one_line_leave_one_mark()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        using var picker = await world.OperatorAsync(PickingTestData.Picker);
        using var colleague = await world.OperatorAsync(PickingTestData.Picker);
        for (var round = 0; round < Rounds; round++)
        {
            var (_, list) = await RoundAsync(world);

            await StatusesAsync(await StartLine.RunAsync(4, i => (i % 2 == 0 ? picker : colleague).MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id)));

            var (tasks, misses) = await HoldsAsync(world);
            Assert.Equal(round + 1, tasks.Count);
            Assert.Single(misses, m => m.PickListId == list.Header.Id);
            await ClearAsync(world, misses, tasks);
        }
    }

    [Fact]
    public async Task Two_lists_on_one_shelf_share_one_task()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            PickListDetail[] lists = [(await RoundAsync(world)).List, (await RoundAsync(world)).List, (await RoundAsync(world)).List];

            await StatusesAsync(await StartLine.RunAsync(3, i => world.Admin.MarkMissingAsync(lists[i].Header.Id, lists[i].Lines[0], world.Bin("A-01").Id)));

            var (tasks, misses) = await HoldsAsync(world);
            Assert.Equal(round + 1, tasks.Count);
            Assert.Equal(3, misses.Count(m => m.TaskId == tasks[^1].Id));
            await ClearAsync(world, misses, tasks);
        }
    }

    /// <summary>A double tap of one worker, and in every other round the same key from two of them.</summary>
    [Fact]
    public async Task A_double_tap_with_one_key_is_one_mark()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        using var picker = await world.OperatorAsync(PickingTestData.Picker);
        using var colleague = await world.OperatorAsync(PickingTestData.Picker);
        for (var round = 0; round < Rounds; round++)
        {
            var (_, list) = await RoundAsync(world);
            var key = Key;

            await StatusesAsync(await StartLine.RunAsync(4, i =>
                (i % 2 == 0 || round % 2 == 0 ? picker : colleague).MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id, key)));

            var (tasks, misses) = await HoldsAsync(world);
            Assert.Single(misses, m => m.PickListId == list.Header.Id);
            await ClearAsync(world, misses, tasks);
        }
    }

    /// <summary>One key for two shelves at once: each request holds another shelf's row, so only the key itself keeps them apart.</summary>
    [Fact]
    public async Task One_key_on_two_shelves_marks_one_of_them()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, list) = await RoundAsync(world);
            await world.ReceiveAsync(product, "A-02", 10);
            var key = Key;

            var statuses = await StatusesAsync(
                await StartLine.RunAsync(2, i => world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin(i == 0 ? "A-01" : "A-02").Id, key)),
                HttpStatusCode.Conflict);

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses.Order());
            var (tasks, misses) = await HoldsAsync(world);
            Assert.Single(misses, m => m.PickListId == list.Header.Id);
            Assert.Single(tasks, t => t.ClosedAt is null);
            await ClearAsync(world, misses, tasks);
        }
    }

    /// <summary>
    /// A mark and the closing of its list at once: neither fails or deadlocks, and the answer agrees with the data (a mark that
    /// was accepted is there, a refused one is not). That the mark waits for the closing is the test below.
    /// </summary>
    [Fact]
    public async Task A_mark_and_the_closing_of_its_list_come_one_after_the_other()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (_, list) = await RoundAsync(world);
            var id = list.Header.Id;

            var statuses = await StatusesAsync(
                await StartLine.RunAsync(2, i => i == 0
                    ? world.Admin.MarkMissingAsync(id, list.Lines[0], world.Bin("A-01").Id)
                    : world.Admin.ClosePickListAsync(id, "Bulunamadı")),
                HttpStatusCode.Conflict);

            Assert.Equal(HttpStatusCode.OK, statuses[1]);
            var (tasks, misses) = await HoldsAsync(world);
            Assert.Equal(statuses[0] == HttpStatusCode.OK ? 1 : 0, misses.Count(m => m.PickListId == id));
            await ClearAsync(world, misses, tasks);
        }
    }

    /// <summary>
    /// An inactive shelf is never left with an open task (K6): the one another line had opened before the round is closed with
    /// the shelf, and a mark sent at the same moment opens no other. That mark comes after the goods have left in practice, and
    /// is refused; the round does not depend on it.
    /// </summary>
    [Fact]
    public async Task A_mark_and_its_shelf_made_inactive_leave_no_task_open_there()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var shelf = world.Bin("A-01").Id;
        Task<HttpResponseMessage> ActiveAsync(bool active) => world.Admin.PutAsJsonAsync($"/api/bins/{shelf}", new UpdateBinRequest("A-01", null, active), Ct);
        for (var round = 0; round < Rounds; round++)
        {
            var (product, list) = await RoundAsync(world);
            var (waiting, before) = await RoundAsync(world);
            await world.Admin.MarkedMissingAsync(before.Header.Id, before.Lines[0], shelf);

            // The shelf must be empty to be closed, so its goods leave in the same breath.
            await StatusesAsync(
                await StartLine.RunAsync(2, async i =>
                {
                    if (i == 0)
                    {
                        return await world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], shelf);
                    }

                    await world.PostedAsync(new PostingRequest(MovementKind.Move,
                        [.. new[] { product, waiting }.Select(p => new PostingLine(p, 10, From: new StockSource(BinId: shelf), To: new StockTarget(world.Bin("A-02").Id)))]));
                    return await ActiveAsync(false);
                }),
                HttpStatusCode.Conflict);

            var (tasks, _) = await HoldsAsync(world);
            Assert.False(await world.InventoryAsync(db => db.Bins.Where(b => b.Id == shelf).Select(b => b.IsActive).SingleAsync(Ct)));
            Assert.DoesNotContain(tasks, t => t.ClosedAt is null);
            Assert.Equal(round + 1, tasks.Count(t => t.CloseKind == CountTaskCloseKind.BinClosed));
            using var opened = await ActiveAsync(true);
            opened.EnsureSuccessStatusCode();
        }
    }

    /// <summary>
    /// The list's row is held shared while a mark is checked and written (E-4): a closing that is not committed yet is waited
    /// for, and the mark then sees it. Read without the lock, the list would still look open.
    /// </summary>
    [Fact]
    public async Task A_mark_waits_for_a_closing_that_is_under_way_and_then_sees_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (_, list) = await RoundAsync(world);

        var marking = await world.InventoryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            Assert.Equal(1, await db.PickLists.Where(l => l.Id == list.Header.Id).ExecuteUpdateAsync(
                set => set.SetProperty(l => l.ClosedAt, DateTimeOffset.UtcNow).SetProperty(l => l.CloseKind, PickCloseKind.Manual).SetProperty(l => l.CloseReason, "Vazgeçildi"), Ct));
            var sent = Task.Run(() => world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id), Ct);
            await Task.Delay(TimeSpan.FromSeconds(1.5), Ct);
            Assert.False(sent.IsCompleted, "The mark did not wait for the closing.");
            await transaction.CommitAsync(Ct);
            return new { Sent = sent };
        });

        using var refused = await marking.Sent;
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Contains("Liste kapalı.", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Empty((await HoldsAsync(world)).Misses);
    }

    [Fact]
    public async Task A_mark_and_the_withdrawal_of_the_last_one_leave_no_task_without_a_mark()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (first, second) = ((await RoundAsync(world)).List, (await RoundAsync(world)).List);
            var miss = (await world.Admin.MarkedMissingAsync(first.Header.Id, first.Lines[0], world.Bin("A-01").Id)).Lines[0].Misses.Single();

            await StatusesAsync(await StartLine.RunAsync(2, i => i == 0
                ? world.Admin.WithdrawMissAsync(first.Header.Id, miss.Id)
                : world.Admin.MarkMissingAsync(second.Header.Id, second.Lines[0], world.Bin("A-01").Id)));

            var (tasks, misses) = await HoldsAsync(world);
            Assert.Single(tasks, t => t.ClosedAt is null);
            await ClearAsync(world, misses, tasks);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_mark_and_the_end_of_a_count_leave_the_shelf_counted_or_waiting_once_more(bool differs)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, list) = await RoundAsync(world);
            var (_, second) = await RoundAsync(world);
            await world.Admin.MarkedMissingAsync(second.Header.Id, second.Lines[0], world.Bin("A-01").Id);
            var count = (await world.Admin.StartedAsync(world.Bin("A-01").Id)).Header.Id;
            var shelf = await world.InventoryAsync(db => db.StockQuants.Where(q => q.BinId == world.Bin("A-01").Id && q.Quantity > 0)
                .GroupBy(q => new { q.ProductId, q.ConditionId }).Select(g => new { g.Key, Quantity = g.Sum(q => q.Quantity) }).ToListAsync(Ct));
            await world.Admin.CountedAsync(count, [.. shelf.Select(q => Pile(q.Key.ProductId, q.Quantity - (differs && q.Key.ProductId == product ? 2 : 0), q.Key.ConditionId))]);
            ApproveCountRequest? approval = null;
            if (differs)
            {
                await world.Admin.SubmittedAsync(count);
                approval = new ApproveCountRequest(Key, (await world.Admin.ReviewAsync(count)).Stamp, reason.Id);
            }

            await StatusesAsync(await StartLine.RunAsync(2, i =>
                i == 1 ? world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-01").Id)
                : differs ? world.Admin.ApproveCountAsync(count, approval!) : world.Admin.SubmitCountAsync(count)));

            // Before the end the mark is in the counted task; after it, it opened a new one. The count closed what was there.
            var (tasks, misses) = await HoldsAsync(world);
            var mark = Assert.Single(misses, m => m.PickListId == list.Header.Id);
            var counted = Assert.Single(tasks, t => t.CountId == count);
            var open = tasks.SingleOrDefault(t => t.ClosedAt is null);
            Assert.Equal(open?.Id ?? counted.Id, mark.TaskId);
            Assert.NotNull(counted.ClosedAt);
            await ClearAsync(world, misses, tasks);
        }
        Assert.Empty(watch.Lost);
    }

    /// <summary>The mark reads what the line has left under the list's lock, so a picking of the line is before or after it, never between.</summary>
    [Fact]
    public async Task A_mark_and_the_picking_of_its_line_agree_on_what_was_left()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (_, list) = await RoundAsync(world);
            var line = list.Lines[0];

            await StatusesAsync(
                await StartLine.RunAsync(2, i => i == 0
                    ? world.Admin.PickAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("A-01").Id, round % 2 == 0 ? 3 : 1))
                    : world.Admin.MarkMissingAsync(list.Header.Id, line, world.Bin("A-01").Id)),
                HttpStatusCode.Conflict);

            var (tasks, misses) = await HoldsAsync(world);
            Assert.All(misses.Where(m => m.LineId == line.Id), m => Assert.Equal(3m, m.MissingQuantity + m.PickedQuantity));
            Assert.All(misses.Where(m => m.LineId == line.Id), m => Assert.Equal(10m, m.SystemQuantity + m.PickedQuantity));
            await ClearAsync(world, misses, tasks);
        }
    }
}
