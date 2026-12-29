using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Bulunamadı" on a pick list (T2-05, K2, K3): what a mark says, that it moves and holds nothing, that a repeated or a
/// second one finds the first, and who may write and withdraw one.
/// </summary>
public sealed class ShelfMissTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>Everything a mark must leave alone: the balances, the allocation, Satılabilir, the ledger and the shelf's lock.</summary>
    private static async Task<string> StockAsync(StockWorld world, Guid product)
    {
        var quants = (await world.QuantsAsync(product)).OrderBy(q => q.Id).Select(q => $"{q.Id}:{q.Quantity}");
        var allocated = await world.InventoryAsync(db => db.ProductAllocations.Where(a => a.ProductId == product).SumAsync(a => a.Quantity, Ct));
        var row = Assert.Single((await world.Admin.StockStatusAsync($"?productId={product}")).Items);
        var locks = await world.InventoryAsync(db => db.Bins.CountAsync(b => b.BranchId == world.Branch.Id && b.CountLockId != null, Ct));
        return $"{string.Join(',', quants)} | {allocated} | {row.Available} | {await world.MovementCountAsync()} | {locks}";
    }

    private static Task<List<CountTask>> TasksAsync(StockWorld world) =>
        world.InventoryAsync(db => db.CountTasks.AsNoTracking().Where(t => t.BranchId == world.Branch.Id).OrderBy(t => t.CreatedAt).ToListAsync(Ct));

    private static async Task<(string Title, HttpStatusCode Status)> RefusedAsync(Task<HttpResponseMessage> sending)
    {
        using var response = await sending;
        Assert.False(response.IsSuccessStatusCode);
        return (await response.Content.ReadAsStringAsync(Ct), response.StatusCode);
    }

    [Fact]
    public async Task A_mark_and_its_withdrawal_move_and_hold_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await world.ReceiveAsync(product.Id, "AA02", 9);
        var list = await world.ListedAsync((product.Id, 4));
        var before = await StockAsync(world, product.Id);

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);

        Assert.Equal(before, await StockAsync(world, product.Id));
        var line = marked.Lines.Single();
        var miss = Assert.Single(line.Misses);
        Assert.Equal((world.Bin("AA01").Id, "AA01", false, 4m, true), (miss.BinId, miss.BinCode, miss.IsShort, miss.Missing, miss.IsTaskOpen));
        Assert.NotNull(miss.ByName);
        Assert.Equal((4m, 0m, true), (line.Remaining, line.Picked, marked.Header.IsOpen));
        var task = Assert.Single(await TasksAsync(world));
        Assert.Equal((world.Bin("AA01").Id, null, world.AdminId), (task.BinId, task.ClosedAt, task.CreatedBy));

        var withdrawn = await world.Admin.WithdrawnMissAsync(list.Header.Id, miss.Id);

        Assert.Equal(before, await StockAsync(world, product.Id));
        Assert.Empty(withdrawn.Lines.Single().Misses);
        task = Assert.Single(await TasksAsync(world));
        Assert.Equal((CountTaskCloseKind.Withdrawn, world.AdminId, null), (task.CloseKind, task.ClosedBy, task.CountId));
    }

    [Fact]
    public async Task The_server_writes_the_quantities_and_a_partly_picked_line_is_short()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var list = await world.ListedAsync((product.Id, 7));
        var line = list.Lines.Single();
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("AA01").Id, 2));
        var undone = await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("AA01").Id, 1));
        await world.ReverseByApiAsync(undone.Operation.MovementId);

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, line, world.Bin("AA01").Id);

        Assert.Equal((true, 5m), (marked.Lines.Single().Misses.Single().IsShort, marked.Lines.Single().Misses.Single().Missing));
        var miss = await world.InventoryAsync(db => db.ShelfMisses.AsNoTracking().SingleAsync(m => m.LineId == line.Id, Ct));
        Assert.Equal((5m, 2m, 8m), (miss.MissingQuantity, miss.PickedQuantity, miss.SystemQuantity));
        Assert.Equal((product.Id, line.ConditionId, line.BatchId, list.Header.Id), (miss.ProductId, miss.ConditionId, miss.BatchId, miss.PickListId));
    }

    [Fact]
    public async Task A_repeated_request_finds_its_own_mark_even_after_it_was_withdrawn()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var list = await world.ListedAsync((product.Id, 4));
        var key = Key;

        var first = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id, key);
        var again = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id, key);
        var other = await RefusedAsync(world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA02").Id, key));
        await world.Admin.WithdrawnMissAsync(list.Header.Id, first.Lines[0].Misses.Single().Id);
        await world.Admin.WithdrawnMissAsync(list.Header.Id, first.Lines[0].Misses.Single().Id);
        var late = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id, key);

        Assert.Equal(first.Lines[0].Misses.Single().Id, again.Lines[0].Misses.Single().Id);
        Assert.Equal(HttpStatusCode.Conflict, other.Status);
        Assert.Empty(late.Lines[0].Misses);
        Assert.Equal(1, await world.InventoryAsync(db => db.ShelfMisses.CountAsync(m => m.LineId == list.Lines[0].Id, Ct)));
        Assert.Single(await TasksAsync(world));
    }

    [Fact]
    public async Task A_second_mark_of_the_line_answers_with_the_first_and_another_line_joins_its_task()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (bearing, other) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        await world.ReceiveAsync(other.Id, "AA01", 5);
        var list = await world.ListedAsync((bearing.Id, 4));
        var second = await world.ListedAsync((other.Id, 2));
        var first = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("AA01").Id, 1));

        var again = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        var joined = await world.Admin.MarkedMissingAsync(second.Header.Id, second.Lines[0], world.Bin("AA01").Id);

        Assert.Equal(first.Lines[0].Misses.Single(), again.Lines[0].Misses.Single());
        Assert.Single(await TasksAsync(world));

        // The task stands while one live mark is left.
        await world.Admin.WithdrawnMissAsync(list.Header.Id, first.Lines[0].Misses.Single().Id);
        Assert.Null((await TasksAsync(world)).Single().ClosedAt);
        await world.Admin.WithdrawnMissAsync(second.Header.Id, joined.Lines[0].Misses.Single().Id);
        Assert.Equal(CountTaskCloseKind.Withdrawn, (await TasksAsync(world)).Single().CloseKind);
        await world.Admin.MarkedMissingAsync(second.Header.Id, second.Lines[0], world.Bin("AA01").Id);
        Assert.Equal(2, (await TasksAsync(world)).Count);
    }

    /// <summary>
    /// The line's mark is the answer whatever became of the goods since (E-2, K3): they were moved away, or the line has
    /// nothing left.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_second_mark_finds_the_first_though_the_shelf_or_the_line_has_nothing_left(bool moved)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (product, other) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await world.ReceiveAsync(other.Id, "AA02", 5);
        var list = await world.ListedAsync((product.Id, 5), (other.Id, 1));
        var line = list.Lines.Single(l => l.ProductId == product.Id);
        var first = await world.Admin.MarkedMissingAsync(list.Header.Id, line, world.Bin("AA01").Id);
        if (moved)
        {
            await world.PostedAsync(new PostingRequest(MovementKind.Move,
                [new PostingLine(product.Id, 5, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Bin("AA02").Id))]));
        }
        else
        {
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, world.Bin("AA01").Id, 5));
        }

        var again = await world.Admin.MarkedMissingAsync(list.Header.Id, line, world.Bin("AA01").Id);

        Assert.Equal(first.Lines.Single(l => l.Id == line.Id).Misses.Single(), again.Lines.Single(l => l.Id == line.Id).Misses.Single());
        Assert.Equal(1, await world.InventoryAsync(db => db.ShelfMisses.CountAsync(m => m.LineId == line.Id, Ct)));
    }

    /// <summary>
    /// F-19 (T2-10, K6): Gelenler can be counted, so goods can be missing there too. Its task sends the pick elsewhere and
    /// closes with the count's approval, unless the mark came after the count had finished looking.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Goods_not_found_in_Gelenler_ask_for_its_count(bool markedAgainAfterTheFinish)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 5, date: new DateOnly(2026, 1, 5));
        await world.ReceiveAsync(product, "AA01", 9, date: new DateOnly(2026, 2, 5));
        var (list, second) = (await world.ListedAsync((product, 4)), await world.ListedAsync((product, 1)));
        Assert.Equal(BinAreas.IncomingCode, list.Lines[0].SuggestedBinCode);
        Assert.Equal(BinAreas.IncomingCode, second.Lines[0].SuggestedBinCode);

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Incoming());

        var miss = Assert.Single(marked.Lines[0].Misses);
        Assert.Equal((BinAreas.IncomingCode, 4m, true), (miss.BinCode, miss.Missing, miss.IsTaskOpen));
        var waiting = Assert.Single((await world.Admin.CountTasksAsync($"?branchId={world.Branch.Id}")).Items);
        Assert.Equal((BinAreas.IncomingCode, BinKind.Incoming), (waiting.BinCode, waiting.BinKind));
        Assert.Equal(["AA01"], marked.Lines[0].Current.Select(p => p.BinCode));
        Assert.Equal(["AA01"], (await world.Admin.PickListAsync(second.Header.Id)).Lines[0].Current.Select(p => p.BinCode));

        var count = (await world.Admin.StartedAsync(world.Incoming())).Header.Id;
        await world.Admin.CountedAsync(count, CountTestData.Pile(product, 3));
        await world.Admin.SubmittedAsync(count);
        Assert.Null(Assert.Single(await TasksAsync(world)).ClosedAt);
        if (markedAgainAfterTheFinish)
        {
            await world.Admin.MarkedMissingAsync(second.Header.Id, second.Lines[0], world.Incoming());
        }

        await world.Admin.ApprovedAsync(count, new ApproveCountRequest(
            Key, (await world.Admin.ReviewAsync(count)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id));

        var task = Assert.Single(await TasksAsync(world));
        Assert.Equal(markedAgainAfterTheFinish ? (null, null) : ((CountTaskCloseKind?)CountTaskCloseKind.Counted, (Guid?)count), (task.CloseKind, task.CountId));
        Assert.Equal(3m, await world.QuantityAsync(product, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task What_the_shelf_the_line_and_the_list_do_not_allow_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var elsewhere = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var list = await world.ListedAsync((product.Id, 4));
        var (id, line) = (list.Header.Id, list.Lines[0]);

        var otherLocation = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, elsewhere.Bin("BB01").Id));
        var area = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Area(BinKind.Damaged).Id));
        var emptyArea = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Incoming()));
        var unknown = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, Guid.NewGuid()));
        var otherLine = await RefusedAsync(world.Admin.MarkMissingAsync(id, line with { Id = Guid.NewGuid() }, world.Bin("AA01").Id));
        var otherBatch = await RefusedAsync(world.Admin.MarkMissingAsync(id, line with { BatchId = Guid.NewGuid() }, world.Bin("AA01").Id));
        var noKey = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Bin("AA01").Id, " "));
        var empty = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Bin("AA02").Id));
        var otherCondition = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Bin("AA01").Id, conditionId: world.Open));

        Assert.All([otherLocation, area, unknown, otherLine, otherBatch, noKey], r => Assert.Equal(HttpStatusCode.BadRequest, r.Status));
        Assert.All([empty, otherCondition], r => Assert.Equal((HttpStatusCode.Conflict, true), (r.Status, r.Title.Contains("Bu rafta sistemde bu ürün yok.", StringComparison.Ordinal))));

        Assert.Contains("Bulunamadı yalnız bir raf ya da Gelenler için işaretlenir.", area.Title, StringComparison.Ordinal);
        Assert.Equal((HttpStatusCode.Conflict, true), (emptyArea.Status, emptyArea.Title.Contains("Sistemde Gelenler'de bu ürün yok.", StringComparison.Ordinal)));

        await world.Admin.PickedAsync(id, new PickLineRequest(line.Id, world.Bin("AA01").Id, 4));
        var closed = await RefusedAsync(world.Admin.MarkMissingAsync(id, line, world.Bin("AA01").Id));
        Assert.Equal(HttpStatusCode.Conflict, closed.Status);
        Assert.Empty(await TasksAsync(world));
    }

    [Fact]
    public async Task A_picked_line_of_an_open_list_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (bearing, other) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        await world.ReceiveAsync(other.Id, "AA01", 5);
        var list = await world.ListedAsync((bearing.Id, 2), (other.Id, 2));
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("AA01").Id, 2));

        var refused = await RefusedAsync(world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id));

        Assert.Equal((HttpStatusCode.Conflict, true), (refused.Status, refused.Title.Contains("Bu satır toplanmış.", StringComparison.Ordinal)));
    }

    /// <summary>K3, K4: the shelf still has to be counted, whatever becomes of the picking, the list or the order.</summary>
    [Fact]
    public async Task Marks_and_tasks_outlive_the_undone_picking_the_closed_list_and_the_cancelled_order()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 9);
        var list = await world.ListedAsync((product.Id, 4));
        var id = list.Header.Id;
        var picked = await world.Admin.PickedAsync(id, new PickLineRequest(list.Lines[0].Id, world.Bin("AA01").Id, 1));
        var miss = (await world.Admin.MarkedMissingAsync(id, list.Lines[0], world.Bin("AA01").Id)).Lines[0].Misses.Single();

        await world.ReverseByApiAsync(picked.Operation.MovementId);
        using (await world.Admin.ClosePickListAsync(id, "Bulunamadı"))
        {
        }

        var order = list.Header.SourceDocument.Id;
        await world.Admin.ActedAsync(order, "cancel", new CancelOrderRequest(Key, (await world.Admin.ReservationAsync(order)).Header.Version));

        Assert.Equal(miss, (await world.Admin.PickListAsync(id)).Lines[0].Misses.Single());
        Assert.Null((await TasksAsync(world)).Single().ClosedAt);

        // Withdrawing needs only the task to be open.
        Assert.Empty((await world.Admin.WithdrawnMissAsync(id, miss.Id)).Lines[0].Misses);
    }

    [Fact]
    public async Task Only_who_picks_at_the_location_marks_and_withdraws_and_a_colleague_may_withdraw()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var elsewhere = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var list = await world.ListedAsync((product.Id, 4));
        var (id, bin) = (list.Header.Id, world.Bin("AA01").Id);
        using var picker = await world.OperatorAsync(PickingTestData.Picker);
        using var colleague = await world.OperatorAsync(PickingTestData.Picker);
        using var viewer = await world.OperatorAsync([PickListPermissions.View]);
        using var looker = await world.OperatorAsync(PickingTestData.Picker, BranchAccessLevel.View);
        using var stranger = await elsewhere.OperatorAsync(PickingTestData.Picker);

        var miss = (await picker.MarkedMissingAsync(id, list.Lines[0], bin)).Lines[0].Misses.Single();
        foreach (var client in new[] { viewer, looker, stranger })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.MarkMissingAsync(id, list.Lines[0], bin))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.WithdrawMissAsync(id, miss.Id))).Status);
        }

        Assert.Equal(HttpStatusCode.NotFound, (await RefusedAsync(picker.WithdrawMissAsync(id, Guid.NewGuid()))).Status);
        Assert.Empty((await colleague.WithdrawnMissAsync(id, miss.Id)).Lines[0].Misses);
    }
}
