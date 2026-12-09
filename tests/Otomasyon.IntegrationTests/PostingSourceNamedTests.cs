using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Review 10 engine M-5 (issue 12): whether a source shelf was named is a property of the line, not of the bins the
/// posting mentions anywhere. A shelf the smart pick chose that gets count-locked between the plan and the bin lock is
/// picked again, even when another line of the same posting names it; a shelf the line itself names is refused.
/// </summary>
public sealed class PostingSourceNamedTests(PostingProbeApiFactory factory) : IClassFixture<PostingProbeApiFactory>
{
    [Fact]
    public async Task A_picked_source_named_by_another_line_is_picked_again_when_its_shelf_gets_locked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "B-01", "C-01");
        var product = await world.BearingAsync();
        var other = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 7, 1));
        await world.ReceiveAsync(product.Id, "A-02", 3, new DateOnly(2026, 8, 1));
        await world.ReceiveAsync(other.Id, "C-01", 2);
        await world.ReceiveAsync(other.Id, "A-01", 1);
        factory.Probe.Next(_ => world.SetCountLockAsync("A-01", Guid.NewGuid()));

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Move,
        [
            new PostingLine(product.Id, 2, From: new StockSource(BranchId: world.Branch.Id), To: new StockTarget(world.Bin("B-01").Id)),
            new PostingLine(other.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("B-01").Id)),
        ]));

        // The second line names A-01 as its own source, so it is refused by name; drop it and the picked line alone passes.
        Assert.Equal((CountLockPolicy.ExitMessage, "lines[1].from"), (outcome.Failure!.Message, outcome.Failure.Field));
        await world.SetCountLockAsync("A-01", null);
        factory.Probe.Next(_ => world.SetCountLockAsync("A-01", Guid.NewGuid()));

        var picked = await world.PostedAsync(new PostingRequest(MovementKind.Move,
        [
            new PostingLine(product.Id, 2, From: new StockSource(BranchId: world.Branch.Id), To: new StockTarget(world.Bin("B-01").Id)),
            new PostingLine(other.Id, 1, From: new StockSource(BinId: world.Bin("C-01").Id), To: new StockTarget(world.Bin("A-01").Id)),
        ]));

        Assert.Equal(world.Bin("A-02").Id, picked.Lines.Single(l => l.ProductId == product.Id).FromBinId);
        Assert.Equal((3m, 1m, 2m), (await world.QuantityAsync(product.Id, "A-01"), await world.QuantityAsync(product.Id, "A-02"), await world.QuantityAsync(product.Id, "B-01")));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
        await world.AssertLedgerMatchesBalancesAsync(other.Id);
    }

    [Fact]
    public async Task A_source_the_line_names_is_refused_when_its_shelf_gets_locked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "B-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);
        await world.ReceiveAsync(product.Id, "A-02", 3);
        factory.Probe.Next(_ => world.SetCountLockAsync("A-01", Guid.NewGuid()));

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("B-01").Id))]));

        Assert.Equal((PostingFailureCode.Invalid, CountLockPolicy.ExitMessage, "lines[0].from"), (outcome.Failure!.Code, outcome.Failure.Message, outcome.Failure.Field));
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task When_every_shelf_holding_the_goods_gets_locked_the_picked_exit_is_short_and_writes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "B-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 3);
        factory.Probe.Next(_ => world.SetCountLockAsync("A-01", Guid.NewGuid()));

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Move,
        [
            new PostingLine(product.Id, 2, From: new StockSource(BranchId: world.Branch.Id), To: new StockTarget(world.Bin("B-01").Id)),
        ]));

        Assert.Equal(PostingFailureCode.InsufficientStock, outcome.Failure!.Code);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "A-01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }
}
