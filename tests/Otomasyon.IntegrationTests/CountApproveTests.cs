using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Approving a count's difference (issue 12, ADR 0010): one CountAdjustment movement under the count's document turns the
/// shelf into what was counted, shortages from the oldest batches, surpluses as new batches without a supplier; the count
/// closes, its results are written and the lock goes, all in the posting's transaction. Nothing changes stock before it.
/// </summary>
public sealed class CountApproveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A count of AA01 with these lines, finished and waiting for approval.</summary>
    private static async Task<CountDetail> PendingAsync(StockWorld world, params CountLineInput[] lines)
    {
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        if (lines.Length > 0)
        {
            await world.Admin.CountedAsync(count.Header.Id, lines);
        }

        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: lines.Length == 0)).Status);
        return count;
    }

    private static async Task<ApproveCountRequest> ApprovalAsync(StockWorld world, Guid id, string reason = "Sayım farkı", string? note = null) =>
        new(StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(id)).Stamp,
            (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, reason)).Id, note);

    private async Task<(CountSession Count, List<CountResult> Results, Guid? Lock)> StoredAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var count = await db.CountSessions.AsNoTracking().SingleAsync(c => c.Id == id, Ct);
        var results = await db.CountResults.AsNoTracking().Where(r => r.SessionId == id).ToListAsync(Ct);
        return (count, results, await db.Bins.AsNoTracking().Where(b => b.Id == count.BinId).Select(b => b.CountLockId).SingleAsync(Ct));
    }

    [Fact]
    public async Task The_approval_makes_the_shelf_what_was_counted_and_closes_the_count_with_its_lock()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var other = await world.BearingAsync();
        var missing = await world.GreaseAsync();
        var found = await world.GreaseAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 3, new DateOnly(2026, 1, 5), world.Boxed);
        await world.ReceiveAsync(bearing.Id, "AA01", 2, new DateOnly(2026, 3, 5), world.Boxed);
        await world.ReceiveAsync(other.Id, "AA01", 5, condition: world.Open);
        await world.ReceiveAsync(missing.Id, "AA01", 4);
        var count = await PendingAsync(world,
            CountTestData.Pile(bearing.Id, 2, world.Boxed),
            CountTestData.Pile(other.Id, 5, world.Boxed),
            CountTestData.Pile(found.Id, 1));
        var review = await world.Admin.ReviewAsync(count.Header.Id);
        var request = await ApprovalAsync(world, count.Header.Id, "Diğer", "raf karışmış");

        var approved = await world.Admin.ApprovedAsync(count.Header.Id, request);

        Assert.Equal((false, 3, 2), (approved.AlreadyPosted, approved.ShortageCount, approved.SurplusCount));
        Assert.Equal(
            [(bearing.Id, world.Boxed, 5m, 2m), (other.Id, world.Open, 5m, 0m), (other.Id, world.Boxed, 0m, 5m), (missing.Id, world.Unspecified, 4m, 0m), (found.Id, world.Unspecified, 0m, 1m)],
            review.Rows.Where(r => r.Difference != 0).Select(r => (r.ProductId, r.ConditionId, r.System, r.Counted)).OrderBy(r => r.ProductId == bearing.Id ? 0 : r.ProductId == other.Id ? 1 : r.ProductId == missing.Id ? 2 : 3).ThenBy(r => r.System == 0));
        var quants = (await world.QuantsAsync(bearing.Id)).Where(q => q.Quantity > 0).ToList();
        var left = Assert.Single(quants);
        Assert.Equal((2m, new DateOnly(2026, 3, 5)), (left.Quantity, (await world.BatchAsync(left.BatchId)).ReceiptDate));
        Assert.Equal([(world.Boxed, 5m)], (await world.QuantsAsync(other.Id)).Where(q => q.Quantity > 0).Select(q => (q.ConditionId, q.Quantity)));
        Assert.Equal((0m, 1m), (await world.QuantityAsync(missing.Id, "AA01"), await world.QuantityAsync(found.Id, "AA01")));

        var movement = await world.MovementAsync(approved.MovementId!.Value);
        Assert.Equal((MovementKind.CountAdjustment, DocumentKind.CountSession, count.Header.Id, "Diğer: raf karışmış"),
            (movement.Kind, movement.DocumentKind, movement.DocumentId, movement.Reason));
        var surplus = (await world.QuantsAsync(found.Id)).Single();
        var batch = await world.BatchAsync(surplus.BatchId);
        Assert.Equal(((Guid?)null, DocumentKind.CountSession, count.Header.Id, null as decimal?),
            (batch.SupplierId, batch.SourceDocumentKind, batch.SourceDocumentId, batch.UnitCost));
        Assert.Equal(Otomasyon.Modules.Inventory.Operations.IstanbulDate.Today(TimeProvider.System), batch.ReceiptDate);

        var stored = await StoredAsync(count.Header.Id);
        Assert.Equal((CountStatus.Approved, true, (Guid?)null, "Diğer: raf karışmış"), (stored.Count.Status, stored.Count.HadDifference, stored.Lock, stored.Count.ReasonText));
        Assert.Equal(world.AdminId, stored.Count.ReviewedBy);
        Assert.Equal(5, stored.Results.Count);
        foreach (var id in new[] { bearing.Id, other.Id, missing.Id, found.Id })
        {
            await world.AssertLedgerMatchesBalancesAsync(id);
        }

        // The shelf takes goods again: a purchase and the undocumented correction entry of issue 11.
        Assert.True((await world.PostAsync(new(MovementKind.Receipt, [new PostingLine(bearing.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought())]))).Succeeded);
        Assert.True((await world.PostAsync(new(MovementKind.CountAdjustment,
            [new PostingLine(found.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: new NewBatch())], Reason: "Rafta bulundu"))).Succeeded);
    }

    [Fact]
    public async Task The_same_key_answers_the_first_approval_and_another_key_finds_the_count_approved()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var count = await PendingAsync(world, CountTestData.Pile(bearing.Id, 4, world.Boxed));
        var request = await ApprovalAsync(world, count.Header.Id);

        var first = await world.Admin.ApprovedAsync(count.Header.Id, request);
        var again = await world.Admin.ApprovedAsync(count.Header.Id, request);
        using var other = await world.Admin.ApproveCountAsync(count.Header.Id, request with { IdempotencyKey = StockOperationTestData.NewKey() });

        Assert.Equal((first.MovementId, true, 1, 0), (again.MovementId, again.AlreadyPosted, again.ShortageCount, again.SurplusCount));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.ApprovedElsewhereMessage), await CountTestData.RefusedAsync(other));
        Assert.Equal(4m, await world.QuantityAsync(bearing.Id, "AA01"));
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal(1, await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
            .CountAsync(m => m.DocumentKind == DocumentKind.CountSession && m.DocumentId == count.Header.Id, Ct));
    }

    [Fact]
    public async Task The_reason_must_be_of_the_count_scope_and_carry_the_note_it_asks_for()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var count = await PendingAsync(world, CountTestData.Pile(bearing.Id, 4, world.Boxed));
        var request = await ApprovalAsync(world, count.Header.Id);
        var waste = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var other = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Diğer");

        using var none = await world.Admin.ApproveCountAsync(count.Header.Id, request with { ReasonId = Guid.Empty });
        using var wrongScope = await world.Admin.ApproveCountAsync(count.Header.Id, request with { ReasonId = waste.Id });
        using var noNote = await world.Admin.ApproveCountAsync(count.Header.Id, request with { ReasonId = other.Id });
        using var noKey = await world.Admin.ApproveCountAsync(count.Header.Id, request with { IdempotencyKey = null });

        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(none)).Field);
        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(wrongScope)).Field);
        Assert.Equal(("note", StockReasonRules.NoteRequiredMessage), await StockOperationTestData.FieldErrorAsync(noNote));
        Assert.Equal("idempotencyKey", (await StockOperationTestData.FieldErrorAsync(noKey)).Field);
        Assert.Equal(5m, await world.QuantityAsync(bearing.Id, "AA01"));
    }

    [Fact]
    public async Task A_shelf_changed_since_the_review_is_not_approved_blind_and_the_count_stays_waiting_and_locked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var count = await PendingAsync(world, CountTestData.Pile(bearing.Id, 4, world.Boxed));
        var request = await ApprovalAsync(world, count.Header.Id);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants
                .Where(q => q.ProductId == bearing.Id).ExecuteUpdateAsync(set => set.SetProperty(q => q.Quantity, 6m), Ct);
        }

        using var stale = await world.Admin.ApproveCountAsync(count.Header.Id, request);
        var fresh = await world.Admin.ApprovedAsync(count.Header.Id, await ApprovalAsync(world, count.Header.Id));

        Assert.Equal((HttpStatusCode.Conflict, CountRules.StampMessage), await CountTestData.RefusedAsync(stale));
        Assert.Equal(1, fresh.ShortageCount);
        Assert.Equal(4m, await world.QuantityAsync(bearing.Id, "AA01"));
    }

    [Fact]
    public async Task Only_an_approver_sees_the_review_and_approves_and_only_a_finished_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var count = await PendingAsync(world, CountTestData.Pile(bearing.Id, 4, world.Boxed));
        var request = await ApprovalAsync(world, count.Header.Id);
        var counter = await world.OperatorAsync(CountTestData.Counter);
        var counting = await world.Admin.StartedAsync(world.Bin("AA02").Id);

        using var review = await counter.GetAsync($"/api/counts/{count.Header.Id}/review", Ct);
        using var approve = await counter.ApproveCountAsync(count.Header.Id, request);
        using var early = await world.Admin.GetAsync($"/api/counts/{counting.Header.Id}/review", Ct);
        using var earlyApprove = await world.Admin.ApproveCountAsync(counting.Header.Id, request with { IdempotencyKey = StockOperationTestData.NewKey() });

        Assert.Equal(HttpStatusCode.Forbidden, review.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, approve.StatusCode);
        Assert.Equal(("count", CountRules.NotFinishedMessage), await StockOperationTestData.FieldErrorAsync(early));
        Assert.Equal(("count", CountRules.NotFinishedMessage), await StockOperationTestData.FieldErrorAsync(earlyApprove));
        Assert.Equal(5m, await world.QuantityAsync(bearing.Id, "AA01"));
    }

    [Fact]
    public async Task A_passive_cards_surplus_is_approved()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 2, world.Boxed));
        using (var made = await world.Admin.PutAsJsonAsync($"/api/products/{bearing.Id}", new SaveProductRequest(
            bearing.CategoryId, null, bearing.BrandId, bearing.Designation, bearing.Name, bearing.UnitId, IsActive: false, RowVersion: bearing.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, made.StatusCode);
        }

        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);
        var approved = await world.Admin.ApprovedAsync(count.Header.Id, await ApprovalAsync(world, count.Header.Id));

        Assert.Equal(1, approved.SurplusCount);
        Assert.Equal(2m, await world.QuantityAsync(bearing.Id, "AA01"));
    }

    [Fact]
    public async Task A_surplus_counted_in_a_condition_that_takes_no_goods_any_more_asks_for_a_recount_and_writes_nothing()
    {
        // Review 12, M-3: the condition was made passive, or the card's category stopped tracking conditions, after counting.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var condition = await world.Admin.PostAsync<StorageConditionInfo>(
            "/api/stock/conditions", new SaveStorageConditionRequest(CatalogTestData.NewName("Durum"), 7));
        var passiveCount = await PendingAsync(world, CountTestData.Pile(bearing.Id, 2, condition.Id));
        using (var off = await world.Admin.PutAsJsonAsync(
            $"/api/stock/conditions/{condition.Id}", new SaveStorageConditionRequest(condition.Name, condition.Priority, IsActive: false), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        var other = await StockWorld.CreateAsync(factory, true, "AA01");
        var card = await other.BearingAsync();
        var untrackedCount = await PendingAsync(other, CountTestData.Pile(card.Id, 1, other.Boxed));
        using (var off = await other.Admin.PutAsJsonAsync($"/api/categories/{other.Bearings.Id}", new SaveCategoryRequest(
            other.Bearings.Name, other.Bearings.CodePrefix, TracksStorageCondition: false, AllowsLotNumber: true), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, off.StatusCode);
        }

        using var passive = await world.Admin.ApproveCountAsync(passiveCount.Header.Id, await ApprovalAsync(world, passiveCount.Header.Id));
        using var untracked = await other.Admin.ApproveCountAsync(untrackedCount.Header.Id, await ApprovalAsync(other, untrackedCount.Header.Id));

        Assert.Equal((HttpStatusCode.Conflict, CountRules.ConditionGoneMessage(bearing.InternalCode)), await CountTestData.RefusedAsync(passive));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.ConditionGoneMessage(card.InternalCode)), await CountTestData.RefusedAsync(untracked));
        Assert.Equal(CountStatus.PendingApproval, (await StoredAsync(passiveCount.Header.Id)).Count.Status);
        Assert.Equal(CountStatus.PendingApproval, (await StoredAsync(untrackedCount.Header.Id)).Count.Status);
        Assert.Equal((0m, 0m), (await world.QuantityAsync(bearing.Id, "AA01"), await other.QuantityAsync(card.Id, "AA01")));
    }
}

