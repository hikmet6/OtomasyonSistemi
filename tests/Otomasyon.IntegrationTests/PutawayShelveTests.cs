using System.Net;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Putaway;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Rafla (T2-02, K4–K6): a Move from Gelenler under the list, held to the plan, never into a counted shelf.</summary>
public sealed class PutawayShelveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static async Task<(StockWorld World, ProductSummary Product, PutawayDetail List)> SetUpAsync(
        OtomasyonApiFactory factory, decimal inIncoming = 10, decimal? planned = null)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 1, condition: world.Boxed);
        await world.ReceiveIntoIncomingAsync(product.Id, inIncoming, world.Boxed);
        var request = planned is { } some ? PutawayTestData.Open(world, new PutawayLineRequest(product.Id, world.Boxed, some)) : PutawayTestData.Open(world);
        return (world, product, await world.Admin.OpenedAsync(request));
    }

    [Fact]
    public async Task A_shelving_is_a_move_out_of_Gelenler_under_the_list_keeping_batch_and_condition()
    {
        var (world, product, list) = await SetUpAsync(factory);
        var line = Assert.Single(list.Lines);
        var batch = (await world.QuantsAsync(product.Id)).Single(q => q.BinId == world.Incoming()).BatchId;

        var result = await world.Admin.ShelvedAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 4);

        var movement = await world.MovementAsync(result.Operation.MovementId);
        Assert.Equal((MovementKind.Move, DocumentKind.PutawayList, list.Header.Id), (movement.Kind, movement.DocumentKind, movement.DocumentId));
        var written = Assert.Single(movement.Lines);
        Assert.Equal((world.Incoming(), world.Bin("AA01").Id, batch, world.Boxed, world.Boxed, 4m),
            (written.FromBinId!.Value, written.ToBinId!.Value, written.BatchId, written.FromConditionId!.Value, written.ToConditionId!.Value, written.Quantity));
        var shelvedLine = Assert.Single(result.List.Lines);
        Assert.Equal((10m, 4m, 6m), (shelvedLine.Planned, shelvedLine.Shelved, shelvedLine.Remaining));
        Assert.Equal((world.Bin("AA01").Id, "AA01", 4m, false), (shelvedLine.Placements[0].BinId, shelvedLine.Placements[0].BinCode, shelvedLine.Placements[0].Quantity, shelvedLine.Placements[0].IsReversal));
        Assert.Equal("Test Yönetici", shelvedLine.Placements[0].ByName);
        Assert.Equal(6m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task The_suggested_and_the_done_stay_apart_a_partial_shelving_leaves_the_list_open_and_the_last_completes_it()
    {
        var (world, _, list) = await SetUpAsync(factory);
        var line = Assert.Single(list.Lines);
        Assert.Equal("AA01", line.SuggestedBinCode);

        var partial = await world.Admin.ShelvedAsync(list.Header.Id, line.Id, world.Bin("AA02").Id, 3);
        var rest = await world.Admin.ShelvedAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 7);

        var afterPartial = Assert.Single(partial.List.Lines);
        Assert.Equal((true, "AA01", 3m, 7m), (partial.List.Header.IsOpen, afterPartial.SuggestedBinCode, afterPartial.Shelved, afterPartial.Remaining));
        Assert.Equal(["AA02"], afterPartial.Placements.Select(p => p.BinCode));
        Assert.Equal((false, (PutawayCloseKind?)PutawayCloseKind.Completed), (rest.List.Header.IsOpen, rest.List.Header.CloseKind));
        Assert.Equal(["AA02", "AA01"], rest.List.Lines[0].Placements.Select(p => p.BinCode));
        Assert.Equal("AA01", rest.List.Lines[0].SuggestedBinCode);
    }

    [Fact]
    public async Task More_than_planned_less_shelved_is_refused_and_a_closed_list_takes_none()
    {
        var (world, _, list) = await SetUpAsync(factory, inIncoming: 10, planned: 5);
        var line = Assert.Single(list.Lines);
        await world.Admin.ShelvedAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 2);

        using var over = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 4);
        using var closed = await world.Admin.CloseAsync(list.Header.Id, "Kalanı yarın");
        using var afterClose = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 1);

        Assert.Equal(("quantity", PutawayRules.OverMessage), await StockOperationTestData.FieldErrorAsync(over));
        Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, afterClose.StatusCode);
        Assert.Equal(PutawayRules.ClosedMessage, (await StockOperationTestData.ProblemAsync(afterClose)).GetProperty("title").GetString());
    }

    [Fact]
    public async Task Only_an_active_shelf_of_the_same_location_is_a_target()
    {
        var (world, _, list) = await SetUpAsync(factory);
        var other = await StockWorld.CreateAsync(factory, true, "CC01");
        await world.SetInactiveByHandAsync("AA02");
        var line = list.Lines[0];

        using var incoming = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Incoming(), 1);
        using var damaged = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Area(BinKind.Damaged).Id, 1);
        using var inactive = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Bin("AA02").Id, 1);
        using var elsewhere = await world.Admin.ShelveAsync(list.Header.Id, line.Id, other.Bin("CC01").Id, 1);

        Assert.Equal(("toBinId", PutawayService.ShelfOnlyMessage), await StockOperationTestData.FieldErrorAsync(incoming));
        Assert.Equal(("toBinId", PutawayService.ShelfOnlyMessage), await StockOperationTestData.FieldErrorAsync(damaged));
        Assert.Equal(("toBinId", StockPosting.InactiveTargetMessage), await StockOperationTestData.FieldErrorAsync(inactive));
        Assert.Equal(("toBinId", PutawayService.OtherLocationMessage), await StockOperationTestData.FieldErrorAsync(elsewhere));
    }

    [Fact]
    public async Task Goods_that_leave_Gelenler_another_way_close_the_list_as_nothing_left()
    {
        var (world, product, list) = await SetUpAsync(factory, inIncoming: 5);
        await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 2);

        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, world.Incoming())]));
        var read = await world.Admin.PutawayAsync(list.Header.Id);

        Assert.Equal((false, (PutawayCloseKind?)PutawayCloseKind.NothingLeft), (read.Header.IsOpen, read.Header.CloseKind));
        Assert.Equal((5m, 2m, 0m), (read.Lines[0].Planned, read.Lines[0].Shelved, read.Lines[0].Remaining));
    }

    [Fact]
    public async Task A_reversal_opens_a_completed_list_again_but_never_one_closed_by_hand_or_for_nothing_left()
    {
        var (completed, _, completedList) = await SetUpAsync(factory, inIncoming: 4);
        var done = await completed.Admin.ShelvedAsync(completedList.Header.Id, completedList.Lines[0].Id, completed.Bin("AA01").Id, 4);
        Assert.False(done.List.Header.IsOpen);

        var (byHand, _, byHandList) = await SetUpAsync(factory, inIncoming: 4);
        var partial = await byHand.Admin.ShelvedAsync(byHandList.Header.Id, byHandList.Lines[0].Id, byHand.Bin("AA01").Id, 1);
        await byHand.Admin.CloseAsync(byHandList.Header.Id, "Yeter");

        var (gone, goneProduct, goneList) = await SetUpAsync(factory, inIncoming: 4);
        var shelvedBeforeSale = await gone.Admin.ShelvedAsync(goneList.Header.Id, goneList.Lines[0].Id, gone.Bin("AA01").Id, 1);
        await gone.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(goneProduct.Id, 3, gone.Incoming())]));
        Assert.Equal(PutawayCloseKind.NothingLeft, (await gone.Admin.PutawayAsync(goneList.Header.Id)).Header.CloseKind);

        Assert.True((await completed.ReverseAsync(done.Operation.MovementId, "Yanlış raf")).Succeeded);
        Assert.True((await byHand.ReverseAsync(partial.Operation.MovementId, "Yanlış raf")).Succeeded);
        Assert.True((await gone.ReverseAsync(shelvedBeforeSale.Operation.MovementId, "Yanlış raf")).Succeeded);

        var reopened = await completed.Admin.PutawayAsync(completedList.Header.Id);
        Assert.Equal((true, (PutawayCloseKind?)null, 0m, 4m), (reopened.Header.IsOpen, reopened.Header.CloseKind, reopened.Lines[0].Shelved, reopened.Lines[0].Remaining));
        Assert.Equal([4m, -4m], reopened.Lines[0].Placements.Select(p => p.Quantity));
        Assert.True(reopened.Lines[0].Placements[1].IsReversal);
        Assert.Equal(PutawayCloseKind.ByUser, (await byHand.Admin.PutawayAsync(byHandList.Header.Id)).Header.CloseKind);
        Assert.Equal(PutawayCloseKind.NothingLeft, (await gone.Admin.PutawayAsync(goneList.Header.Id)).Header.CloseKind);
        Assert.Single((await completed.Admin.ListAsync($"branchId={completed.Branch.Id}")).Items);
    }

    [Fact]
    public async Task The_same_confirmation_sent_twice_is_one_movement_also_on_a_list_for_a_source()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        await world.ReceiveIntoIncomingAsync(product.Id, 3, world.Boxed, new DateOnly(2026, 12, 1), receipt);
        await world.ReceiveIntoIncomingAsync(product.Id, 4, world.Boxed, new DateOnly(2026, 12, 3), receipt);
        await world.ReceiveIntoIncomingAsync(product.Id, 9, world.Boxed, new DateOnly(2026, 11, 1));
        var sourced = await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = receipt });
        var plain = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        var key = StockOperationTestData.NewKey();
        var plainKey = StockOperationTestData.NewKey();
        var movements = await world.MovementCountAsync();

        var first = await world.Admin.ShelvedAsync(sourced.Header.Id, sourced.Lines[0].Id, world.Bin("AA01").Id, 5, key);
        var again = await world.Admin.ShelvedAsync(sourced.Header.Id, sourced.Lines[0].Id, world.Bin("AA01").Id, 5, key);
        using var changed = await world.Admin.ShelveAsync(sourced.Header.Id, sourced.Lines[0].Id, world.Bin("AA01").Id, 1, key);
        var plainFirst = await world.Admin.ShelvedAsync(plain.Header.Id, plain.Lines[0].Id, world.Bin("AA01").Id, 2, plainKey);
        var plainAgain = await world.Admin.ShelvedAsync(plain.Header.Id, plain.Lines[0].Id, world.Bin("AA01").Id, 2, plainKey);

        Assert.Equal((first.Operation.MovementId, true), (again.Operation.MovementId, again.Operation.AlreadyPosted));
        Assert.Equal(HttpStatusCode.Conflict, changed.StatusCode);
        Assert.Equal((plainFirst.Operation.MovementId, true), (plainAgain.Operation.MovementId, plainAgain.Operation.AlreadyPosted));
        Assert.Equal(movements + 2, await world.MovementCountAsync());
        // The source's goods are taken by receipt date: 3 of the first batch, 2 of the second, though an older batch of
        // no source lies in Gelenler too.
        var taken = new List<(DateOnly Date, decimal Quantity)>();
        foreach (var written in first.Operation.Lines)
        {
            taken.Add(((await world.BatchAsync(written.BatchId)).ReceiptDate, written.Quantity));
        }

        Assert.Equal([(new DateOnly(2026, 12, 1), 3m), (new DateOnly(2026, 12, 3), 2m)], taken.OrderBy(t => t.Date));
        Assert.Equal(9m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_shelving_in_a_second_unit_is_planned_and_written_in_the_base_unit()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 10)]);
        await world.ReceiveIntoIncomingAsync(product.Id, 50, world.Boxed);
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world, new PutawayLineRequest(product.Id, world.Boxed, 20)));
        var (id, line, shelf) = (list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id);

        using var unknown = await world.Admin.ShelveAsync(id, line, shelf, 1, unitId: Guid.NewGuid());
        using var one = await world.Admin.ShelveAsync(id, line, shelf, 1, unitId: box.Id);
        using var over = await world.Admin.ShelveAsync(id, line, shelf, 2, unitId: box.Id);

        Assert.Equal("unitId", (await StockOperationTestData.FieldErrorAsync(unknown)).Field);
        Assert.Equal(HttpStatusCode.OK, one.StatusCode);
        Assert.Equal(("quantity", PutawayRules.OverMessage), await StockOperationTestData.FieldErrorAsync(over));
        var read = (await world.Admin.PutawayAsync(id)).Lines[0];
        Assert.Equal((20m, 10m, 10m), (read.Planned, read.Shelved, read.Remaining));
        Assert.Equal(10m, Assert.Single((await world.MovementAsync(Assert.Single(read.Placements).MovementId)).Lines).Quantity);
        Assert.Equal((10m, 40m), (await world.QuantityAsync(product.Id, "AA01"), await world.QuantityAsync(product.Id, BinAreas.IncomingCode)));
    }

    [Fact]
    public async Task A_list_for_a_source_never_takes_other_goods_when_its_own_run_short()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid());
        // The source's batch is the older one, so the sale takes from it first.
        await world.ReceiveIntoIncomingAsync(product.Id, 5, world.Boxed, new DateOnly(2026, 11, 1), receipt);
        await world.ReceiveIntoIncomingAsync(product.Id, 9, world.Boxed, new DateOnly(2026, 12, 1));
        var list = await world.Admin.OpenedAsync(PutawayTestData.Open(world) with { SourceDocument = receipt });
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, world.Incoming())]));

        using var short_ = await world.Admin.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 4);

        Assert.Equal(HttpStatusCode.Conflict, short_.StatusCode);
        Assert.Equal(2m, (await StockOperationTestData.ProblemAsync(short_)).GetProperty("available").GetDecimal());
        Assert.Equal(11m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task A_completed_list_undone_and_then_sold_out_reads_nothing_left()
    {
        var (world, product, list) = await SetUpAsync(factory, inIncoming: 4);
        var done = await world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 4);
        Assert.Equal(PutawayCloseKind.Completed, done.List.Header.CloseKind);
        Assert.True((await world.ReverseAsync(done.Operation.MovementId, "Yanlış raf")).Succeeded);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 4, world.Incoming())]));

        var read = await world.Admin.PutawayAsync(list.Header.Id);

        Assert.Equal((false, (PutawayCloseKind?)PutawayCloseKind.NothingLeft, 0m), (read.Header.IsOpen, read.Header.CloseKind, read.Lines[0].Shelved));
    }

    [Fact]
    public async Task A_stored_suggestion_under_count_or_passive_is_marked_and_the_current_shelf_comes_as_an_alternative()
    {
        var (world, product, list) = await SetUpAsync(factory);
        await world.ReceiveAsync(product.Id, "AA02", 1, condition: world.Boxed);
        var before = list.Lines[0];

        await world.SetCountLockAsync("AA01", Guid.NewGuid());
        var counted = (await world.Admin.PutawayAsync(list.Header.Id)).Lines[0];
        await world.SetCountLockAsync("AA01", null);
        await world.SetInactiveByHandAsync("AA01");
        var passive = (await world.Admin.PutawayAsync(list.Header.Id)).Lines[0];

        Assert.Equal(("AA01", true), (before.SuggestedBinCode, before.SuggestionUsable));
        foreach (var line in new[] { counted, passive })
        {
            Assert.Equal(("AA01", false, "AA02"), (line.SuggestedBinCode, line.SuggestionUsable, line.Alternatives[0].Code));
        }
    }

    [Fact]
    public async Task Sixteen_shelvings_at_once_never_pass_the_plan()
    {
        var (world, product, list) = await SetUpAsync(factory, inIncoming: 20, planned: 10);
        var line = list.Lines[0];

        var answers = await StartLine.RunAsync(16, async _ =>
        {
            using var response = await world.Admin.ShelveAsync(list.Header.Id, line.Id, world.Bin("AA01").Id, 1);
            return response.StatusCode;
        });

        Assert.Equal(10, answers.Count(s => s == HttpStatusCode.OK));
        var read = await world.Admin.PutawayAsync(list.Header.Id);
        Assert.Equal((10m, (PutawayCloseKind?)PutawayCloseKind.Completed), (read.Lines[0].Shelved, read.Header.CloseKind));
        Assert.Equal(10m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Shelving_needs_the_putaway_permission_and_Islem_not_the_move_permission()
    {
        var (world, _, list) = await SetUpAsync(factory);
        var worker = await world.PutawayUserAsync(BranchAccessLevel.Operate, PutawayPermissions.View, PutawayPermissions.Perform);
        var mover = await world.PutawayUserAsync(BranchAccessLevel.Operate, PutawayPermissions.View, InventoryPermissions.StockMoveMove);
        var looker = await world.PutawayUserAsync(BranchAccessLevel.View, PutawayPermissions.View, PutawayPermissions.Perform);

        using var moverAnswer = await mover.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 1);
        using var lookerAnswer = await looker.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 1);
        var done = await worker.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 1);

        Assert.Equal(HttpStatusCode.Forbidden, moverAnswer.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, lookerAnswer.StatusCode);
        Assert.Equal(1m, done.List.Lines[0].Shelved);
    }
}

