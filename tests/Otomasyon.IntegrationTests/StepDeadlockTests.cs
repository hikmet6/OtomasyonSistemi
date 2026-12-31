using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The count and receipt steps that write no movement when SQL Server ends them for a deadlock (SOLID-10 B-bug-4): the step runs
/// again and answers as if nothing had happened, written once; when it loses every time it says the stock is changing, and has
/// written nothing. The lock order keeps these deadlocks away (ADR 0010, 0015); here they are made. The windows of a shelf and of
/// a storage condition do the same, with a message of their own.
/// </summary>
public sealed class StepDeadlockTests(DeadlockApiFactory factory) : IClassFixture<DeadlockApiFactory>
{
    /// <summary>The command that loses (late in the step, so that there is something to roll back), the request, and what must stand once it went through.</summary>
    private sealed record Step(string Verb, string Table, Func<Task<HttpResponseMessage>> SendAsync, Func<Task> StandsAsync)
    {
        /// <summary>What it says when it lost every time.</summary>
        public string Busy { get; init; } = StockPosting.BusyMessage;
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static TheoryData<string> Steps =>
    [
        "count start", "count lines", "count line changed", "count line deleted", "count finished with a difference", "count finished without one",
        "count approved without a movement", "count sent back", "count cancelled",
        "receipt line", "receipt line changed", "receipt line deleted", "receipt controlled, nothing came", "receipt cancelled, nothing came", "shortage accepted",
        "receipt opened", "receipt header changed", "receipt cancelled before its control",
        "shelf changed", "shelf made passive", "shelf added", "shelf deleted", "shelf list added", "condition added", "condition made the default",
    ];

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_step_that_loses_a_deadlock_runs_again_and_is_written_once(string name)
    {
        var step = await StepAsync(name);
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, times: 1);

        using var answer = await step.SendAsync();

        Assert.Equal(1, factory.Deadlocks.Made);
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        await step.StandsAsync();
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_step_that_loses_every_time_says_it_is_busy_and_goes_through_when_sent_again(string name)
    {
        var step = await StepAsync(name);
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, times: int.MaxValue);

        using (var busy = await step.SendAsync())
        {
            factory.Deadlocks.Disarm();
            var problem = await StockOperationTestData.ProblemAsync(busy);
            var said = problem.TryGetProperty("detail", out var detail) ? detail : problem.GetProperty("title"); // the writers of the definitions say it there
            Assert.Equal((HttpStatusCode.Conflict, step.Busy), (busy.StatusCode, said.GetString()));
            Assert.Equal(StockPosting.MaxAttempts, factory.Deadlocks.Made);
        }

        using var answer = await step.SendAsync();
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        await step.StandsAsync();
    }

    private async Task<Step> StepAsync(string name)
    {
        factory.Deadlocks.Disarm();
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        return name.Split(' ')[0] switch
        {
            "count" => await CountStepAsync(name, world, product),
            "shelf" => ShelfStep(name, world),
            "condition" => await ConditionStepAsync(name, world),
            _ => await ReceiptStepAsync(name, world, product),
        };
    }

    private static Step ShelfStep(string name, StockWorld world)
    {
        const string busy = "Raf şu an değişiyor, tekrar deneyin.";
        var bins = $"/api/branches/{world.Branch.Id}/bins";
        switch (name)
        {
            case "shelf added":
                return new("INSERT", "Bins", () => world.Admin.PostAsJsonAsync(bins, new CreateBinRequest("AA02", "Yeni"), Ct), () => ShelvesAsync("AA01", "AA02")) { Busy = busy };
            case "shelf list added":
                return new("INSERT", "Bins", () => world.Admin.PostAsJsonAsync($"{bins}/batch", new BinBatchRequest(["AA01", "AA02", "AA03"], DryRun: false), Ct),
                    () => ShelvesAsync("AA01", "AA02", "AA03")) { Busy = busy };
            case "shelf deleted":
                return new("DELETE", "Bins", () => world.Admin.DeleteAsync($"/api/bins/{world.Bin("AA01").Id}", Ct), () => ShelvesAsync()) { Busy = busy };
        }

        var passive = name == "shelf made passive";
        var shelf = world.Bin("AA01");
        var request = new UpdateBinRequest("AA01", "Kapının yanı", !passive);
        return new(
            "UPDATE",
            passive ? "CountTasks" : "Bins",
            () => world.Admin.PutAsJsonAsync($"/api/bins/{shelf.Id}", request, Ct),
            async () => Assert.Equal(("Kapının yanı", !passive), await world.InventoryAsync(async db =>
            {
                var stored = await db.Bins.AsNoTracking().SingleAsync(b => b.Id == shelf.Id, Ct);
                return (stored.Note, stored.IsActive);
            })))
        {
            Busy = busy,
        };

        async Task ShelvesAsync(params string[] codes) =>
            Assert.Equal(codes, await world.InventoryAsync(db => db.Bins.Where(b => b.BranchId == world.Branch.Id && b.Kind == BinKind.Shelf)
                .OrderBy(b => b.Code).Select(b => b.Code).ToListAsync(Ct)));
    }

