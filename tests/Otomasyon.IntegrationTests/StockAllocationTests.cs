using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The smart pick (issue 10): a source that leaves its bin open takes open goods before boxed ones, older before newer,
/// and may become several ledger lines; a named bin is the only place taken from; the suggestion only reads.
/// </summary>
public sealed class StockAllocationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Open_goods_go_before_older_boxed_ones()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        var boxed = await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 1, 1));
        var open = await world.ReceiveAsync(product.Id, "A-02", 2, new DateOnly(2026, 5, 1), world.Open);

        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, branchId: world.Branch.Id)]));

        Assert.Equal(2, sale.Lines.Count);
        Assert.Equal((world.Bin("A-02").Id, 2m, open.Lines[0].BatchId), (sale.Lines[0].FromBinId!.Value, sale.Lines[0].Quantity, sale.Lines[0].BatchId));
        Assert.Equal((world.Bin("A-01").Id, 1m, boxed.Lines[0].BatchId), (sale.Lines[1].FromBinId!.Value, sale.Lines[1].Quantity, sale.Lines[1].BatchId));
        Assert.All(sale.Lines, l => Assert.Equal(0, l.RequestLineIndex));
        Assert.Equal((0m, 4m), (await world.QuantityAsync(product.Id, "A-02"), await world.QuantityAsync(product.Id, "A-01")));
    }

    [Fact]
    public async Task Older_goods_of_the_same_condition_go_first_and_Gelenler_after_the_shelves()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, BinAreas.IncomingCode, 4, new DateOnly(2026, 2, 1));
        await world.ReceiveAsync(product.Id, "A-02", 3, new DateOnly(2026, 2, 1));
        await world.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 4, 1));

        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 8, branchId: world.Branch.Id)]));

        Assert.Equal(
            [(world.Bin("A-02").Id, 3m), (world.Bin(BinAreas.IncomingCode).Id, 4m), (world.Bin("A-01").Id, 1m)],
            sale.Lines.Select(l => (l.FromBinId!.Value, l.Quantity)));
        Assert.Equal(sale.Lines.Select((_, i) => i + 1), sale.Lines.Select(l => l.LineNo));
    }

    [Fact]
    public async Task A_named_bin_is_the_only_place_taken_from()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(product.Id, "A-02", 2, new DateOnly(2026, 5, 1), world.Open);

        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, world.Bin("A-01").Id)]));
        var tooMuch = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 3, world.Bin("A-02").Id)]));

        Assert.All(sale.Lines, l => Assert.Equal(world.Bin("A-01").Id, l.FromBinId));
        Assert.Equal((PostingFailureCode.InsufficientStock, 2m), (tooMuch.Failure!.Code, tooMuch.Failure.Available!.Value));
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-02"));
    }

    [Fact]
    public async Task A_source_may_name_its_condition_or_batch()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var old = await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 3, 1));
        await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 3, 1), world.Open);

        var boxedOnly = await world.PostedAsync(new PostingRequest(MovementKind.Sale,
            [new PostingLine(product.Id, 6, From: new StockSource(world.Branch.Id, ConditionId: world.Boxed))]));
        var batchOnly = await world.PostAsync(new PostingRequest(MovementKind.Sale,
            [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id, BatchId: old.Lines[0].BatchId))]));

        Assert.Equal([5m, 1m], boxedOnly.Lines.Select(l => l.Quantity));
        Assert.All(boxedOnly.Lines, l => Assert.Equal(world.Boxed, l.FromConditionId));
        Assert.Equal(PostingFailureCode.InsufficientStock, batchOnly.Failure!.Code);
    }

    [Fact]
    public async Task The_suggestion_reads_only_and_puts_the_other_location_last()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        await other.ReceiveAsync(product.Id, "B-01", 5, new DateOnly(2026, 1, 1), world.Open);
        await world.ReceiveAsync(product.Id, "A-01", 2, new DateOnly(2026, 6, 1));
        var movements = await world.MovementCountAsync();

        IReadOnlyList<PickSuggestion> suggestion;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            suggestion = await scope.ServiceProvider.GetRequiredService<StockPicker>()
                .SuggestAsync(product.Id, 4, world.Branch.Id, [world.Branch.Id, other.Branch.Id], Ct);
        }

        Assert.Equal(
            [(world.Branch.Id, world.Bin("A-01").Id, 2m, 2m), (other.Branch.Id, other.Bin("B-01").Id, 2m, 5m)],
            suggestion.Select(s => (s.BranchId, s.BinId, s.Take, s.Available)));
        Assert.Equal(movements, await world.MovementCountAsync());
        Assert.Equal(5m, await other.QuantityAsync(product.Id, "B-01"));
    }
}
