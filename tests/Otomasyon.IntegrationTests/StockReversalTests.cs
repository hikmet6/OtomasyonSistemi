using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>A mistake is corrected with a reverse movement (issue 10): the balances come back, the original lines stay as they were.</summary>
public sealed class StockReversalTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reversing_an_entry_empties_the_balance_and_mirrors_its_lines()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var entry = await world.ReceiveAsync(product.Id, "A-01", 5, condition: world.Open);
        var before = await world.MovementAsync(entry.MovementId);

        var reversed = await world.ReverseAsync(entry.MovementId, "Yanlış ürün");

        Assert.True(reversed.Succeeded, reversed.Failure?.Message);
        Assert.Equal(0m, await world.QuantityAsync(product.Id, "A-01"));
        var reversal = await world.MovementAsync(reversed.Posted!.MovementId);
        Assert.Equal((MovementKind.Reversal, "Yanlış ürün", (Guid?)entry.MovementId), (reversal.Kind, reversal.Reason, reversal.ReversesMovementId));
        var original = Assert.Single(before.Lines);
        var mirror = Assert.Single(reversal.Lines);
        Assert.Equal(
            (original.ToBinId, original.ToConditionId, original.FromBinId, original.Quantity, original.BatchId),
            (mirror.FromBinId, mirror.FromConditionId, mirror.ToBinId, mirror.Quantity, mirror.BatchId));

        var after = await world.MovementAsync(entry.MovementId);
        Assert.Equivalent(before, after);
    }

    [Fact]
    public async Task Reversing_a_move_puts_the_goods_back()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var move = await world.PostedAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 3, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id))]));

        var reversed = await world.ReverseAsync(move.MovementId, "Yanlış raf");

        Assert.True(reversed.Succeeded, reversed.Failure?.Message);
        Assert.Equal((5m, 0m), (await world.QuantityAsync(product.Id, "A-01"), await world.QuantityAsync(product.Id, "A-02")));
    }

    [Fact]
    public async Task A_movement_is_reversed_once_and_a_reversal_never()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var entry = await world.ReceiveAsync(product.Id, "A-01", 5);
        var first = await world.ReverseAsync(entry.MovementId, "Hata");

        var second = await world.ReverseAsync(entry.MovementId, "Hata");
        var ofReversal = await world.ReverseAsync(first.Posted!.MovementId, "Hata");
        var noReason = await world.ReverseAsync(entry.MovementId, " ");
        var unknown = await world.ReverseAsync(Guid.NewGuid(), "Hata");

        Assert.Equal(StockPosting.AlreadyReversedMessage, second.Failure!.Message);
        Assert.Equal(StockPosting.ReversalOfReversalMessage, ofReversal.Failure!.Message);
        Assert.Equal("reason", noReason.Failure!.Field);
        Assert.Equal(PostingFailureCode.NotFound, unknown.Failure!.Code);
    }

    [Fact]
    public async Task Goods_that_moved_on_cannot_be_reversed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var entry = await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 4, world.Bin("A-01").Id)]));
        var movements = await world.MovementCountAsync();

        var outcome = await world.ReverseAsync(entry.MovementId, "Hata");

        Assert.Equal((PostingFailureCode.InsufficientStock, 1m), (outcome.Failure!.Code, outcome.Failure.Available!.Value));
        Assert.StartsWith("Geri alınamıyor: A-01 rafında yeterli mal yok", outcome.Failure.Message, StringComparison.Ordinal);
        Assert.Equal(1m, await world.QuantityAsync(product.Id, "A-01"));
        Assert.Equal(movements, await world.MovementCountAsync());
    }

    [Fact]
    public async Task Reversing_needs_operate_access_at_the_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var entry = await world.ReceiveAsync(product.Id, "A-01", 5);
        var (viewer, client) = await InventoryTestData.UserAsync(factory, world.Admin, "ters.goren", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        client.Dispose();

        var outcome = await world.ReverseAsync(entry.MovementId, "Hata", new PostingActor(viewer.Id));

        Assert.Equal(PostingFailureCode.Forbidden, outcome.Failure!.Code);
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task Only_one_reversal_can_exist_even_written_by_hand()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var entry = await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReverseAsync(entry.MovementId, "Hata");

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reversal = await db.StockMovements.AsNoTracking().SingleAsync(m => m.ReversesMovementId == entry.MovementId, Ct);
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, ReversesMovementId, CreatedAt) VALUES ({Guid.NewGuid()}, {reversal.CompanyId}, 15, 0, {Guid.Empty}, {entry.MovementId}, SYSDATETIMEOFFSET())",
            Ct));

        Assert.Equal(2601, error.Number);
    }

    [Fact]
    public async Task Two_reversals_of_one_movement_at_once_post_one_and_tell_the_other_it_is_done()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < 20; round++)
        {
            var product = await world.BearingAsync();
            var entry = await world.ReceiveAsync(product.Id, "A-01", 5);

            var outcomes = await StartLine.RunAsync(2, _ => world.ReverseAsync(entry.MovementId, "Yanlış giriş"));

            Assert.Single(outcomes, o => o.Succeeded);
            var loser = Assert.Single(outcomes, o => !o.Succeeded).Failure!;
            Assert.Equal(StockPosting.AlreadyReversedMessage, loser.Message);
            Assert.Equal(0m, await world.QuantityAsync(product.Id, "A-01"));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task A_reversal_that_comes_up_short_on_a_balance_it_also_fills_says_so()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var grease = await world.GreaseAsync();
        var shelf = world.Bin("A-01").Id;
        await world.PostedAsync(new PostingRequest(
            MovementKind.CountAdjustment, [new PostingLine(grease.Id, 1, To: new StockTarget(shelf))], Reason: "Sayım fazlası"));

        // One count takes the 1 off the shelf and finds 2 there: both lines land on the same balance (today, no supplier).
        var count = await world.PostedAsync(new PostingRequest(
            MovementKind.CountAdjustment, [StockWorld.Out(grease.Id, 1, shelf), new PostingLine(grease.Id, 2, To: new StockTarget(shelf))], Reason: "Sayım"));
        Assert.Single(count.Lines.Select(l => l.BatchId).Distinct());
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(grease.Id, 2, shelf)]));

        var reversed = await world.ReverseAsync(count.MovementId, "Sayım hatası");

        Assert.Equal(PostingFailureCode.InsufficientStock, reversed.Failure?.Code);
        Assert.StartsWith("Geri alınamıyor: A-01 rafında yeterli mal yok (0 var", reversed.Failure!.Message, StringComparison.Ordinal);
        Assert.Equal(0m, await world.QuantityAsync(grease.Id, "A-01"));
    }
}
