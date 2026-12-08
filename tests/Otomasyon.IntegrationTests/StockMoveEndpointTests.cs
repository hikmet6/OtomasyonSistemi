using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Raf Taşı, Raf Düzelt and Muhafaza Değiştir (issue 11): <c>/api/stock/moves</c>, <c>/api/stock/corrections</c> and
/// <c>/api/stock/condition-changes</c>.
/// </summary>
public sealed class StockMoveEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Moves = "/stock/moves";
    private const string Corrections = "/stock/corrections";
    private const string ConditionChanges = "/stock/condition-changes";

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "AA01", "AA02", "AA04");

    private static StockOperationRequest Form(params OperationLine[] lines) => new(StockOperationTestData.NewKey(), lines);

    [Fact]
    public async Task A_move_keeps_the_batch_and_the_condition()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var received = await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Open, lot: "L-7");

        var result = await world.Admin.OperatedAsync(Moves, Form(
            new OperationLine(product.Id, 3, FromBinId: world.Bin("AA01").Id, ToBinId: world.Bin("AA04").Id)));

        var line = Assert.Single(result.Lines);
        Assert.Equal((received.Lines[0].BatchId, (Guid?)world.Open, (Guid?)world.Open), (line.BatchId, line.FromConditionId, line.ToConditionId));
        Assert.Equal((2m, 3m), (await world.QuantityAsync(product.Id, "AA01"), await world.QuantityAsync(product.Id, "AA04")));
        Assert.Equal(MovementKind.Move, (await world.MovementAsync(result.MovementId)).Kind);
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_move_without_a_source_shelf_takes_by_the_smart_pick_and_may_go_to_Gelenler()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 2);

        await world.Admin.OperatedAsync(Moves, Form(new OperationLine(product.Id, 2, ToBinId: world.Area(BinKind.Incoming).Id)) with { BranchId = world.Branch.Id });
        using var noTarget = await world.Admin.OperateAsync(Moves, Form(new OperationLine(product.Id, 1, FromBinId: world.Bin("AA01").Id)));

        Assert.Equal(2m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
        Assert.Equal("lines[0].toBinId", (await StockOperationTestData.FieldErrorAsync(noTarget)).Field);
    }

    [Fact]
    public async Task A_correction_needs_its_reason_and_both_shelves()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 4);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Correction, "Yanlış rafa konmuş");
        var line = new OperationLine(product.Id, 4, FromBinId: world.Bin("AA01").Id, ToBinId: world.Bin("AA02").Id);

        using var noReason = await world.Admin.OperateAsync(Corrections, Form(line));
        using var noSource = await world.Admin.OperateAsync(Corrections, Form(line with { FromBinId = null }) with { ReasonId = wrong.Id, BranchId = world.Branch.Id });
        var result = await world.Admin.OperatedAsync(Corrections, Form(line) with { ReasonId = wrong.Id });

        Assert.Equal("reasonId", (await StockOperationTestData.FieldErrorAsync(noReason)).Field);
        Assert.Equal(("lines[0].fromBinId", OperationRules.SourceRequiredMessage), await StockOperationTestData.FieldErrorAsync(noSource));
        var movement = await world.MovementAsync(result.MovementId);
        Assert.Equal((MovementKind.Correction, "Yanlış rafa konmuş"), (movement.Kind, movement.Reason));
        Assert.Equal(4m, await world.QuantityAsync(product.Id, "AA02"));
    }

    [Fact]
    public async Task A_condition_change_splits_the_balance_on_its_shelf()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA02", 10, condition: world.Boxed);

        var result = await world.Admin.OperatedAsync(ConditionChanges, Form(new OperationLine(
            product.Id, 4, FromBinId: world.Bin("AA02").Id, FromConditionId: world.Boxed, ToConditionId: world.Open)));

        var line = Assert.Single(result.Lines);
        Assert.Equal(((Guid?)world.Bin("AA02").Id, (Guid?)world.Bin("AA02").Id), (line.FromBinId, line.ToBinId));
        var quants = (await world.QuantsAsync(product.Id)).Where(q => q.Quantity > 0).ToDictionary(q => q.ConditionId, q => q.Quantity);
        Assert.Equal((4m, 6m), (quants[world.Open], quants[world.Boxed]));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_condition_change_is_refused_for_an_untracked_card_and_to_the_same_condition()
    {
        var world = await WorldAsync();
        var grease = await world.GreaseAsync();
        var bearing = await world.BearingAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 3);
        await world.ReceiveAsync(bearing.Id, "AA01", 3, condition: world.Boxed);

        using var untracked = await world.Admin.OperateAsync(ConditionChanges, Form(new OperationLine(
            grease.Id, 1, FromBinId: world.Bin("AA01").Id, FromConditionId: world.Unspecified, ToConditionId: world.Open)));
        using var same = await world.Admin.OperateAsync(ConditionChanges, Form(new OperationLine(
            bearing.Id, 1, FromBinId: world.Bin("AA01").Id, FromConditionId: world.Boxed, ToConditionId: world.Boxed)));

        Assert.Equal(("lines[0].productId", StockOperations.UntrackedConditionMessage), await StockOperationTestData.FieldErrorAsync(untracked));
        Assert.Equal(("lines[0].toConditionId", OperationRules.SameConditionMessage), await StockOperationTestData.FieldErrorAsync(same));
    }

    [Fact]
    public async Task A_count_locked_shelf_answers_with_the_engines_message()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 3);
        await world.SetCountLockAsync("AA01", Guid.NewGuid());

        using var response = await world.Admin.OperateAsync(Moves, Form(
            new OperationLine(product.Id, 1, FromBinId: world.Bin("AA01").Id, ToBinId: world.Bin("AA02").Id)));

        Assert.Equal(("lines[0].fromBinId", CountLockPolicy.ExitMessage), await StockOperationTestData.FieldErrorAsync(response));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task Moving_does_not_allow_correcting_or_changing_the_condition()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 3, condition: world.Boxed);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Correction, "Yanlış rafa konmuş");
        using var mover = await world.OperatorAsync([InventoryPermissions.StockMoveMove]);
        var line = new OperationLine(product.Id, 1, FromBinId: world.Bin("AA01").Id, ToBinId: world.Bin("AA02").Id);

        await mover.OperatedAsync(Moves, Form(line));
        using var correction = await mover.OperateAsync(Corrections, Form(line) with { ReasonId = wrong.Id });
        using var change = await mover.OperateAsync(ConditionChanges, Form(new OperationLine(
            product.Id, 1, FromBinId: world.Bin("AA01").Id, FromConditionId: world.Boxed, ToConditionId: world.Open)));

        Assert.Equal(HttpStatusCode.Forbidden, correction.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, change.StatusCode);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "AA01"));
    }
}
