using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Sending a count back ("Yeniden say") and cancelling it (issue 12): sent back, the lines stay, the shelf stays locked and
/// the counter reads the note; cancelled, the lock goes and the stock is as it was. Who may cancel depends on the state.
/// </summary>
public sealed class CountReturnCancelTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_count_sent_back_keeps_its_lines_and_lock_and_the_counter_fixes_and_finishes_it_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var count = await counter.StartedAsync(world.Bin("AA01").Id);
        var line = CountTestData.Pile(bearing.Id, 4, world.Boxed);
        await counter.CountedAsync(count.Header.Id, line);
        await counter.SubmittedAsync(count.Header.Id);

        using var noNote = await world.Admin.ReturnCountAsync(count.Header.Id, " ");
        using var returned = await world.Admin.ReturnCountAsync(count.Header.Id, "6204'ü tekrar sayın");
        using var twice = await world.Admin.ReturnCountAsync(count.Header.Id, "6204'ü tekrar sayın");
        using var otherNote = await world.Admin.ReturnCountAsync(count.Header.Id, "başka");
        var seen = await counter.CountAsync(count.Header.Id);
        var lockedWhileBack = (await InventoryTestData.ListAsync(world.Admin, world.Branch.Id)).Single(b => b.Code == "AA01").CountLocked;
        using var fixedLine = await counter.PutAsJsonAsync(
            $"/api/counts/{count.Header.Id}/lines/{line.LineId}", new ChangeCountLineRequest(5, null, world.Boxed), Ct);
        var again = await counter.SubmittedAsync(count.Header.Id);

        Assert.Equal(("note", CountRules.ReturnNoteMessage), await StockOperationTestData.FieldErrorAsync(noNote));
        Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
        Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
        Assert.Equal(("count", CountRules.NotPendingMessage), await StockOperationTestData.FieldErrorAsync(otherNote));
        Assert.Equal((CountStatus.Counting, "6204'ü tekrar sayın", 1), (seen.Header.Status, seen.ReturnNote, seen.Lines.Count));
        Assert.True(lockedWhileBack);
        Assert.Equal(HttpStatusCode.OK, fixedLine.StatusCode);
        Assert.Equal(CountStatus.Approved, again.Status);
    }

    [Fact]
    public async Task A_cancelled_count_lifts_the_lock_changes_no_stock_and_keeps_its_lines()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var count = await counter.StartedAsync(world.Bin("AA01").Id);
        await counter.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 1, world.Boxed));

        using var cancelled = await counter.CancelCountAsync(count.Header.Id, "yanlış raf");
        using var twice = await counter.CancelCountAsync(count.Header.Id);
        var detail = await CountTestData.ReadAsync<CountDetail>(cancelled);

        Assert.Equal(HttpStatusCode.OK, twice.StatusCode);
        Assert.Equal((CountStatus.Cancelled, 1), (detail.Header.Status, detail.Lines.Count));
        Assert.False((await InventoryTestData.ListAsync(world.Admin, world.Branch.Id)).Single(b => b.Code == "AA01").CountLocked);
        Assert.Equal(5m, await world.QuantityAsync(bearing.Id, "AA01"));
        Assert.True((await world.PostAsync(new(MovementKind.Sale, [StockWorld.Out(bearing.Id, 1, world.Bin("AA01").Id)]))).Succeeded);
        Assert.Equal(HttpStatusCode.Created, (await world.Admin.StartCountAsync(world.Bin("AA01").Id)).StatusCode);
    }

    [Fact]
    public async Task A_waiting_count_is_cancelled_only_by_an_approver_and_a_closed_one_not_at_all()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var looker = await world.OperatorAsync([InventoryPermissions.CountsView]);
        var count = await counter.StartedAsync(world.Bin("AA01").Id);
        await counter.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 4, world.Boxed));
        await counter.SubmittedAsync(count.Header.Id);
        var closed = await counter.StartedAsync(world.Bin("AA02").Id);
        await counter.SubmittedAsync(closed.Header.Id, confirmEmpty: true);

        using var byCounter = await counter.CancelCountAsync(count.Header.Id);
        using var byLooker = await looker.CancelCountAsync(count.Header.Id);
        using var byApprover = await world.Admin.CancelCountAsync(count.Header.Id);
        using var closedOne = await world.Admin.CancelCountAsync(closed.Header.Id);
        using var returnClosed = await world.Admin.ReturnCountAsync(count.Header.Id, "geç");

        Assert.Equal((HttpStatusCode.Forbidden, CountRules.CancelPendingMessage), await CountTestData.RefusedAsync(byCounter));
        Assert.Equal(HttpStatusCode.Forbidden, byLooker.StatusCode);
        Assert.Equal(CountStatus.Cancelled, (await CountTestData.ReadAsync<CountDetail>(byApprover)).Header.Status);
        Assert.Equal((HttpStatusCode.Conflict, CountRules.ApprovedMessage), await CountTestData.RefusedAsync(closedOne));
        Assert.Equal(("count", CountRules.NotPendingMessage), await StockOperationTestData.FieldErrorAsync(returnClosed));
        Assert.Equal(5m, await world.QuantityAsync(bearing.Id, "AA01"));
    }

    [Fact]
    public async Task A_cancelled_count_is_exported_with_the_word_of_the_screen()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var cancelled = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        using (var response = await world.Admin.CancelCountAsync(cancelled.Header.Id))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var open = await world.Admin.StartedAsync(world.Bin("AA02").Id);

        var all = await StatesAsync("all");

        Assert.Equal([(cancelled.Header.Code, "İptal"), (open.Header.Code, "Sayılıyor")], all.Order());
        Assert.Equal([(cancelled.Header.Code, "İptal")], await StatesAsync("cancelled"));

        async Task<List<(string? Code, string? State)>> StatesAsync(string state)
        {
            var rows = ExcelTestData.ReadSheet(await world.Admin.GetByteArrayAsync($"/api/excel/exports/sayimlar?branchId={world.Branch.Id}&state={state}", Ct));
            var (code, status) = (Array.IndexOf(rows[0], "Sayım no"), Array.IndexOf(rows[0], "Durum"));
            return [.. rows.Skip(1).Select(r => (r[code], r[status]))];
        }
    }
}