/// <summary>
/// Rafla into a counted shelf (K5): refused whatever <c>Inventory:CountLock:BlocksEntry</c> says. The default API blocks
/// entry in the engine; this one (the setting off) lets goods into a counted shelf by other ways, but not by a shelving.
/// </summary>
public sealed class PutawayCountLockTests(PostingProbeApiFactory lenient, OtomasyonApiFactory strict)
    : IClassFixture<PostingProbeApiFactory>, IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task A_counted_shelf_takes_no_shelving_even_with_the_entry_lock_off()
    {
        foreach (var current in new OtomasyonApiFactory[] { strict, lenient })
        {
            var (world, product, list) = await PutawayShelveTests.SetUpAsync(current);
            await world.SetCountLockAsync("AA02", Guid.NewGuid());

            using var refused = await world.Admin.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA02").Id, 1);

            Assert.Equal(("toBinId", CountLockPolicy.EntryMessage), await StockOperationTestData.FieldErrorAsync(refused));
            Assert.Equal(10m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
        }
    }

    [Fact]
    public async Task A_list_closed_while_a_shelving_is_on_its_way_takes_nothing()
    {
        var (world, product, list) = await PutawayShelveTests.SetUpAsync(lenient);
        // After the service's own check and the plan, before the document step: the window only the list's lock closes.
        lenient.Probe.Next(async _ =>
        {
            using var closed = await world.Admin.CloseAsync(list.Header.Id, "Yarın");
            Assert.True(closed.IsSuccessStatusCode);
        });

        using var refused = await world.Admin.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 1);

        Assert.Equal(System.Net.HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Equal(PutawayRules.ClosedMessage, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("title").GetString());
        Assert.Equal(10m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task A_shelving_that_another_one_overtook_is_held_to_the_plan_again()
    {
        var (world, product, list) = await PutawayShelveTests.SetUpAsync(lenient, inIncoming: 20, planned: 10);
        lenient.Probe.Next(_ => world.Admin.ShelvedAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 5));

        using var refused = await world.Admin.ShelveAsync(list.Header.Id, list.Lines[0].Id, world.Bin("AA01").Id, 6);

        Assert.Equal(("quantity", PutawayRules.OverMessage), await StockOperationTestData.FieldErrorAsync(refused));
        Assert.Equal(15m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task With_the_entry_lock_off_a_plain_move_still_enters_a_counted_shelf()
    {
        var world = await StockWorld.CreateAsync(lenient, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 2);
        await world.SetCountLockAsync("AA02", Guid.NewGuid());

        var moved = await world.PostAsync(new PostingRequest(
            MovementKind.Move, [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Bin("AA02").Id))]));

        Assert.True(moved.Succeeded, moved.Failure?.ToString());
    }
}
