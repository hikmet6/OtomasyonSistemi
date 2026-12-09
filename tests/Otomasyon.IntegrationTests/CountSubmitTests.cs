using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Finishing a count (issue 12): no line needs "Raf boş"; no difference closes it with its results and lifts the lock
/// without a movement; a difference waits for approval, the shelf stays locked and the stock does not change.
/// </summary>
public sealed class CountSubmitTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(CountSession Count, List<CountResult> Results, int Movements, Guid? Lock)> StoredAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var count = await db.CountSessions.AsNoTracking().SingleAsync(c => c.Id == id, Ct);
        var results = await db.CountResults.AsNoTracking().Where(r => r.SessionId == id).ToListAsync(Ct);
        var movements = await db.StockMovements.CountAsync(m => m.DocumentKind == DocumentKind.CountSession && m.DocumentId == id, Ct);
        var held = await db.Bins.AsNoTracking().Where(b => b.Id == count.BinId).Select(b => b.CountLockId).SingleAsync(Ct);
        return (count, results, movements, held);
    }

    [Fact]
    public async Task An_empty_count_needs_the_empty_shelf_confirmed_and_on_an_empty_shelf_closes_at_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);

        using var unconfirmed = await world.Admin.SubmitCountAsync(count.Header.Id);
        var confirmed = await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: true);

        Assert.Equal(("confirmEmpty", CountRules.ConfirmEmptyMessage), await StockOperationTestData.FieldErrorAsync(unconfirmed));
        Assert.Equal(CountStatus.Approved, confirmed.Status);
        var stored = await StoredAsync(count.Header.Id);
        Assert.Equal((false, (Guid?)null, 0), (stored.Count.HadDifference, stored.Lock, stored.Movements));
        Assert.Empty(stored.Results);
    }

    [Fact]
    public async Task A_count_with_no_difference_closes_with_its_results_and_no_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 3, condition: world.Boxed);
        await world.ReceiveAsync(bearing.Id, "AA01", 2, new DateOnly(2026, 1, 5), world.Boxed);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var count = await counter.StartedAsync(world.Bin("AA01").Id);
        await counter.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 4, world.Boxed), CountTestData.Pile(bearing.Id, 1, world.Boxed));

        var result = await counter.SubmittedAsync(count.Header.Id);

        Assert.Equal(CountStatus.Approved, result.Status);
        var stored = await StoredAsync(count.Header.Id);
        Assert.Equal((CountStatus.Approved, false, (Guid?)null, 0), (stored.Count.Status, stored.Count.HadDifference, stored.Lock, stored.Movements));
        Assert.NotNull(stored.Count.ReviewedAt);
        Assert.Null(stored.Count.ReviewedBy);
        var only = Assert.Single(stored.Results);
        Assert.Equal((bearing.Id, world.Boxed, 5m, 5m), (only.ProductId, only.ConditionId, only.SystemQuantity, only.CountedQuantity));
        Assert.True((await world.PostAsync(new(MovementKind.Sale, [StockWorld.Out(bearing.Id, 1, world.Bin("AA01").Id)]))).Succeeded);
    }

    [Fact]
    public async Task A_difference_waits_for_approval_the_shelf_stays_locked_and_the_stock_does_not_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var found = await world.GreaseAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var count = await counter.StartedAsync(world.Bin("AA01").Id);
        await counter.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 4, world.Boxed), CountTestData.Pile(found.Id, 1));

        var first = await counter.SubmittedAsync(count.Header.Id);
        var again = await counter.SubmittedAsync(count.Header.Id);
        using var late = await counter.AddCountLinesAsync(count.Header.Id, CountTestData.Pile(found.Id, 1));
        var seen = await counter.CountAsync(count.Header.Id);

        Assert.Equal((CountStatus.PendingApproval, CountStatus.PendingApproval), (first.Status, again.Status));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.NotCountingMessage), await CountTestData.RefusedAsync(late));
        var stored = await StoredAsync(count.Header.Id);
        Assert.Equal((count.Header.Id, 0), (stored.Lock!.Value, stored.Movements));
        Assert.Null(stored.Count.HadDifference);
        Assert.Empty(stored.Results);
        Assert.Equal((5m, 0m), (await world.QuantityAsync(bearing.Id, "AA01"), await world.QuantityAsync(found.Id, "AA01")));
        Assert.Equal(CountStatus.PendingApproval, seen.Header.Status);
    }

    [Fact]
    public async Task A_stocked_shelf_counted_empty_waits_for_approval_with_all_of_it_short()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 2);
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);

        var result = await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: true);
        var review = await world.Admin.ReviewAsync(count.Header.Id);

        Assert.Equal(CountStatus.PendingApproval, result.Status);
        var row = Assert.Single(review.Rows);
        Assert.Equal((2m, 0m, -2m), (row.System, row.Counted, row.Difference));
    }

    [Fact]
    public async Task A_finish_a_send_back_or_a_cancel_with_an_empty_body_gets_the_counts_own_answers()
    {
        // Review 12, platform N4: an empty JSON body is the default request, answered in Turkish, not the framework 400.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        static StringContent Empty() => new(string.Empty, System.Text.Encoding.UTF8, "application/json");

        using var submit = await world.Admin.PostAsync($"/api/counts/{count.Header.Id}/submit", Empty(), Ct);
        using var sendBack = await world.Admin.PostAsync($"/api/counts/{count.Header.Id}/return", Empty(), Ct);
        using var cancel = await world.Admin.PostAsync($"/api/counts/{count.Header.Id}/cancel", Empty(), Ct);

        Assert.Equal(("confirmEmpty", CountRules.ConfirmEmptyMessage), await StockOperationTestData.FieldErrorAsync(submit));
        Assert.Equal(("note", CountRules.ReturnNoteMessage), await StockOperationTestData.FieldErrorAsync(sendBack));
        Assert.Equal(CountStatus.Cancelled, (await CountTestData.ReadAsync<CountDetail>(cancel)).Header.Status);
    }
}
