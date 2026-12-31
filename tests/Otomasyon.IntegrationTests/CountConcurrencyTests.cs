using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Counts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counts under real SQL Server concurrency (issue 12, ADR 0010). Every scenario runs 20 rounds; the runners start
/// together at an async barrier. After every round the ledger and the balances agree, no balance is negative, the shelf
/// carries at most one lock and a count is approved at most once.
/// </summary>
public sealed class CountConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<T> DbAsync<T>(Func<InventoryDbContext, Task<T>> read)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await read(scope.ServiceProvider.GetRequiredService<InventoryDbContext>());
    }

    private Task<Guid?> LockAsync(StockWorld world, string bin) =>
        DbAsync(db => db.Bins.AsNoTracking().Where(b => b.Id == world.Bin(bin).Id).Select(b => b.CountLockId).SingleAsync(Ct));

    private Task<int> OpenCountsAsync(StockWorld world, string bin) =>
        DbAsync(db => db.CountSessions.CountAsync(c => c.BinId == world.Bin(bin).Id && (c.Status == CountStatus.Counting || c.Status == CountStatus.PendingApproval), Ct));

    private Task<int> CountMovementsAsync(Guid id) =>
        DbAsync(db => db.StockMovements.CountAsync(m => m.DocumentKind == DocumentKind.CountSession && m.DocumentId == id, Ct));

    private async Task AssertSoundAsync(StockWorld world, Guid productId)
    {
        await world.AssertLedgerMatchesBalancesAsync(productId);
        Assert.All(await world.QuantsAsync(productId), q => Assert.True(q.Quantity >= 0));
        Assert.True(await OpenCountsAsync(world, "AA01") <= 1);
    }

    /// <summary>A count of AA01 that counted this much of the grease, waiting for approval, and the request that approves it.</summary>
    private static async Task<(Guid Id, ApproveCountRequest Approval)> PendingAsync(StockWorld world, Guid productId, decimal counted)
    {
        var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(productId, counted));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.SubmittedAsync(count.Header.Id)).Status);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        return (count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(count.Header.Id)).Stamp, reason.Id));
    }

    [Fact]
    public async Task A_Sixteen_starts_on_one_shelf_open_one_count_and_one_lock()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        for (var round = 0; round < Rounds; round++)
        {
            var answers = await StartLine.RunAsync(16, _ => world.Admin.StartCountAsync(world.Bin("AA01").Id));

            Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.Created));
            Assert.Equal(15, answers.Count(a => a.StatusCode == HttpStatusCode.Conflict));
            var winner = await CountTestData.ReadAsync<CountDetail>(answers.Single(a => a.StatusCode == HttpStatusCode.Created));
            Assert.Equal(winner.Header.Id, await LockAsync(world, "AA01"));
            await AssertSoundAsync(world, grease.Id);
            Assert.Equal(HttpStatusCode.OK, (await world.Admin.CancelCountAsync(winner.Header.Id)).StatusCode);
            foreach (var answer in answers)
            {
                answer.Dispose();
            }
        }
        Assert.Empty(watch.Lost);
    }

    [Fact]
    public async Task B_A_start_racing_sixteen_sales_either_stops_a_sale_or_counts_after_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var grease = await world.GreaseAsync();
        const int Sellers = 16;
        const int MaxSalesEach = 40;
        var refusedInAll = 0;
        for (var round = 0; round < Rounds; round++)
        {
            if (await world.QuantityAsync(grease.Id, "AA01") < Sellers * (MaxSalesEach + 1))
            {
                await world.ReceiveAsync(grease.Id, "AA01", Sellers * (MaxSalesEach + 1));
            }

            var before = await world.QuantityAsync(grease.Id, "AA01");
            var started = new TaskCompletionSource<(Guid Id, decimal OnShelf)>(TaskCreationOptions.RunContinuationsAsynchronously);
            var sales = await StartLine.RunAsync<List<PostingOutcome>>(Sellers + 1, async i =>
            {
                if (i == 0)
                {
                    using var response = await world.Admin.StartCountAsync(world.Bin("AA01").Id);
                    Assert.Equal(HttpStatusCode.Created, response.StatusCode);
                    var id = (await CountTestData.ReadAsync<CountDetail>(response)).Header.Id;

                    // Read the moment the start answered: nothing may leave the shelf after this.
                    started.SetResult((id, await world.QuantityAsync(grease.Id, "AA01")));
                    return [];
                }

                // Each seller keeps selling until the start has answered, then sells once more; that last sale must be refused.
                var mine = new List<PostingOutcome>();
                while (!started.Task.IsCompleted && mine.Count < MaxSalesEach)
                {
                    mine.Add(await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(grease.Id, 1, world.Bin("AA01").Id)])));
                }

                await started.Task;
                mine.Add(await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(grease.Id, 1, world.Bin("AA01").Id)])));
                return mine;
            });

            var (countId, onShelfAtStart) = await started.Task;
            var outcomes = sales.SelectMany(s => s).ToList();
            Assert.All(outcomes.Where(o => !o.Succeeded), o => Assert.Equal(CountLockPolicy.ExitMessage, o.Failure!.Message));
            Assert.All(sales.Skip(1), s => Assert.False(s[^1].Succeeded, "A sale after the start answered went through."));
            refusedInAll += outcomes.Count(o => !o.Succeeded);
            var after = await world.QuantityAsync(grease.Id, "AA01");
            Assert.Equal(before - outcomes.Count(o => o.Succeeded), after);
            Assert.Equal(onShelfAtStart, after);

            // No sale from the shelf was written after the count was: the start's row comes after its update of the shelf
            // waited for every sale that held it.
            var countCreated = await DbAsync(db => db.CountSessions.Where(c => c.Id == countId).Select(c => c.CreatedAt).SingleAsync(Ct));
            var lateSales = await DbAsync(db => db.StockMovements.CountAsync(
                m => m.Kind == MovementKind.Sale && m.CreatedAt > countCreated && m.Lines.Any(l => l.FromBinId == world.Bin("AA01").Id), Ct));
            Assert.Equal(0, lateSales);
            await AssertSoundAsync(world, grease.Id);

            // What the count sees is what the shelf holds once it is locked: counting that closes it without a difference.
            await world.Admin.CountedAsync(countId, CountTestData.Pile(grease.Id, after));
            Assert.Equal(CountStatus.Approved, (await world.Admin.SubmittedAsync(countId)).Status);
            Assert.Null(await LockAsync(world, "AA01"));
        }

        // The race was really run: sales were refused by the lock, not only allowed before it.
        Assert.True(refusedInAll >= Rounds * Sellers, $"Only {refusedInAll} sales were refused.");
        Assert.Empty(watch.Lost);
    }

    [Fact]
    public async Task C_An_approval_racing_sales_and_entries_writes_once_and_they_go_through_only_after_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 500);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await world.QuantityAsync(grease.Id, "AA01");
            var (id, approval) = await PendingAsync(world, grease.Id, before - 3);
            ApproveCountResult? approved = null;
            var outcomes = await StartLine.RunAsync(33, async i =>
            {
                if (i == 0)
                {
                    approved = await world.Admin.ApprovedAsync(id, approval);
                    return null;
                }

                return await world.PostAsync(i % 2 == 0
                    ? new PostingRequest(MovementKind.Sale, [StockWorld.Out(grease.Id, 1, world.Bin("AA01").Id)])
                    : new PostingRequest(MovementKind.Receipt, [new PostingLine(grease.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought())]));
            });

            var posted = outcomes.OfType<PostingOutcome>().ToList();
            Assert.All(posted.Where(o => !o.Succeeded), o => Assert.Contains(o.Failure!.Message, new[] { CountLockPolicy.ExitMessage, CountLockPolicy.EntryMessage }));
            var sold = Enumerable.Range(1, 32).Count(i => i % 2 == 0 && outcomes[i]!.Succeeded);
            var received = Enumerable.Range(1, 32).Count(i => i % 2 == 1 && outcomes[i]!.Succeeded);
            Assert.Equal((false, 1), (approved!.AlreadyPosted, approved.ShortageCount));
            Assert.Equal(before - 3 - sold + received, await world.QuantityAsync(grease.Id, "AA01"));
            Assert.Equal(1, await CountMovementsAsync(id));
            Assert.Null(await LockAsync(world, "AA01"));
            await AssertSoundAsync(world, grease.Id);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task D_Two_approvals_at_once_write_one_movement(bool sameKey)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 500);
        for (var round = 0; round < Rounds; round++)
        {
            var before = await world.QuantityAsync(grease.Id, "AA01");
            var (id, approval) = await PendingAsync(world, grease.Id, before - 2);

            var answers = await StartLine.RunAsync(2, i => world.Admin.ApproveCountAsync(id,
                sameKey || i == 0 ? approval : approval with { IdempotencyKey = StockOperationTestData.NewKey() }));

            var statuses = answers.Select(a => a.StatusCode).Order().ToList();
            Assert.True(sameKey ? statuses.All(s => s == HttpStatusCode.OK) : statuses.SequenceEqual([HttpStatusCode.OK, HttpStatusCode.Conflict]),
                string.Join(", ", await Task.WhenAll(answers.Select(async a => $"{(int)a.StatusCode} {await a.Content.ReadAsStringAsync(Ct)}"))));
            if (!sameKey)
            {
                Assert.Equal((HttpStatusCode.Conflict, CountRules.ApprovedElsewhereMessage),
                    await CountTestData.RefusedAsync(answers.Single(a => a.StatusCode == HttpStatusCode.Conflict)));
            }

            Assert.Equal(1, await CountMovementsAsync(id));
            Assert.Equal(before - 2, await world.QuantityAsync(grease.Id, "AA01"));
            Assert.Null(await LockAsync(world, "AA01"));
            await AssertSoundAsync(world, grease.Id);
            foreach (var answer in answers)
            {
                answer.Dispose();
            }
        }
    }

    [Fact]
    public async Task E_An_approval_and_a_cancel_at_once_one_wins_and_the_lock_goes_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 500);
        var approvedRounds = 0;
        for (var round = 0; round < Rounds; round++)
        {
            var before = await world.QuantityAsync(grease.Id, "AA01");
            var (id, approval) = await PendingAsync(world, grease.Id, before - 1);

            var answers = await StartLine.RunAsync(2, i => i == 0 ? world.Admin.ApproveCountAsync(id, approval) : world.Admin.CancelCountAsync(id, "vazgeçildi"));

            var status = (await world.Admin.CountAsync(id)).Header.Status;
            Assert.Equal(1, answers.Count(a => a.StatusCode == HttpStatusCode.OK));
            // The loser is told what the winner did (review 12, M-4).
            Assert.Equal((HttpStatusCode.Conflict, CountRules.MovedOnMessage(status)), await CountTestData.RefusedAsync(answers.Single(a => a.StatusCode != HttpStatusCode.OK)));
            Assert.Equal(status == CountStatus.Approved ? 0 : 1, Array.FindIndex(answers, a => a.StatusCode == HttpStatusCode.OK));
            Assert.Equal(status == CountStatus.Approved ? before - 1 : before, await world.QuantityAsync(grease.Id, "AA01"));
            Assert.Equal(status == CountStatus.Approved ? 1 : 0, await CountMovementsAsync(id));
            Assert.Null(await LockAsync(world, "AA01"));
            await AssertSoundAsync(world, grease.Id);
            approvedRounds += status == CountStatus.Approved ? 1 : 0;
            foreach (var answer in answers)
            {
                answer.Dispose();
            }
        }

        Assert.InRange(approvedRounds, 0, Rounds);
        Assert.Empty(watch.Lost);
    }

    [Fact]
    public async Task F_Lines_added_while_another_counter_finishes_are_all_in_or_refused_never_half()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        using var watch = await DeadlockWatch.StartAsync(world);
        var grease = await world.GreaseAsync();
        var counter = await world.OperatorAsync(CountTestData.Counter);
        await world.ReceiveAsync(grease.Id, "AA01", 100);
        for (var round = 0; round < Rounds; round++)
        {
            var count = await world.Admin.StartedAsync(world.Bin("AA01").Id);
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(grease.Id, 100));
            var batches = Enumerable.Range(0, 16).Select(_ => new[] { CountTestData.Pile(grease.Id, 1), CountTestData.Pile(grease.Id, 2) }).ToList();

            var answers = await StartLine.RunAsync(17, i => i == 0
                ? world.Admin.SubmitCountAsync(count.Header.Id)
                : counter.AddCountLinesAsync(count.Header.Id, batches[i - 1]));

            Assert.Equal(HttpStatusCode.OK, answers[0].StatusCode);
            var submitted = await CountTestData.ReadAsync<SubmitCountResult>(answers[0]);
            var added = Enumerable.Range(1, 16).Where(i => answers[i].StatusCode == HttpStatusCode.OK).ToList();
            Assert.All(Enumerable.Range(1, 16).Where(i => answers[i].StatusCode != HttpStatusCode.OK),
                i => Assert.Equal(HttpStatusCode.Conflict, answers[i].StatusCode));
            var lines = (await world.Admin.CountAsync(count.Header.Id)).Lines.Select(l => l.LineId).ToHashSet();
            Assert.Equal(1 + (2 * added.Count), lines.Count);
            Assert.All(added, i => Assert.True(batches[i - 1].All(l => lines.Contains(l.LineId))));

            // Every line that got in was counted in the finish: the count differs exactly by them.
            Assert.Equal(added.Count == 0 ? CountStatus.Approved : CountStatus.PendingApproval, submitted.Status);
            if (submitted.Status == CountStatus.PendingApproval)
            {
                Assert.Equal(3m * added.Count, (await world.Admin.ReviewAsync(count.Header.Id)).Rows.Sum(r => r.Difference));
                Assert.Equal(HttpStatusCode.OK, (await world.Admin.CancelCountAsync(count.Header.Id)).StatusCode);
            }

            await AssertSoundAsync(world, grease.Id);
            foreach (var answer in answers)
            {
                answer.Dispose();
            }
        }
        Assert.Empty(watch.Lost);
    }
}
