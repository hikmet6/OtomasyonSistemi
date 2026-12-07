using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The posting under real SQL Server concurrency (issue 10, ADR 0007). Every scenario runs at least 20 rounds; the
/// runners start together at an async barrier, so the races happen without sleeps. No exception may escape: an
/// exception in a runner fails the test. After every round the ledger and the balances must agree key by key.
/// </summary>
public sealed class StockConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_Sixteen_exits_of_one_from_a_balance_of_five_leave_exactly_zero()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);

            var outcomes = await StartLine.RunAsync(16, _ =>
                world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)])));

            Assert.Equal(5, outcomes.Count(o => o.Succeeded));
            Assert.Equal(11, outcomes.Count(o => o.Failure?.Code == PostingFailureCode.InsufficientStock));
            Assert.Equal(0m, await world.QuantityAsync(product.Id, "A-01"));
            Assert.Equal(5, (await world.LinesAsync(product.Id)).Count(l => l.FromBinId is not null));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task B_Two_postings_taking_two_balances_in_opposite_order_both_go_through()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var first = await world.BearingAsync();
        var second = await world.BearingAsync();
        await world.ReceiveAsync(first.Id, "A-01", 1000);
        await world.ReceiveAsync(second.Id, "A-02", 1000);
        var forward = new PostingRequest(MovementKind.Sale,
            [StockWorld.Out(first.Id, 1, world.Bin("A-01").Id), StockWorld.Out(second.Id, 1, world.Bin("A-02").Id)]);
        var backward = new PostingRequest(MovementKind.Sale,
            [StockWorld.Out(second.Id, 1, world.Bin("A-02").Id), StockWorld.Out(first.Id, 1, world.Bin("A-01").Id)]);

        for (var round = 0; round < Rounds; round++)
        {
            var outcomes = await StartLine.RunAsync(4, i => world.PostAsync(i % 2 == 0 ? forward : backward));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
        }

        Assert.Equal(1000m - (Rounds * 4), await world.QuantityAsync(first.Id, "A-01"));
        Assert.Equal(1000m - (Rounds * 4), await world.QuantityAsync(second.Id, "A-02"));
        await world.AssertLedgerMatchesBalancesAsync(first.Id);
        await world.AssertLedgerMatchesBalancesAsync(second.Id);
    }

    [Fact]
    public async Task C_Sixteen_entries_into_one_new_balance_make_one_row_with_the_whole_sum()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();

            var outcomes = await StartLine.RunAsync(16, i => world.PostAsync(new PostingRequest(MovementKind.Receipt,
                [new PostingLine(product.Id, i + 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought(new DateOnly(2026, 5, 5)))])));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            var quant = Assert.Single(await world.QuantsAsync(product.Id));
            Assert.Equal(16m * 17 / 2, quant.Quantity);
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task D_Ten_picked_exits_over_three_balances_stay_consistent()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 3, new DateOnly(2026, 1, 1));
            await world.ReceiveAsync(product.Id, "A-02", 4, new DateOnly(2026, 2, 1));
            await world.ReceiveAsync(product.Id, "A-03", 5, new DateOnly(2026, 3, 1), world.Open);

            var outcomes = await StartLine.RunAsync(10, _ =>
                world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, branchId: world.Branch.Id)])));

            var quants = await world.QuantsAsync(product.Id);
            var taken = (await world.LinesAsync(product.Id)).Where(l => l.FromBinId is not null).Sum(l => l.Quantity);
            Assert.All(quants, q => Assert.True(q.Quantity >= 0));
            Assert.All(outcomes.Where(o => !o.Succeeded), o => Assert.Equal(PostingFailureCode.InsufficientStock, o.Failure!.Code));
            Assert.Equal(outcomes.Count(o => o.Succeeded) * 2m, taken);
            Assert.Equal(12m - taken, quants.Sum(q => q.Quantity));
            Assert.Equal(6, outcomes.Count(o => o.Succeeded));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task E_A_bin_made_inactive_while_goods_come_in_never_ends_inactive_with_stock()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        for (var round = 0; round < Rounds; round++)
        {
            var code = $"E-{round:00}";
            var bin = await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, code);
            var product = await world.BearingAsync();
            var entry = new PostingRequest(MovementKind.Receipt, [new PostingLine(product.Id, 2, To: new StockTarget(bin.Id), Batch: world.Bought())]);

            var results = await StartLine.RunAsync(2, async i =>
            {
                if (i == 0)
                {
                    return (await world.PostAsync(entry)).Succeeded ? HttpStatusCode.OK : HttpStatusCode.BadRequest;
                }

                using var response = await InventoryTestData.PutBinAsync(world.Admin, bin.Id, code, null, isActive: false);
                return response.StatusCode;
            });

            var active = await BinIsActiveAsync(bin.Id);
            var stock = await StockInBinAsync(bin.Id);
            Assert.False(!active && stock > 0, $"Round {round}: the bin ended inactive with {stock} in it.");
            Assert.Equal(active, results[1] == HttpStatusCode.BadRequest);
            Assert.Equal(stock > 0, results[0] == HttpStatusCode.OK);
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task E_A_bin_made_inactive_while_goods_go_out_never_ends_inactive_with_stock()
    {
        var world = await StockWorld.CreateAsync(factory, true);
        for (var round = 0; round < Rounds; round++)
        {
            var code = $"X-{round:00}";
            var bin = await InventoryTestData.CreateBinAsync(world.Admin, world.Branch.Id, code);
            var product = await world.BearingAsync();
            await world.PostedAsync(new PostingRequest(MovementKind.Receipt, [new PostingLine(product.Id, 2, To: new StockTarget(bin.Id), Batch: world.Bought())]));

            await StartLine.RunAsync(2, async i =>
            {
                if (i == 0)
                {
                    return (await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, bin.Id)]))).Succeeded;
                }

                using var response = await InventoryTestData.PutBinAsync(world.Admin, bin.Id, code, null, isActive: false);
                return response.IsSuccessStatusCode;
            });

            Assert.False(!await BinIsActiveAsync(bin.Id) && await StockInBinAsync(bin.Id) > 0, $"Round {round}: the bin ended inactive with stock in it.");
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task F_Two_entries_of_the_same_goods_into_two_bins_open_one_batch()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var supplier = await world.Admin.CreatePartyAsync(isSupplier: true);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();

            var outcomes = await StartLine.RunAsync(2, i => world.PostAsync(new PostingRequest(MovementKind.Receipt,
            [
                new PostingLine(product.Id, 3, To: new StockTarget(world.Bin(i == 0 ? "A-01" : "A-02").Id),
                    Batch: new NewBatch(new DateOnly(2026, 4, 4), "LOT-1", supplier.Id)),
            ])));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, o.Failure?.Message));
            var quants = await world.QuantsAsync(product.Id);
            Assert.Equal(2, quants.Count);
            Assert.Single(quants.Select(q => q.BatchId).Distinct());
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task G_Sixteen_picked_exits_over_sixteen_balances_of_one_all_go_through()
    {
        var shelves = Enumerable.Range(1, 16).Select(i => $"P-{i:00}").ToArray();
        var world = await StockWorld.CreateAsync(factory, true, shelves);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.PostedAsync(new PostingRequest(
                MovementKind.Receipt,
                [.. shelves.Select(s => new PostingLine(product.Id, 1, To: new StockTarget(world.Bin(s).Id), Batch: world.Bought(new DateOnly(2026, 1, 1))))]));

            // Every racer aims at the same first balance; one that loses picks again while stock is left instead of answering "busy".
            var outcomes = await StartLine.RunAsync(16, _ =>
                world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: world.Branch.Id)])));

            Assert.All(outcomes, o => Assert.True(o.Succeeded, $"round {round}: {o.Failure}"));
            Assert.All(await world.QuantsAsync(product.Id), q => Assert.Equal(0m, q.Quantity));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task H_A_reversal_racing_an_exit_and_another_reversal_lets_exactly_one_through()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            var entry = await world.ReceiveAsync(product.Id, "A-01", 5);

            var outcomes = await StartLine.RunAsync(3, i => i == 0
                ? world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 5, branchId: world.Branch.Id)]))
                : world.ReverseAsync(entry.MovementId, "Yanlış giriş"));

            Assert.Single(outcomes, o => o.Succeeded);
            Assert.All(outcomes.Where(o => !o.Succeeded), o => Assert.True(
                o.Failure!.Code == PostingFailureCode.InsufficientStock || o.Failure.Message == StockPosting.AlreadyReversedMessage, o.Failure.ToString()));
            Assert.Equal(0m, await world.QuantityAsync(product.Id, "A-01"));
            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    [Fact]
    public async Task I_A_mixed_workload_keeps_the_ledger_and_the_balances_equal()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");
        var product = await world.BearingAsync();
        var reservation = new DocumentRef(DocumentKind.Reservation, Guid.NewGuid());
        await world.ReceiveAsync(product.Id, "A-01", 50, new DateOnly(2026, 1, 1), world.Open);
        await world.ReceiveAsync(product.Id, "A-02", 50, new DateOnly(2026, 2, 1), world.Boxed);
        await world.ReceiveAsync(product.Id, "A-03", 50, new DateOnly(2026, 3, 1));
        var posted = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        var bins = new[] { "A-01", "A-02", "A-03" };

        for (var round = 0; round < Rounds; round++)
        {
            var known = posted.ToArray();
            await StartLine.RunAsync(12, async i =>
            {
                var random = new Random((round * 100) + i);
                var a = world.Bin(bins[random.Next(3)]).Id;
                var b = world.Bin(bins[random.Next(3)]).Id;
                var outcome = (i % 8) switch
                {
                    0 => await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, random.Next(1, 4), branchId: world.Branch.Id)])),
                    1 => await world.PostAsync(new PostingRequest(MovementKind.Move,
                        [new PostingLine(product.Id, random.Next(1, 4), From: new StockSource(BinId: a), To: new StockTarget(a == b ? world.Area(BinKind.Incoming).Id : b))])),
                    2 => await world.PostAsync(new PostingRequest(MovementKind.ConditionChange,
                        [new PostingLine(product.Id, random.Next(1, 3), From: new StockSource(BinId: a, ConditionId: world.Boxed), To: new StockTarget(a, world.Open))])),
                    3 => await world.PostAsync(new PostingRequest(MovementKind.Reserve,
                        [new PostingLine(product.Id, random.Next(1, 3), From: new StockSource(world.Branch.Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, null, reservation))])),
                    4 => await world.PostAsync(new PostingRequest(MovementKind.Unreserve,
                        [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id, Document: reservation), To: new StockTarget(a))])),
                    5 => await world.PostAsync(new PostingRequest(MovementKind.MarkDamaged,
                        [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))])),
                    6 => await world.PostAsync(new PostingRequest(MovementKind.Receipt,
                        [new PostingLine(product.Id, random.Next(1, 5), To: new StockTarget(a), Batch: world.Bought(new DateOnly(2026, 4, 1)))])),
                    _ => known.Length == 0
                        ? await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, a)]))
                        : await world.ReverseAsync(known[random.Next(known.Length)], "Düzeltme"),
                };

                if (outcome.Succeeded)
                {
                    posted.Add(outcome.Posted!.MovementId);
                }
                else
                {
                    Assert.NotEqual(PostingFailureCode.Conflict, outcome.Failure!.Code);
                }

                return outcome.Succeeded;
            });

            await world.AssertLedgerMatchesBalancesAsync(product.Id);
        }
    }

    private async Task<bool> BinIsActiveAsync(Guid binId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Bins.Where(b => b.Id == binId).Select(b => b.IsActive).SingleAsync(Ct);
    }

    private async Task<decimal> StockInBinAsync(Guid binId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants.Where(q => q.BinId == binId).SumAsync(q => q.Quantity, Ct);
    }
}
