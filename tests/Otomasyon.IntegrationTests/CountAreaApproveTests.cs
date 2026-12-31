using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A finished count of an area (T2-10, K2): the difference is kept with the finish and the area opens; the approval writes that
/// difference onto the stock of the day, once, and refuses when it cannot be the counter's difference any more. The other
/// side, a shelf that stays locked until its approval (ADR 0010), is in <see cref="CountApproveTests"/>.
/// </summary>
public sealed class CountAreaApproveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private const string GoneMessage = "Sayımdan sonra buradan mal çıkmış; 'Yeniden say' ile geri gönderin.";

    private const string CorrectedMessage = "Sayımdan sonra bu maldan bir kayıt düzeltilmiş; fark iki kez yazılmasın diye 'Yeniden say' ile geri gönderin.";

    private const string StampMessage = "Sayım siz bakarken değişti; ekranı yenileyin.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static Task<Guid?> LockAsync(StockWorld world, string bin = BinAreas.IncomingCode)
    {
        var id = world.Bin(bin).Id;
        return world.InventoryAsync(db => db.Bins.AsNoTracking().Where(b => b.Id == id).Select(b => b.CountLockId).SingleAsync(Ct));
    }

    private static Task<List<CountResult>> ResultsAsync(StockWorld world, Guid id) =>
        world.InventoryAsync(db => db.CountResults.AsNoTracking().Where(r => r.SessionId == id).ToListAsync(Ct));

    private static Task<int> MovementsAsync(StockWorld world, Guid id) =>
        world.InventoryAsync(db => db.StockMovements.CountAsync(m => m.DocumentKind == DocumentKind.CountSession && m.DocumentId == id, Ct));

    private static Task<decimal> IncomingAsync(StockWorld world, Guid product) => world.QuantityAsync(product, BinAreas.IncomingCode);

    private static async Task<CountDifferenceList> DifferencesAsync(StockWorld world) =>
        (await world.Admin.GetFromJsonAsync<CountDifferenceList>($"/api/counts/differences?branchId={world.Branch.Id}", Ct))!;

    /// <summary>A world with this much of a product in Gelenler.</summary>
    private async Task<(StockWorld World, Guid Product)> WorldAsync(decimal quantity)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, quantity);
        return (world, product);
    }

    /// <summary>A count of Gelenler that found this much of the product, finished and waiting for approval.</summary>
    private static async Task<Guid> FinishedAsync(StockWorld world, Guid product, decimal counted)
    {
        var count = await world.Admin.StartedAsync(world.Incoming());
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, counted));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);
        return count.Header.Id;
    }

    /// <summary>The approval of the count as an approver sees it now.</summary>
    private static async Task<ApproveCountRequest> ApprovalAsync(StockWorld world, Guid id) => new(
        Key, (await world.Admin.ReviewAsync(id)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id);

    private static async Task ReturnedAsync(StockWorld world, Guid id, string note = "tekrar bak")
    {
        using var response = await world.Admin.ReturnCountAsync(id, note);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    private static async Task<(HttpStatusCode, string?)> ApprovalRefusedAsync(StockWorld world, Guid id, ApproveCountRequest? approval = null)
    {
        using var response = await world.Admin.ApproveCountAsync(id, approval ?? await ApprovalAsync(world, id));
        return await CountTestData.RefusedAsync(response);
    }

    private static PostingRequest Sale(StockWorld world, Guid product, decimal quantity) =>
        new(MovementKind.Sale, [StockWorld.Out(product, quantity, world.Incoming())]);

    /// <summary>F-9: the area opens when the count is finished; what moves until the approval is not the count's.</summary>
    [Fact]
    public async Task What_moves_between_the_finish_and_the_approval_stays_and_only_the_counted_difference_is_written()
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 8);

        Assert.Null(await LockAsync(world));
        var result = Assert.Single(await ResultsAsync(world, id));
        Assert.Equal((10m, 8m), (result.SystemQuantity, result.CountedQuantity));
        Assert.Empty((await DifferencesAsync(world)).Items);

        await world.ReceiveIntoIncomingAsync(product, 5);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(product, world.Unspecified, 3)));
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 3);
        var review = await world.Admin.ReviewAsync(id);
        var approved = await world.Admin.ApprovedAsync(id, await ApprovalAsync(world, id));

        var row = Assert.Single(review.Rows);
        Assert.Equal((10m, 8m, -2m), (row.System, row.Counted, row.Difference));
        Assert.Empty(review.EntriesSinceStart);
        Assert.Equal((false, 1, 0), (approved.AlreadyPosted, approved.ShortageCount, approved.SurplusCount));
        Assert.Equal((10m, 3m), (await IncomingAsync(world, product), await world.QuantityAsync(product, "AA01")));
        result = Assert.Single(await ResultsAsync(world, id));
        Assert.Equal((10m, 8m), (result.SystemQuantity, result.CountedQuantity));
        var reported = Assert.Single((await DifferencesAsync(world)).Items);
        Assert.Equal((10m, 8m), (reported.System, reported.Counted));
        Assert.Equal(CountStatus.Approved, (await world.Admin.CountAsync(id)).Header.Status);
        Assert.Null(await LockAsync(world));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    [Fact]
    public async Task A_surplus_is_added_to_what_is_there_now()
    {
        var (world, product) = await WorldAsync(5);
        var found = (await world.GreaseAsync()).Id;
        var count = await world.Admin.StartedAsync(world.Incoming());
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 6), CountTestData.Pile(found, 2));
        await world.Admin.SubmittedAsync(count.Header.Id);
        await world.PostedAsync(Sale(world, product, 5));

        var approved = await world.Admin.ApprovedAsync(count.Header.Id, await ApprovalAsync(world, count.Header.Id));

        Assert.Equal(2, approved.SurplusCount);
        Assert.Equal((1m, 2m), (await IncomingAsync(world, product), await IncomingAsync(world, found)));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    [Fact]
    public async Task A_count_without_a_difference_closes_at_once_and_opens_the_area()
    {
        var (world, product) = await WorldAsync(4);
        var count = await world.Admin.StartedAsync(world.Incoming());
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 4));

        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);

        Assert.Null(await LockAsync(world));
        Assert.Equal(0, await MovementsAsync(world, count.Header.Id));
        Assert.Single(await ResultsAsync(world, count.Header.Id));
    }

    [Fact]
    public async Task A_shelf_still_stays_locked_until_its_approval_and_keeps_no_result_before_it()
    {
        // The other half of K2: nothing changes for a shelf (ADR 0010).
        var (world, product) = await WorldAsync(1);
        await world.ReceiveAsync(product, "AA01", 10);
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 8));
        await world.Admin.SubmittedAsync(count.Header.Id);

        Assert.Equal(count.Header.Id, await LockAsync(world, "AA01"));
        Assert.Empty(await ResultsAsync(world, count.Header.Id));
        await ReturnedAsync(world, count.Header.Id);
        Assert.Equal(count.Header.Id, await LockAsync(world, "AA01"));
    }

    [Fact]
    public async Task An_area_with_a_count_waiting_for_approval_takes_no_second_count()
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 9);

        using var second = await world.Admin.StartCountAsync(world.Incoming());

        // Gelenler is open, not being counted: the counter is told what the count waits for (review S-I-3).
        var code = (await world.Admin.CountAsync(id)).Header.Code;
        Assert.Equal((HttpStatusCode.Conflict, $"Gelenler için {code} onay bekliyor; önce onaylanmalı ya da iptal edilmeli."), await CountTestData.RefusedAsync(second));
        Assert.Null(await LockAsync(world));
        Assert.Equal(1, (await world.Admin.CountsAsync($"?state=pending&branchId={world.Branch.Id}")).Total);
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.CountAsync(id)).Header.Status);
    }

    /// <summary>A shelf is locked until its approval, so the refusal goes on naming the count that holds it.</summary>
    [Fact]
    public async Task A_shelf_with_a_count_waiting_for_approval_is_still_in_that_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 1));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);

        using var second = await world.Admin.StartCountAsync(world.Bin("AA01").Id);

        Assert.Equal((HttpStatusCode.Conflict, $"Bu raf {count.Header.Code} sayımında."), await CountTestData.RefusedAsync(second));
    }

    /// <summary>F-10: less is left than the difference takes; the count stays and goes back to the counter.</summary>
    [Fact]
    public async Task When_the_goods_counted_short_have_left_since_the_approval_is_refused_and_the_count_goes_back()
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 4);
        await world.PostedAsync(Sale(world, product, 7));

        var refused = await ApprovalRefusedAsync(world, id);

        Assert.Equal((HttpStatusCode.Conflict, GoneMessage), refused);
        Assert.Equal((CountStatus.PendingApproval, 3m, 0), ((await world.Admin.CountAsync(id)).Header.Status, await IncomingAsync(world, product), await MovementsAsync(world, id)));
        Assert.Null(await LockAsync(world));

        await ReturnedAsync(world, id);
        Assert.Equal(id, await LockAsync(world));
        Assert.Empty(await ResultsAsync(world, id));
        Assert.Equal("Gelenler sayımda; sayım bitene kadar Gelenler'den mal çıkamaz.", (await world.PostAsync(Sale(world, product, 1))).Failure!.Message);
        Assert.Empty((await world.Admin.CountAsync(id)).Lines);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 2));
        await world.Admin.SubmittedAsync(id);
        await world.Admin.ApprovedAsync(id, await ApprovalAsync(world, id));
        Assert.Equal(2m, await IncomingAsync(world, product));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>F-11: the answer of an approval was lost; the same one again writes nothing and answers the same.</summary>
    [Fact]
    public async Task An_approval_sent_again_writes_nothing_more()
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 8);
        var approval = await ApprovalAsync(world, id);

        var first = await world.Admin.ApprovedAsync(id, approval);
        var again = await world.Admin.ApprovedAsync(id, approval);
        var other = await ApprovalRefusedAsync(world, id, approval with { IdempotencyKey = Key });

        Assert.Equal((first.MovementId, true, 1), (again.MovementId, again.AlreadyPosted, again.ShortageCount));
        Assert.Equal((HttpStatusCode.Conflict, CountRules.ApprovedElsewhereMessage), other);
        Assert.Equal((8m, 1), (await IncomingAsync(world, product), await MovementsAsync(world, id)));
    }

    /// <summary>F-12: the count was sent back and finished again while the approver looked; also when it found the same again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_approval_of_an_earlier_finish_is_refused(bool sameResult)
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 7);
        var approval = await ApprovalAsync(world, id);
        await ReturnedAsync(world, id);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, sameResult ? 7 : 9));
        await world.Admin.SubmittedAsync(id);

        Assert.Equal((HttpStatusCode.Conflict, StampMessage), await ApprovalRefusedAsync(world, id, approval));
        Assert.Equal(10m, await IncomingAsync(world, product));
        await world.Admin.ApprovedAsync(id, await ApprovalAsync(world, id));
        Assert.Equal(sameResult ? 7m : 9m, await IncomingAsync(world, product));
    }

    [Fact]
    public async Task A_return_locks_the_area_again_and_a_repeated_tap_is_answered_the_same()
    {
        var (world, product) = await WorldAsync(10);
        var id = await FinishedAsync(world, product, 7);

        await ReturnedAsync(world, id, "eksik görünüyor");
        await ReturnedAsync(world, id, "eksik görünüyor");
        using var another = await world.Admin.ReturnCountAsync(id, "başka bir not");

        Assert.Equal(HttpStatusCode.BadRequest, another.StatusCode);
        Assert.Equal(id, await LockAsync(world));
        Assert.Equal(CountStatus.Counting, (await world.Admin.CountAsync(id)).Header.Status);
    }

    /// <summary>
    /// Goods were sold while the count waited: the old lines would put them back into the stock. An area sent back is counted
    /// from the start under the same number (review S-I-1); a shelf stayed locked and keeps its lines.
    /// </summary>
    [Fact]
    public async Task An_area_sent_back_is_counted_from_the_start_and_a_shelf_goes_on()
    {
        var (world, product) = await WorldAsync(10);
        await world.ReceiveAsync(product, "AA01", 10);
        var id = await FinishedAsync(world, product, 9);
        var shelf = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(shelf.Header.Id, CountTestData.Pile(product, 9));
        await world.Admin.SubmittedAsync(shelf.Header.Id);
        await world.PostedAsync(Sale(world, product, 6));

        await ReturnedAsync(world, id, "Gelenler bu arada açıktı");
        await ReturnedAsync(world, shelf.Header.Id);

        var again = await world.Admin.CountAsync(id);
        Assert.Empty(again.Lines);
        Assert.Equal("Gelenler bu arada açıktı", again.ReturnNote);
        Assert.Equal(9m, Assert.Single((await world.Admin.CountAsync(shelf.Header.Id)).Lines).Quantity);

        // Nothing is kept: a finish without a line asks whether the area is empty.
        using var empty = await world.Admin.SubmitCountAsync(id);
        Assert.Equal(HttpStatusCode.BadRequest, empty.StatusCode);
        Assert.Equal(CountRules.ConfirmEmptyAreaMessage, (await StockOperationTestData.ProblemAsync(empty)).GetProperty("errors").GetProperty("confirmEmpty")[0].GetString());
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 4));
        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(id)).Status);
        Assert.Equal(4m, await IncomingAsync(world, product));
    }

    /// <summary>A cancelled count leaves no result behind, and a forgotten one opens the area (F-21).</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_cancel_opens_the_area_and_leaves_no_result(bool finished)
    {
        var (world, product) = await WorldAsync(10);
        var id = finished ? await FinishedAsync(world, product, 7) : (await world.Admin.StartedAsync(world.Incoming())).Header.Id;

        using var cancelled = await world.Admin.CancelCountAsync(id, "unutuldu");

        Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        Assert.Null(await LockAsync(world));
        Assert.Empty(await ResultsAsync(world, id));
        await world.PostedAsync(Sale(world, product, 1));
        await world.Admin.StartedAsync(world.Incoming());
    }

    /// <summary>
    /// Goods entered by mistake are not there and are counted short. When the entry itself is undone after the finish the book
    /// is right already; the difference on top of it would take them twice.
    /// </summary>
    [Fact]
    public async Task A_difference_whose_mistake_was_undone_since_is_not_written_a_second_time()
    {
        var (world, product) = await WorldAsync(8);
        var wrong = await world.ReceiveIntoIncomingAsync(product, 2);
        var id = await FinishedAsync(world, product, 8);
        Assert.True((await world.ReverseAsync(wrong.MovementId, "yanlış giriş")).Succeeded);

        Assert.Equal((HttpStatusCode.Conflict, CorrectedMessage), await ApprovalRefusedAsync(world, id));

        Assert.Equal((8m, CountStatus.PendingApproval), (await IncomingAsync(world, product), (await world.Admin.CountAsync(id)).Header.Status));
        await ReturnedAsync(world, id);
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 8));
        Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(id)).Status);
        Assert.Equal(8m, await IncomingAsync(world, product));
    }

    [Fact]
    public async Task A_shelf_correction_or_a_condition_change_since_the_finish_sends_the_count_back()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        foreach (var condition in new[] { false, true })
        {
            var product = (await world.BearingAsync()).Id;
            await world.ReceiveIntoIncomingAsync(product, 10, world.Boxed);
            var count = await world.Admin.StartedAsync(world.Incoming());
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 5, world.Boxed), CountTestData.Pile(product, 5, world.Open));
            await world.Admin.SubmittedAsync(count.Header.Id);
            var named = new StockSource(BinId: world.Incoming(), ConditionId: world.Boxed);
            await world.PostedAsync(condition
                ? new PostingRequest(MovementKind.ConditionChange, [new PostingLine(product, 5, From: named, To: new StockTarget(world.Incoming(), world.Open))])
                : new PostingRequest(MovementKind.Correction, [new PostingLine(product, 5, From: named, To: new StockTarget(world.Bin("AA01").Id))], Reason: "Yanlış raf"));

            Assert.Equal((HttpStatusCode.Conflict, CorrectedMessage), await ApprovalRefusedAsync(world, count.Header.Id));
            using var cancelled = await world.Admin.CancelCountAsync(count.Header.Id);
            Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
        }
    }

    [Fact]
    public async Task An_undo_of_what_came_after_the_finish_or_of_other_goods_does_not_stop_the_approval()
    {
        var (world, product) = await WorldAsync(10);
        var other = (await world.GreaseAsync()).Id;
        var before = await world.ReceiveIntoIncomingAsync(other, 3);
        var count = await world.Admin.StartedAsync(world.Incoming());
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 8), CountTestData.Pile(other, 3));
        await world.Admin.SubmittedAsync(count.Header.Id);
        var after = await world.ReceiveIntoIncomingAsync(product, 4);
        Assert.True((await world.ReverseAsync(after.MovementId, "yanlış giriş")).Succeeded);
        Assert.True((await world.ReverseAsync(before.MovementId, "yanlış giriş")).Succeeded);

        await world.Admin.ApprovedAsync(count.Header.Id, await ApprovalAsync(world, count.Header.Id));

        Assert.Equal((8m, 0m), (await IncomingAsync(world, product), await IncomingAsync(world, other)));
    }

    /// <summary>K2: a task the count answered closes with its approval; one opened after the finish asks for another count.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Only_a_task_opened_before_the_finish_closes_with_the_approval(bool before)
    {
        var (world, product) = await WorldAsync(10);
        var task = new CountTask { Id = Guid.CreateVersion7(), BranchId = world.Branch.Id, BinId = world.Incoming() };
        Task OpenTaskAsync() => world.InventoryAsync(async db =>
        {
            task.CompanyId = await db.Bins.Where(b => b.Id == task.BinId).Select(b => b.CompanyId).SingleAsync(Ct);
            task.CreatedAt = TimeProvider.System.GetUtcNow();
            db.CountTasks.Add(task);
            return await db.SaveChangesAsync(Ct);
        });
        if (before)
        {
            await OpenTaskAsync();
        }

        var id = await FinishedAsync(world, product, 9);
        if (!before)
        {
            await OpenTaskAsync();
        }

        await world.Admin.ApprovedAsync(id, await ApprovalAsync(world, id));

        var now = await world.InventoryAsync(db => db.CountTasks.AsNoTracking().SingleAsync(t => t.Id == task.Id, Ct));
        Assert.Equal(before ? (CountTaskCloseKind.Counted, id) : ((CountTaskCloseKind?)null, (Guid?)null), (now.CloseKind, now.CountId));
    }

    // Races: 20 rounds each, from the barrier. The stock tells whether a difference was written twice, or one that was not the counter's.

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_approvals_at_once_write_one_movement(bool sameKey)
    {
        var (world, product) = await WorldAsync(500);
        using var watch = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await IncomingAsync(world, product);
            var id = await FinishedAsync(world, product, before - 2);
            var approval = await ApprovalAsync(world, id);

            var answers = await StartLine.RunAsync(2, async i =>
            {
                using var response = await world.Admin.ApproveCountAsync(id, sameKey || i == 0 ? approval : approval with { IdempotencyKey = Key });
                return (response.StatusCode, Text: await response.Content.ReadAsStringAsync(Ct));
            });

            Assert.True(
                answers.Select(a => a.StatusCode).Order().SequenceEqual([HttpStatusCode.OK, sameKey ? HttpStatusCode.OK : HttpStatusCode.Conflict]),
                string.Join(" | ", answers.Select(a => $"{a.StatusCode} {a.Text}")));
            Assert.Equal((1, before - 2), (await MovementsAsync(world, id), await IncomingAsync(world, product)));
        }

        await world.AssertLedgerMatchesBalancesAsync(product);
        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// The approver approves the first finish while the count is sent back, counted anew and finished again: either the first
    /// difference is written, or none until the second one is approved.
    /// </summary>
    [Fact]
    public async Task An_approval_racing_a_return_and_a_second_finish_writes_the_finish_it_was_given_for_or_nothing()
    {
        var (world, product) = await WorldAsync(500);
        using var watch = await DeadlockWatch.StartAsync(world);
        var approved = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var before = await IncomingAsync(world, product);
            var id = await FinishedAsync(world, product, before - 5);
            var approval = await ApprovalAsync(world, id);

            var won = await StartLine.RunAsync(2, async i =>
            {
                await HeadStartAsync(round, i);
                if (i == 0)
                {
                    using var response = await world.Admin.ApproveCountAsync(id, approval);
                    Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest, await response.Content.ReadAsStringAsync(Ct));
                    return response.StatusCode == HttpStatusCode.OK;
                }

                using var returned = await world.Admin.ReturnCountAsync(id, "tekrar bak");
                if (returned.StatusCode != HttpStatusCode.OK)
                {
                    return false;
                }

                // Counted anew: one of the five that were short is found.
                await world.Admin.CountedAsync(id, CountTestData.Pile(product, before - 4));
                await world.Admin.SubmittedAsync(id);
                return true;
            });

            Assert.NotEqual(won[0], won[1]);
            Assert.Equal((won[0] ? before - 5 : before, won[0] ? 1 : 0), (await IncomingAsync(world, product), await MovementsAsync(world, id)));
            Assert.Null(await LockAsync(world));
            approved += won[0] ? 1 : 0;
            if (!won[0])
            {
                await world.Admin.ApprovedAsync(id, await ApprovalAsync(world, id));
                Assert.Equal(before - 4, await IncomingAsync(world, product));
            }
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"The approval won {approved} of {Rounds}.");
        await world.AssertLedgerMatchesBalancesAsync(product);
        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// A correction whose transaction is still open when the approval comes: the approval waits for it, whatever goods it is
    /// about, since it cannot see yet what it is, and is refused when it is about goods that differ.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_approval_waits_for_a_correction_under_way(bool sameGoods)
    {
        var (world, product) = await WorldAsync(10);
        var corrected = sameGoods ? product : (await world.GreaseAsync()).Id;
        await world.ReceiveAsync(corrected, "AA01", 2);
        var id = await FinishedAsync(world, product, 8);
        var approval = await ApprovalAsync(world, id);
        var (correcting, commit) = await CorrectingAsync(world, corrected);

        var approving = world.Admin.ApproveCountAsync(id, approval);
        await Task.WhenAny(approving, Task.Delay(700, Ct));
        var waited = !approving.IsCompleted;
        commit.SetResult();

        Assert.True((await correcting).Succeeded);
        Assert.True(waited);
        using var answer = await approving;
        Assert.Equal(sameGoods ? HttpStatusCode.Conflict : HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(sameGoods ? (12m, 0) : (8m, 1), (await IncomingAsync(world, product), await MovementsAsync(world, id)));
    }

    /// <summary>
    /// The approval waits for the area and a return comes behind it: both take the area before the count, so the return finds
    /// the count approved. The other way round they would hold each other up.
    /// </summary>
    [Fact]
    public async Task A_return_behind_an_approval_that_waits_finds_it_approved()
    {
        var (world, product) = await WorldAsync(10);
        var other = (await world.GreaseAsync()).Id;
        await world.ReceiveAsync(other, "AA01", 2);
        var id = await FinishedAsync(world, product, 8);
        var approval = await ApprovalAsync(world, id);
        using var watch = await DeadlockWatch.StartAsync(world);
        var (correcting, commit) = await CorrectingAsync(world, other);

        var approving = world.Admin.ApprovedAsync(id, approval);
        await Task.Delay(400, Ct);
        var returning = world.Admin.ReturnCountAsync(id, "tekrar bak");
        await Task.Delay(400, Ct);
        commit.SetResult();

        await correcting;
        await approving;
        using var returned = await returning;
        Assert.Equal(("count", CountRules.NotPendingMessage), await StockOperationTestData.FieldErrorAsync(returned));
        Assert.Null(await LockAsync(world));
        Assert.Empty(watch.Lost);
    }

    /// <summary>A shelf correction of two of these goods into Gelenler, all but committed; it holds the area until the source is set.</summary>
    private static async Task<(Task<PostingOutcome> Correcting, TaskCompletionSource Commit)> CorrectingAsync(StockWorld world, Guid product)
    {
        var (inside, commit) = (new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        var correcting = world.PostAsync(new PostingRequest(MovementKind.Correction,
            [new PostingLine(product, 2, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Incoming()))], Reason: "Yanlış raf",
            NewDocument: new PostingDocumentHeader(async (_, _) =>
            {
                inside.SetResult();
                await commit.Task;
                return null;
            })));
        await inside.Task;
        return (correcting, commit);
    }

    [Fact]
    public async Task An_approval_racing_a_cancel_leaves_one_of_them()
    {
        var (world, product) = await WorldAsync(500);
        using var watch = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await IncomingAsync(world, product);
            var id = await FinishedAsync(world, product, before - 1);
            var approval = await ApprovalAsync(world, id);

            var statuses = await StartLine.RunAsync(2, async i =>
            {
                await HeadStartAsync(round, i);
                using var response = i == 0 ? await world.Admin.ApproveCountAsync(id, approval) : await world.Admin.CancelCountAsync(id, "vazgeçildi");
                return response.StatusCode;
            });

            var approved = statuses[0] == HttpStatusCode.OK;
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], statuses.Order());
            Assert.Equal((approved ? before - 1 : before, approved ? 1 : 0, approved ? 1 : 0),
                (await IncomingAsync(world, product), await MovementsAsync(world, id), (await ResultsAsync(world, id)).Count));
            Assert.Null(await LockAsync(world));
        }

        Assert.Empty(watch.Lost);
    }

    /// <summary>The area is open while the count waits: goods come and go while the approval writes, and nothing is lost or taken twice.</summary>
    [Fact]
    public async Task An_approval_racing_sales_and_receipts_writes_its_difference_once()
    {
        var (world, product) = await WorldAsync(1000);
        using var watch = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await IncomingAsync(world, product);
            var id = await FinishedAsync(world, product, before - 3);
            var approval = await ApprovalAsync(world, id);

            await StartLine.RunAsync(17, async i =>
            {
                if (i == 0)
                {
                    // A sale before it makes the approver look again, which the panel does by itself.
                    for (var current = approval; ; current = await ApprovalAsync(world, id))
                    {
                        using var response = await world.Admin.ApproveCountAsync(id, current);
                        if (response.IsSuccessStatusCode)
                        {
                            break;
                        }

                        Assert.Equal((HttpStatusCode.Conflict, StampMessage), await CountTestData.RefusedAsync(response));
                    }
                }
                else if (i % 2 == 0)
                {
                    await world.PostedAsync(Sale(world, product, 1));
                }
                else
                {
                    await world.ReceiveIntoIncomingAsync(product, 2);
                }

                return true;
            });

            Assert.Equal((before - 3 - 8 + 16, 1), (await IncomingAsync(world, product), await MovementsAsync(world, id)));
        }

        await world.AssertLedgerMatchesBalancesAsync(product);
        Assert.Empty(watch.Lost);
    }

    /// <summary>
    /// The wrong entry is undone while its shortage is approved: once the undo is written the difference is not. (An undo after
    /// the approval is another matter, the same for a shelf.)
    /// </summary>
    [Fact]
    public async Task An_approval_racing_the_undo_of_the_mistake_it_corrects_takes_the_goods_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var undone = 0;
        for (var round = 0; round < Rounds; round++)
        {
            // The difference takes from the older batch, the undo from the wrong entry's own: the stock alone stops neither.
            var product = (await world.GreaseAsync()).Id;
            await world.ReceiveIntoIncomingAsync(product, 8, date: OrderTestData.Today.AddDays(-9));
            var wrong = await world.ReceiveIntoIncomingAsync(product, 2);
            var id = await FinishedAsync(world, product, 8);
            var approval = await ApprovalAsync(world, id);

            var done = await StartLine.RunAsync(2, async i =>
            {
                await HeadStartAsync(round, i);
                if (i == 1)
                {
                    return (await world.ReverseAsync(wrong.MovementId, "yanlış giriş")).Succeeded;
                }

                using var response = await world.Admin.ApproveCountAsync(id, approval);
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, await response.Content.ReadAsStringAsync(Ct));
                return response.StatusCode == HttpStatusCode.OK;
            });

            Assert.True(done[1]);
            if (done[0])
            {
                var (approvedAt, undoneAt) = await world.InventoryAsync(async db => (
                    await db.StockMovements.Where(m => m.DocumentId == id).Select(m => m.CreatedAt).SingleAsync(Ct),
                    await db.StockMovements.Where(m => m.ReversesMovementId == wrong.MovementId).Select(m => m.CreatedAt).SingleAsync(Ct)));
                Assert.True(approvedAt <= undoneAt, $"Written {approvedAt:O} on top of the undo of {undoneAt:O}.");
            }
            else
            {
                Assert.Equal(8m, await IncomingAsync(world, product));
                undone++;
                using var cancelled = await world.Admin.CancelCountAsync(id);
                Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            }

            await world.AssertLedgerMatchesBalancesAsync(product);
        }

        TestContext.Current.TestOutputHelper?.WriteLine($"The undo won {undone} of {Rounds}.");
        Assert.Empty(watch.Lost);
    }

    /// <summary>A finish while goods come in and go out: what the count compared is what the area held at one moment.</summary>
    [Fact]
    public async Task A_finish_racing_entries_keeps_a_system_quantity_the_ledger_can_tell()
    {
        var (world, product) = await WorldAsync(500);
        using var watch = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await IncomingAsync(world, product);
            var count = await world.Admin.StartedAsync(world.Incoming());
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, before - 4));

            var received = await StartLine.RunAsync(9, async i =>
            {
                if (i == 0)
                {
                    await world.Admin.SubmittedAsync(count.Header.Id);
                    return 0;
                }

                return (await world.PostAsync(new PostingRequest(MovementKind.Receipt,
                    [new PostingLine(product, 1, To: new StockTarget(world.Incoming()), Batch: world.Bought())]))).Succeeded ? 1 : 0;
            });

            Assert.Equal(before, Assert.Single(await ResultsAsync(world, count.Header.Id)).SystemQuantity);
            await world.Admin.ApprovedAsync(count.Header.Id, await ApprovalAsync(world, count.Header.Id));
            Assert.Equal(before - 4 + received.Sum(), await IncomingAsync(world, product));
        }
        Assert.Empty(watch.Lost);
    }

    /// <summary>One of two gets a head start, another one in each round, so either of them comes first in some.</summary>
    private static Task HeadStartAsync(int round, int runner)
    {
        var step = (round % 10) - 5;
        return Task.Delay(runner == 0 ? Math.Max(0, step) * 6 : Math.Max(0, -step) * 6, Ct);
    }
}