/// <summary>
/// The approval when the shelf moves under it (issue 12): goods taken from the shelf between the plan and the lock make the
/// engine refuse; goods put on it make the closing step see a shelf that is not what was counted. Either way nothing is
/// written and the count stays waiting and locked.
/// </summary>
public sealed class CountApproveRaceTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task ChangeShelfAsync(PostingProbeApiFactory factory, Guid productId, decimal quantity, CancellationToken ct)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants
            .Where(q => q.ProductId == productId).ExecuteUpdateAsync(set => set.SetProperty(q => q.Quantity, quantity), ct);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public Task A_shelf_that_moves_during_the_approval_leaves_the_count_waiting_and_locked(int meanwhile) =>
        ShelfMovesDuringTheApprovalAsync(factory, meanwhile);

    /// <summary>The race above, run by this class with entries let in and by <see cref="CountApproveLockedRaceTests"/> as it ships.</summary>
    internal static async Task ShelfMovesDuringTheApprovalAsync(PostingProbeApiFactory factory, int meanwhile)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 3, world.Boxed));
        await world.Admin.SubmittedAsync(count.Header.Id);
        var review = await world.Admin.ReviewAsync(count.Header.Id);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");

        factory.Probe.Next(ct => ChangeShelfAsync(factory, bearing.Id, meanwhile, ct));
        using var response = await world.Admin.ApproveCountAsync(count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), review.Stamp, reason.Id));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(meanwhile, await world.QuantityAsync(bearing.Id, "AA01"));
        var after = await world.Admin.CountAsync(count.Header.Id);
        Assert.Equal(CountStatus.PendingApproval, after.Header.Status);
        Assert.True((await InventoryTestData.ListAsync(world.Admin, world.Branch.Id)).Single(b => b.Code == "AA01").CountLocked);
    }

    [Fact]
    public async Task An_approval_that_loses_to_a_send_back_or_a_cancel_says_which_and_writes_nothing()
    {
        // Review 12, M-4: the loser is told what happened to the count, not "Sayım kapandı.".
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        await world.ReceiveAsync(bearing.Id, "AA02", 5);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");

        async Task<HttpResponseMessage> ApproveMeanwhileAsync(string shelf, Func<Guid, Task<HttpResponseMessage>> meanwhile)
        {
            var count = await world.Admin.StartedAsync(world.Bin(shelf).Id);
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 3, world.Boxed));
            await world.Admin.SubmittedAsync(count.Header.Id);
            var review = await world.Admin.ReviewAsync(count.Header.Id);
            factory.Probe.Next(async _ =>
            {
                using var response = await meanwhile(count.Header.Id);
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            });
            return await world.Admin.ApproveCountAsync(count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), review.Stamp, reason.Id));
        }

        using var returned = await ApproveMeanwhileAsync("AA01", id => world.Admin.ReturnCountAsync(id, "tekrar say"));
        using var cancelled = await ApproveMeanwhileAsync("AA02", id => world.Admin.CancelCountAsync(id, "vazgeçildi"));

        Assert.Equal((HttpStatusCode.Conflict, CountRules.ReturnedMessage), await CountTestData.RefusedAsync(returned));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.CancelledMessage), await CountTestData.RefusedAsync(cancelled));
        Assert.Equal((5m, 5m), (await world.QuantityAsync(bearing.Id, "AA01"), await world.QuantityAsync(bearing.Id, "AA02")));
    }

    [Fact]
    public async Task An_approval_that_finds_nothing_different_any_more_answers_its_own_key_again()
    {
        // Review 12, M-2: with entries let in, goods may make the count right before the approval; that approval writes no
        // movement, and its key is still answered with the first result, while another key finds the count approved.
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(bearing.Id, "AA01", 5, condition: world.Boxed);
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(bearing.Id, 6, world.Boxed));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);
        await world.ReceiveAsync(bearing.Id, "AA01", 1, condition: world.Boxed);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        var approval = new ApproveCountRequest(StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(count.Header.Id)).Stamp, reason.Id);

        var first = await world.Admin.ApprovedAsync(count.Header.Id, approval);
        var again = await world.Admin.ApprovedAsync(count.Header.Id, approval);
        using var another = await world.Admin.ApproveCountAsync(count.Header.Id, approval with { IdempotencyKey = StockOperationTestData.NewKey() });

        Assert.Equal(new ApproveCountResult(null, false, 0, 0), first);
        Assert.Equal(new ApproveCountResult(null, true, 0, 0), again);
        Assert.Equal((HttpStatusCode.Conflict, CountRules.ApprovedElsewhereMessage), await CountTestData.RefusedAsync(another));
        Assert.Equal(6m, await world.QuantityAsync(bearing.Id, "AA01"));
    }
}

/// <summary>
/// The approval race with the count lock as it ships, entries locked too (review 12, domain nit): the approval's own
/// movement passes the lock its own count holds, and the shelf moving under it is still caught the same way.
/// </summary>
public sealed class CountApproveLockedRaceTests(LockedPostingProbeApiFactory factory) : IClassFixture<LockedPostingProbeApiFactory>
{
    [Theory]
    [InlineData(1)]
    [InlineData(9)]
    public Task A_shelf_that_moves_during_the_approval_leaves_the_count_waiting_and_locked(int meanwhile) =>
        CountApproveRaceTests.ShelfMovesDuringTheApprovalAsync(factory, meanwhile);
}
