using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Moving goods inside a location (issue 10): the batch and the condition go with them; a condition change stays in its bin.</summary>
public sealed class StockPostingMoveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    [Fact]
    public async Task A_move_keeps_the_batch_and_the_condition()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 7, 1), world.Open);

        await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));

        var quants = await world.QuantsAsync(product.Id);
        var source = quants.Single(q => q.BinId == world.Bin("A-01").Id);
        var target = quants.Single(q => q.BinId == world.Bin("A-02").Id);
        Assert.Equal((3m, 2m), (source.Quantity, target.Quantity));
        Assert.Equal((source.BatchId, world.Open), (target.BatchId, target.ConditionId));
    }

    [Fact]
    public async Task A_move_refuses_another_condition_and_the_same_bin()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        PostingRequest Move(string to, Guid? condition = null) => new(MovementKind.Move,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin(to).Id, condition))]);

        var otherCondition = await world.PostAsync(Move("A-02", world.Open));
        var sameBin = await world.PostAsync(Move("A-01"));

        Assert.Equal("lines[0].conditionId", otherCondition.Failure!.Field);
        Assert.Equal(PostingFailureCode.Invalid, sameBin.Failure!.Code);
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task A_condition_change_splits_the_balance_in_its_bin()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);

        await world.PostedAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(product.Id, 4, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-01").Id, world.Open))]));

        var quants = await world.QuantsAsync(product.Id);
        Assert.Equal(2, quants.Count);
        Assert.Equal(6m, quants.Single(q => q.ConditionId == world.Boxed).Quantity);
        Assert.Equal(4m, quants.Single(q => q.ConditionId == world.Open).Quantity);
        Assert.Single(quants.Select(q => q.BatchId).Distinct());
    }

    [Fact]
    public async Task An_untracked_card_has_no_condition_to_change()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "A-01", 10);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(grease.Id, 4, From: new StockSource(), To: new StockTarget(world.Bin("A-01").Id, world.Open))]));

        Assert.Equal("lines[0].conditionId", outcome.Failure!.Field);
        Assert.Equal(10m, await world.QuantityAsync(grease.Id, "A-01"));
    }

    [Fact]
    public async Task Damaged_goods_go_to_Hasarli_and_come_back_in_the_condition_chosen()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);

        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        await world.PostedAsync(new PostingRequest(MovementKind.RestoreFromDamaged,
            [new PostingLine(product.Id, 1, From: new StockSource(BranchId: world.Branch.Id), To: new StockTarget(world.Bin("A-01").Id, world.Open))]));

        Assert.Equal(1m, await world.QuantityAsync(product.Id, BinAreas.DamagedCode));
        var shelf = (await world.QuantsAsync(product.Id)).Where(q => q.BinId == world.Bin("A-01").Id).ToList();
        Assert.Equal(3m, shelf.Single(q => q.ConditionId == world.Boxed).Quantity);
        Assert.Equal(1m, shelf.Single(q => q.ConditionId == world.Open).Quantity);
    }
}