/// <summary>
/// The narrow window of an area's approval (T2-10, K2): its lines are planned, and before it holds the area the count is sent
/// back, or sent back and finished again. The planned difference is not the counter's any more.
/// </summary>
public sealed class CountAreaApproveRaceTests(LockedPostingProbeApiFactory factory) : IClassFixture<LockedPostingProbeApiFactory>
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_count_sent_back_during_its_approval_is_not_approved(bool finishedAgain)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 10);
        var count = await world.Admin.StartedAsync(world.Incoming());
        var id = count.Header.Id;
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 5));
        await world.Admin.SubmittedAsync(id);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        var approval = new ApproveCountRequest(StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(id)).Stamp, reason.Id);
        factory.Probe.Next(async _ =>
        {
            using var returned = await world.Admin.ReturnCountAsync(id, "tekrar bak");
            Assert.Equal(HttpStatusCode.OK, returned.StatusCode);
            if (finishedAgain)
            {
                await world.Admin.CountedAsync(id, CountTestData.Pile(product, 9));
                await world.Admin.SubmittedAsync(id);
            }
        });

        using var refused = await world.Admin.ApproveCountAsync(id, approval);

        Assert.Equal(
            (HttpStatusCode.Conflict, finishedAgain ? "Sayım siz bakarken değişti; ekranı yenileyin." : CountRules.ReturnedMessage),
            await CountTestData.RefusedAsync(refused));
        Assert.Equal(10m, await world.QuantityAsync(product, BinAreas.IncomingCode));
        Assert.Equal(finishedAgain ? CountStatus.PendingApproval : CountStatus.Counting, (await world.Admin.CountAsync(id)).Header.Status);
        if (finishedAgain)
        {
            await world.Admin.ApprovedAsync(id, approval with { Stamp = (await world.Admin.ReviewAsync(id)).Stamp });
            Assert.Equal(9m, await world.QuantityAsync(product, BinAreas.IncomingCode));
        }
    }

    /// <summary>The control of a counted receipt is finished while the approval is on its way: the approval sees it (review E-C-1).</summary>
    [Fact]
    public async Task Goods_booked_during_the_approval_are_not_added_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, 10, 10, 0));
        var id = (await world.Admin.StartedAsync(world.Incoming())).Header.Id;
        await world.Admin.CountedAsync(id, CountTestData.Pile(product, 10));
        await world.Admin.SubmittedAsync(id);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        var approval = new ApproveCountRequest(StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(id)).Stamp, reason.Id);
        factory.Probe.Next(_ => world.Admin.ControlledAsync(receipt));

        using var refused = await world.Admin.ApproveCountAsync(id, approval);

        Assert.Equal((HttpStatusCode.Conflict, CountRules.BookedSinceMessage(receipt.Code)), await CountTestData.RefusedAsync(refused));
        Assert.Equal(10m, await world.QuantityAsync(product, BinAreas.IncomingCode));
    }
}