    private static async Task<Step> ConditionStepAsync(string name, StockWorld world)
    {
        const string busy = "Muhafaza durumu şu an değişiyor, tekrar deneyin.";
        const string url = "/api/stock/conditions";
        var title = $"Durum {Guid.NewGuid():N}"[..20];
        if (name == "condition added")
        {
            return new("INSERT", "StorageConditions", () => world.Admin.PostAsJsonAsync(url, new SaveStorageConditionRequest(title, 50), Ct), async () =>
                Assert.Equal(1, await world.InventoryAsync(db => db.StorageConditions.CountAsync(c => c.Name == title, Ct))))
            {
                Busy = busy,
            };
        }

        var made = await world.Admin.PostAsync<StorageConditionInfo>(url, new SaveStorageConditionRequest(title, 50));
        return new("UPDATE", "StorageConditions",
            () => world.Admin.PutAsJsonAsync($"{url}/{made.Id}", new SaveStorageConditionRequest(title, 50, IsDefault: true), Ct),
            async () => Assert.Equal([made.Id], await world.InventoryAsync(db => db.StorageConditions.Where(c => c.IsDefault).Select(c => c.Id).ToListAsync(Ct))))
        {
            Busy = busy,
        };
    }

    private static async Task<Step> CountStepAsync(string name, StockWorld world, Guid product)
    {
        var admin = world.Admin;
        var bin = world.Bin("AA01").Id;
        await world.ReceiveAsync(product, "AA01", 5);
        if (name == "count start")
        {
            var key = StockOperationTestData.NewKey();
            return new("INSERT", "CountSessions", () => admin.StartCountAsync(bin, key), async () =>
                Assert.Equal((await world.InventoryAsync(db => db.CountSessions.SingleAsync(c => c.BinId == bin, Ct))).Id, await LockAsync(world)));
        }

        var id = (await admin.StartedAsync(bin)).Header.Id;
        if (name == "count lines")
        {
            CountLineInput[] piles = [CountTestData.Pile(product, 1), CountTestData.Pile(product, 2)];
            return new("INSERT", "CountLines", () => admin.AddCountLinesAsync(id, piles), () => LinesAsync(1, 2));
        }

        var pile = CountTestData.Pile(product, name is "count finished with a difference" or "count sent back" ? 3 : 5);
        await admin.CountedAsync(id, pile);
        switch (name)
        {
            case "count line changed":
                return new("UPDATE", "CountLines",
                    () => admin.PutAsJsonAsync($"/api/counts/{id}/lines/{pile.LineId}", new ChangeCountLineRequest(4), Ct), () => LinesAsync(4));
            case "count line deleted":
                return new("DELETE", "CountLines", () => admin.DeleteAsync($"/api/counts/{id}/lines/{pile.LineId}", Ct), () => LinesAsync());
            case "count finished with a difference":
                return new("INSERT", "Notifications", () => admin.SubmitCountAsync(id), async () =>
                {
                    await StateAsync(CountStatus.PendingApproval, locked: true, results: 0);
                    Assert.Equal(1, await NotificationsAsync(world, id));
                });
            case "count finished without one":
                return new("UPDATE", "CountTasks", () => admin.SubmitCountAsync(id), () => StateAsync(CountStatus.Approved, locked: false, results: 1));
            case "count cancelled":
                return new("UPDATE", "Bins", () => admin.CancelCountAsync(id), () => StateAsync(CountStatus.Cancelled, locked: false, results: 0));
            case "count sent back":
                await admin.SubmittedAsync(id);
                return new("UPDATE", "Bins", () => admin.ReturnCountAsync(id, "Yeniden say"), () => StateAsync(CountStatus.Counting, locked: true, results: 0));
            default:
                // The shelf comes to hold what was counted before the difference is approved.
                await HoldsAsync(4);
                Assert.Equal(CountStatus.PendingApproval, (await admin.SubmittedAsync(id)).Status);
                await HoldsAsync(5);
                var reason = await admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
                var approval = new ApproveCountRequest(StockOperationTestData.NewKey(), (await admin.ReviewAsync(id)).Stamp, reason.Id);
                return new("UPDATE", "CountTasks", () => admin.ApproveCountAsync(id, approval), async () =>
                {
                    await StateAsync(CountStatus.Approved, locked: false, results: 1);
                    Assert.False(await world.InventoryAsync(db => db.StockMovements.AnyAsync(m => m.DocumentId == id, Ct)));
                });
        }

        Task<int> HoldsAsync(decimal quantity) =>
            world.InventoryAsync(db => db.StockQuants.Where(q => q.BinId == bin).ExecuteUpdateAsync(s => s.SetProperty(q => q.Quantity, quantity), Ct));

        async Task LinesAsync(params decimal[] quantities) =>
            Assert.Equal(quantities, (await admin.CountAsync(id)).Lines.Select(l => l.Quantity).Order());

        async Task StateAsync(CountStatus status, bool locked, int results)
        {
            Assert.Equal(status, (await admin.CountAsync(id)).Header.Status);
            Assert.Equal(locked ? id : null, await LockAsync(world));
            Assert.Equal(results, await world.InventoryAsync(db => db.CountResults.CountAsync(r => r.SessionId == id, Ct)));
        }
    }

