using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Receiving;
using Otomasyon.Modules.Identity.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Discrepancy decisions (T2-01, K8, K9): a shortage is accepted; held goods are released or wait to be returned and leave
/// the stock the day they are handed over; the receipt closes with its last decision; a decision is undone with a reason;
/// a controlled receipt is cancelled while its goods are where the control left them. The person in charge only.
/// </summary>
public sealed class DiscrepancyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<(StockWorld World, Guid ProductId, ReceiptDetail Receipt)> ControlledAsync(
        OtomasyonApiFactory factory, decimal document, decimal sound, decimal damaged)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, document, sound, damaged));
        return (world, bearing.Id, await world.Admin.ControlledAsync(receipt));
    }

    private async Task<int> ReceiptMovementsAsync(Guid receiptId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements
            .CountAsync(m => m.DocumentKind == DocumentKind.GoodsReceipt && m.DocumentId == receiptId, Ct);
    }

    private static async Task<(decimal Incoming, decimal Held, decimal Damaged)> PlacesAsync(StockWorld world, Guid productId)
    {
        var quants = await world.QuantsAsync(productId);
        return (
            quants.Where(q => q.BinKind == BinKind.Incoming).Sum(q => q.Quantity),
            quants.Where(q => q.BinKind == BinKind.Damaged && q.DocumentKind == DocumentKind.GoodsReceipt).Sum(q => q.Quantity),
            quants.Where(q => q.BinKind == BinKind.Damaged && q.DocumentKind == DocumentKind.None).Sum(q => q.Quantity));
    }

    [Fact]
    public async Task A_shortage_is_accepted_without_a_movement_and_the_last_decision_closes_the_receipt()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 10, 8, 0);
        var movements = await ReceiptMovementsAsync(receipt.Id);

        var decided = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept);
        using var returnShort = await world.Admin.DecideAsync(receipt.Id, decided.Of(DiscrepancyType.Short), DiscrepancyDecision.Return);

        var shortage = decided.Of(DiscrepancyType.Short);
        Assert.Equal((DiscrepancyStatus.Accepted, (Guid?)null), (shortage.Status, shortage.MovementId));
        Assert.NotNull(shortage.DecidedAt);
        Assert.Equal(ReceiptTexts.Closed, decided.StateText);
        Assert.NotNull(decided.ClosedAt);
        Assert.Equal(movements, await ReceiptMovementsAsync(receipt.Id));
        Assert.Equal("decision", (await StockOperationTestData.FieldErrorAsync(returnShort)).Field);
    }

    [Fact]
    public async Task Accepted_excess_goes_into_Gelenler_and_accepted_damaged_goods_into_Hasarli_without_the_receipt()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 10, 9, 3);

        var excess = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept);
        Assert.Equal((9m, 3m, 0m), await PlacesAsync(world, productId));
        Assert.Null(excess.ClosedAt);
        var damaged = await world.Admin.DecidedAsync(receipt.Id, excess.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Accept);

        Assert.Equal((9m, 0m, 3m), await PlacesAsync(world, productId));
        var release = await world.MovementAsync(damaged.Of(DiscrepancyType.Damaged).MovementId!.Value);
        Assert.Equal((MovementKind.ReceiptRelease, DocumentKind.GoodsReceipt, receipt.Id), (release.Kind, release.DocumentKind, release.DocumentId));
        Assert.Equal(MovementKind.ReceiptRelease, (await world.MovementAsync(excess.Of(DiscrepancyType.Excess).MovementId!.Value)).Kind);
        Assert.NotNull(damaged.ClosedAt);
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task Goods_to_return_wait_in_Hasarli_and_leave_the_stock_the_day_they_are_handed_to_the_supplier()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 2, 2);

        var pending = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        Assert.Equal((2m, 2m, 0m), await PlacesAsync(world, productId));
        Assert.Equal((DiscrepancyStatus.ReturnPending, ReceiptTexts.ReturnPending, (DateTimeOffset?)null),
            (pending.Of(DiscrepancyType.Damaged).Status, pending.StateText, pending.ClosedAt));
        var returned = await world.Admin.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Damaged), "returned");

        var record = returned.Of(DiscrepancyType.Damaged);
        Assert.Equal((2m, 0m, 0m), await PlacesAsync(world, productId));
        Assert.Equal(DiscrepancyStatus.Returned, record.Status);
        Assert.NotNull(record.ReturnedAt);
        var movement = await world.MovementAsync(record.MovementId!.Value);
        Assert.Equal((MovementKind.SupplierReturn, (Guid?)world.Supplier.Id), (movement.Kind, movement.PartyId));
        Assert.Equal(ReceiptTexts.Closed, returned.StateText);
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task A_return_given_up_opens_the_discrepancy_again()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 5, 0);
        var pending = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Return);

        var withdrawn = await world.Admin.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Excess), "withdraw");
        using var notPending = await world.Admin.StepAsync(receipt.Id, withdrawn.Of(DiscrepancyType.Excess), "returned");

        Assert.Equal((DiscrepancyStatus.Open, ReceiptTexts.HasDiscrepancy), (withdrawn.Of(DiscrepancyType.Excess).Status, withdrawn.StateText));
        Assert.Equal(HttpStatusCode.Conflict, notPending.StatusCode);
        Assert.Equal((4m, 1m, 0m), await PlacesAsync(world, productId));
    }

    [Fact]
    public async Task Two_people_deciding_two_discrepancies_of_one_receipt_at_once_both_go_through()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var bearing = await world.BearingAsync();
        for (var round = 0; round < 6; round++)
        {
            var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 4, 2, 1)));
            var (shortage, damaged) = (receipt.Of(DiscrepancyType.Short), receipt.Of(DiscrepancyType.Damaged));

            var answers = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await world.Admin.DecideAsync(receipt.Id, shortage, DiscrepancyDecision.Accept)
                    : await world.Admin.DecideAsync(receipt.Id, damaged, DiscrepancyDecision.Return);
                return response.StatusCode;
            });

            Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a));
            var after = await world.Admin.ReceiptAsync(receipt.Id);
            Assert.Equal([DiscrepancyStatus.Accepted, DiscrepancyStatus.ReturnPending], after.Discrepancies.Select(d => d.Status));
        }
        Assert.Empty(watch.Lost);
    }

    [Fact]
    public async Task Every_step_on_a_discrepancy_names_who_last_changed_the_receipt()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 4, 5, 1);
        var chief = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove]);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var damaged = receipt.Of(DiscrepancyType.Damaged).Id;
        var opener = await db.GoodsReceipts.Where(r => r.Id == receipt.Id).Select(r => r.CreatedBy).SingleAsync(Ct);

        var pending = await chief.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        var decider = await db.GoodsReceiptDiscrepancies.Where(d => d.Id == damaged).Select(d => d.DecidedBy).SingleAsync(Ct);
        var afterDecision = await ChangedByAsync();
        var open = await world.Admin.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Damaged), "withdraw");
        var afterWithdraw = await ChangedByAsync();
        pending = await world.Admin.DecidedAsync(receipt.Id, open.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        var returned = await chief.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Damaged), "returned");
        var afterReturn = await ChangedByAsync();
        await world.Admin.SteppedAsync(receipt.Id, returned.Of(DiscrepancyType.Damaged), "undo",
            new UndoDiscrepancyRequest(returned.Of(DiscrepancyType.Damaged).Version, reason.Id));
        var afterUndo = await ChangedByAsync();

        Assert.NotNull(decider);
        Assert.NotEqual(opener, decider);
        Assert.Equal([decider, opener, decider, opener], new[] { afterDecision, afterWithdraw, afterReturn, afterUndo });

        Task<Guid?> ChangedByAsync() => db.GoodsReceipts.Where(r => r.Id == receipt.Id).Select(r => r.UpdatedBy).SingleAsync(Ct);
    }

    [Fact]
    public async Task A_decision_waits_for_the_receipt_before_it_touches_its_discrepancy()
    {
        // The order that keeps two steps on one receipt from deadlocking (review T2-01 engine M-1), shown without a race:
        // another step holds the receipt; the decision queues up behind it and holds no discrepancy meanwhile.
        var (world, _, receipt) = await ControlledAsync(factory, 4, 2, 1);
        var shortage = receipt.Of(DiscrepancyType.Short);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<HttpResponseMessage> deciding;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            // An update lock lets the decision's reads through and stops its first write on the receipt.
            await db.Database.SqlQuery<Guid>($"SELECT Id AS [Value] FROM inventory.GoodsReceipts WITH (UPDLOCK, ROWLOCK) WHERE Id = {receipt.Id}").ToListAsync(Ct);
            deciding = world.Admin.DecideAsync(receipt.Id, shortage, DiscrepancyDecision.Accept);
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>($"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE blocking_session_id = @@SPID").SingleAsync(Ct) == 0)
            {
                Assert.True(DateTime.UtcNow < deadline, "The decision never reached the receipt row.");
                await Task.Delay(50, Ct);
            }

            var free = await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM inventory.GoodsReceiptDiscrepancies WITH (UPDLOCK, READPAST) WHERE Id = {shortage.Id}").ToListAsync(Ct);
            Assert.Equal([shortage.Id], free);
            await other.RollbackAsync(Ct);
        }

        using var decided = await deciding;
        Assert.Equal(HttpStatusCode.OK, decided.StatusCode);
    }

    [Fact]
    public async Task A_decision_sent_twice_writes_one_movement_and_a_stale_one_conflicts()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 6, 0);
        var movements = await ReceiptMovementsAsync(receipt.Id);
        var excess = receipt.Of(DiscrepancyType.Excess);

        var answers = await StartLine.RunAsync(8, async _ =>
        {
            using var response = await world.Admin.DecideAsync(receipt.Id, excess, DiscrepancyDecision.Accept);
            return response.StatusCode;
        });
        using var other = await world.Admin.DecideAsync(receipt.Id, excess, DiscrepancyDecision.Return);

        Assert.All(answers, a => Assert.True(a is HttpStatusCode.OK or HttpStatusCode.Conflict, a.ToString()));
        Assert.Contains(HttpStatusCode.OK, answers);
        Assert.Equal(movements + 1, await ReceiptMovementsAsync(receipt.Id));
        Assert.Equal((6m, 0m, 0m), await PlacesAsync(world, productId));
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
    }

    [Fact]
    public async Task Only_the_person_in_charge_decides()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 4, 3, 0);
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var looker = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingApprove], BranchAccessLevel.View);

        using var byClerk = await clerk.DecideAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept);
        using var byLooker = await looker.DecideAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept);
        using var unknown = await world.Admin.DecideAsync(receipt.Id, receipt.Of(DiscrepancyType.Short) with { Id = Guid.NewGuid() }, DiscrepancyDecision.Accept);

        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.NotFound), (byClerk.StatusCode, byLooker.StatusCode, unknown.StatusCode));
        Assert.False((await clerk.ReceiptAsync(receipt.Id)).CanApprove);
    }

    [Fact]
    public async Task A_decision_is_undone_with_a_reason_its_movement_reversed_and_the_receipt_opens_again()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 5, 1);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var excess = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept);
        var pending = await world.Admin.DecidedAsync(receipt.Id, excess.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        var returned = await world.Admin.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Damaged), "returned");
        Assert.NotNull(returned.ClosedAt);

        using var noReason = await world.Admin.StepAsync(receipt.Id, returned.Of(DiscrepancyType.Excess), "undo",
            new UndoDiscrepancyRequest(returned.Of(DiscrepancyType.Excess).Version, null));
        var undone = await world.Admin.SteppedAsync(receipt.Id, returned.Of(DiscrepancyType.Excess), "undo",
            new UndoDiscrepancyRequest(returned.Of(DiscrepancyType.Excess).Version, reason.Id));
        var both = await world.Admin.SteppedAsync(receipt.Id, undone.Of(DiscrepancyType.Damaged), "undo",
            new UndoDiscrepancyRequest(undone.Of(DiscrepancyType.Damaged).Version, reason.Id));

        Assert.Equal(("reasonId", ReceiptRules.UndoReasonRequiredMessage), await StockOperationTestData.FieldErrorAsync(noReason));
        Assert.Equal((DiscrepancyStatus.Open, (Guid?)null), (undone.Of(DiscrepancyType.Excess).Status, undone.Of(DiscrepancyType.Excess).MovementId));
        Assert.Null(undone.ClosedAt);
        Assert.Equal(DiscrepancyStatus.Open, both.Of(DiscrepancyType.Damaged).Status);
        Assert.Equal((3m, 3m, 0m), await PlacesAsync(world, productId));
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task A_release_whose_goods_moved_on_is_not_undone()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 2, 4, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var released = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Excess), DiscrepancyDecision.Accept);
        await world.SellAsync(productId, BinAreas.CodeOf(BinKind.Incoming), 3);

        using var refused = await world.Admin.StepAsync(receipt.Id, released.Of(DiscrepancyType.Excess), "undo",
            new UndoDiscrepancyRequest(released.Of(DiscrepancyType.Excess).Version, reason.Id));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(DiscrepancyStatus.Accepted, (await world.Admin.ReceiptAsync(receipt.Id)).Of(DiscrepancyType.Excess).Status);
        Assert.Equal((1m, 0m, 0m), await PlacesAsync(world, productId));
    }

    [Fact]
    public async Task An_accepted_shortage_is_undone_without_a_movement()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 4, 3, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var accepted = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept);
        var movements = await ReceiptMovementsAsync(receipt.Id);

        var undone = await world.Admin.SteppedAsync(receipt.Id, accepted.Of(DiscrepancyType.Short), "undo",
            new UndoDiscrepancyRequest(accepted.Of(DiscrepancyType.Short).Version, reason.Id));

        Assert.Equal((DiscrepancyStatus.Open, ReceiptTexts.HasDiscrepancy), (undone.Of(DiscrepancyType.Short).Status, undone.StateText));
        Assert.Equal(movements, await ReceiptMovementsAsync(receipt.Id));
    }

    [Fact]
    public async Task A_controlled_receipt_is_cancelled_while_its_goods_are_in_place_and_its_decisions_open()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 4, 1);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView, InventoryPermissions.ReceivingPerform]);
        var pending = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);

        using var byClerk = await clerk.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));
        using var decided = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));
        await world.Admin.SteppedAsync(receipt.Id, pending.Of(DiscrepancyType.Damaged), "withdraw");
        using var cancelled = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id, "yanlış tedarikçi"));
        var after = await ReceiptTestData.ReadAsync(cancelled);

        Assert.Equal(HttpStatusCode.Forbidden, byClerk.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, decided.StatusCode);
        Assert.Equal((ReceiptStatus.Cancelled, ReceiptTexts.Cancelled), (after.Status, after.StateText));
        Assert.All(after.Discrepancies, d => Assert.Equal(DiscrepancyStatus.Void, d.Status));
        Assert.Equal(0m, (await world.QuantsAsync(productId)).Sum(q => q.Quantity));
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task A_closed_receipt_without_discrepancies_is_cancelled_and_its_goods_leave_Gelenler()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 4, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        Assert.Equal((ReceiptTexts.Closed, 4m), (receipt.StateText, (await world.QuantsAsync(productId)).Sum(q => q.Quantity)));

        using var cancelled = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id, "yanlış kart"));
        var after = await ReceiptTestData.ReadAsync(cancelled);

        Assert.Equal((ReceiptStatus.Cancelled, ReceiptTexts.Cancelled), (after.Status, after.StateText));
        Assert.Equal(0m, (await world.QuantsAsync(productId)).Sum(q => q.Quantity));
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task A_controlled_receipt_whose_goods_moved_on_is_not_cancelled()
    {
        var (world, productId, receipt) = await ControlledAsync(factory, 4, 4, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        await world.SellAsync(productId, BinAreas.CodeOf(BinKind.Incoming), 1);

        using var refused = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));

        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(ReceiptStatus.Controlled, (await world.Admin.ReceiptAsync(receipt.Id)).Status);
        Assert.Equal(3m, (await world.QuantsAsync(productId)).Sum(q => q.Quantity));
    }

    [Fact]
    public async Task A_receipt_where_nothing_came_is_cancelled_without_a_movement()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 4, 0, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");

        using var cancelled = await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));
        var after = await ReceiptTestData.ReadAsync(cancelled);

        Assert.Equal(ReceiptStatus.Cancelled, after.Status);
        Assert.Equal(DiscrepancyStatus.Void, after.Of(DiscrepancyType.Short).Status);
        Assert.Equal(0, await ReceiptMovementsAsync(receipt.Id));
    }

    /// <summary>Both read the receipt while it was controlled; the one that comes second at its row answers with the cancelled receipt.</summary>
    [Fact]
    public async Task A_receipt_where_nothing_came_cancelled_twice_at_once_answers_both_with_the_cancelled_receipt()
    {
        var (world, _, receipt) = await ControlledAsync(factory, 4, 0, 0);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        Task<HttpResponseMessage> CancelAsync() => world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id));

        var answers = await world.WhileHeldAsync(
            $"SELECT Id AS [Value] FROM inventory.GoodsReceipts WITH (UPDLOCK, ROWLOCK) WHERE Id = {receipt.Id}", CancelAsync, CancelAsync);

        foreach (var answer in answers)
        {
            using (answer)
            {
                var after = await ReceiptTestData.ReadAsync(answer);
                Assert.Equal((ReceiptStatus.Cancelled, DiscrepancyStatus.Void), (after.Status, after.Of(DiscrepancyType.Short).Status));
            }
        }
    }
}