    private static async Task<Step> ReceiptStepAsync(string name, StockWorld world, Guid product)
    {
        var admin = world.Admin;
        var lineId = Guid.NewGuid();
        var line = ReceiptTestData.Line(product, 4, 0, 0);
        if (name == "receipt opened")
        {
            var open = ReceiptTestData.Open(world);
            return new("INSERT", "GoodsReceipts", () => admin.PostAsJsonAsync("/api/receipts", open, Ct), async () =>
                Assert.Equal(1, await world.InventoryAsync(db => db.GoodsReceipts.CountAsync(r => r.BranchId == world.Branch.Id, Ct))));
        }

        var receipt = await admin.OpenedReceiptAsync(ReceiptTestData.Open(world));
        var id = receipt.Id;
        switch (name)
        {
            case "receipt header changed":
                var header = new ChangeReceiptRequest(receipt.Version, receipt.SupplierId, receipt.ArrivalDate, "IRS-7", "Notlu");
                return new("UPDATE", "GoodsReceipts", () => admin.PutAsJsonAsync($"/api/receipts/{id}", header, Ct), async () =>
                    Assert.Equal("IRS-7", (await admin.ReceiptAsync(id)).ExternalNo));
            case "receipt cancelled before its control":
                var wrong = await admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
                return new("UPDATE", "GoodsReceipts", () => admin.CancelReceiptAsync(id, new CancelReceiptRequest(wrong.Id)), async () =>
                    Assert.Equal(ReceiptStatus.Cancelled, (await admin.ReceiptAsync(id)).Status));
        }

        if (name == "receipt line")
        {
            return new("INSERT", "GoodsReceiptLines", () => admin.SaveLineAsync(id, lineId, line), () => LinesAsync(4));
        }

        receipt = await admin.SavedLineAsync(id, lineId, line);
        switch (name)
        {
            case "receipt line changed":
                var changed = line with { DocumentQuantity = 6, Version = receipt.Lines.Single().Version };
                return new("UPDATE", "GoodsReceiptLines", () => admin.SaveLineAsync(id, lineId, changed), () => LinesAsync(6));
            case "receipt line deleted":
                return new("DELETE", "GoodsReceiptLines", () => admin.DeleteAsync($"/api/receipts/{id}/lines/{lineId}", Ct), () => LinesAsync());
            case "receipt controlled, nothing came":
                return new("INSERT", "Notifications", () => admin.ControlAsync(receipt), async () =>
                {
                    await StandsAsync(ReceiptStatus.Controlled, DiscrepancyStatus.Open);
                    Assert.Equal(1, await NotificationsAsync(world, id));
                });
        }

        receipt = await admin.ControlledAsync(receipt);
        if (name == "shortage accepted")
        {
            return new("UPDATE", "GoodsReceiptDiscrepancies",
                () => admin.DecideAsync(id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept),
                () => StandsAsync(ReceiptStatus.Controlled, DiscrepancyStatus.Accepted));
        }

        var reason = await admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        return new("UPDATE", "GoodsReceiptDiscrepancies",
            () => admin.CancelReceiptAsync(id, new CancelReceiptRequest(reason.Id)), () => StandsAsync(ReceiptStatus.Cancelled, DiscrepancyStatus.Void));

        async Task LinesAsync(params decimal[] quantities) =>
            Assert.Equal(quantities, (await admin.ReceiptAsync(id)).Lines.Select(l => l.DocumentQuantity));

        async Task StandsAsync(ReceiptStatus status, DiscrepancyStatus shortage)
        {
            var now = await admin.ReceiptAsync(id);
            Assert.Equal((status, shortage), (now.Status, now.Discrepancies.Single().Status));
        }
    }

    private static Task<Guid?> LockAsync(StockWorld world) =>
        world.InventoryAsync(db => db.Bins.Where(b => b.Id == world.Bin("AA01").Id).Select(b => b.CountLockId).SingleAsync(Ct));

    private static Task<int> NotificationsAsync(StockWorld world, Guid document) =>
        world.InventoryAsync(db => db.Notifications.CountAsync(n => n.DocumentId == document, Ct));
}
