using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The documents that are written in a transaction of their own beside the posting engine (distribution lists, full counts, marks of
/// goods not found, the pick list of a transfer, transfers and orders) when SQL Server ends them for a deadlock: the step runs again,
/// is written once and told of once; when it loses every time it says the stock is changing, and has written nothing. The lock
/// order keeps these deadlocks away; here they are made.
/// </summary>
public sealed class DocumentDeadlockTests(DocumentDeadlockApiFactory factory) : IClassFixture<DocumentDeadlockApiFactory>
{
    /// <summary>
    /// The command that loses (the last one of the step where it can be, so that there is something to roll back), the request, what
    /// must stand once it went through, and how many notifications it writes.
    /// </summary>
    private sealed record Step(string Verb, string Table, Func<Task<HttpResponseMessage>> SendAsync, Func<Task> StandsAsync, int Told = 0);

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    public static TheoryData<string> Steps =>
    [
        "distribution list made", "distribution list closed", "full count begun", "full count ended", "goods not found", "mark withdrawn",
        "pick list of a transfer", "transfer cancelled", "order opened", "order opened from the depot", "order cancelled",
    ];

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_step_that_loses_deadlocks_runs_again_and_is_written_and_told_once(string name)
    {
        var step = await StepAsync(name);
        var (rows, signals) = (await NotificationsAsync(), factory.Signals.Count);
        // All but the last attempt.
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, StockPosting.MaxAttempts - 1);

        using var answer = await step.SendAsync();

        Assert.Equal(StockPosting.MaxAttempts - 1, factory.Deadlocks.Made);
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        await step.StandsAsync();
        await ToldAsync(step, rows, signals);
    }

    [Theory]
    [MemberData(nameof(Steps))]
    public async Task A_step_that_loses_every_time_is_busy_and_has_written_nothing(string name)
    {
        var step = await StepAsync(name);
        var (rows, signals, before) = (await NotificationsAsync(), factory.Signals.Count, await TablesAsync());
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, times: int.MaxValue);

        using (var busy = await step.SendAsync())
        {
            factory.Deadlocks.Disarm();
            Assert.Equal(StockPosting.BusyMessage, await DistributionListTestData.RefusedAsync(busy, HttpStatusCode.Conflict));
            Assert.Equal(StockPosting.MaxAttempts, factory.Deadlocks.Made);
        }

        Assert.Equal(before, await TablesAsync());
        Assert.Equal(signals, factory.Signals.Count);

        using var answer = await step.SendAsync();
        Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        await step.StandsAsync();
        await ToldAsync(step, rows, signals);
    }

    /// <summary>
    /// Lost at the read for arrivals, when the urgent order is told of but not yet stored: the next attempt forgets it, and does not
    /// try to store it twice.
    /// </summary>
    [Theory]
    [InlineData("order opened")]
    [InlineData("order opened from the depot")]
    public async Task What_a_lost_attempt_was_about_to_store_is_forgotten(string name)
    {
        var step = await StepAsync(name);
        var (rows, signals) = (await NotificationsAsync(), factory.Signals.Count);
        await factory.Deadlocks.ArmAsync("SELECT", "CustomerOrderLines", StockPosting.MaxAttempts - 1, onlyAfter: ("SELECT", "Notifications"));
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            using var answer = await step.SendAsync();

            Assert.Equal((StockPosting.MaxAttempts - 1, HttpStatusCode.Created), (factory.Deadlocks.Made, answer.StatusCode));
            // Only the last attempt came as far as storing, and the index of the sequences did not send it back.
            Assert.Single(commands.Texts, t => t.Contains("INSERT", StringComparison.Ordinal) && t.Contains("[inventory].[Notifications]", StringComparison.Ordinal));
        }

        await step.StandsAsync();
        await ToldAsync(step, rows, signals);
    }

    /// <summary>
    /// Lost while storing that goods arrived for an order, which is cancelled before the next attempt: that one tells nobody, so no
    /// signal goes out either. A transfer adds its notifications right before it stores them, so it can be lost no earlier.
    /// </summary>
    [Theory]
    [InlineData("order cancelled")]
    [InlineData("transfer cancelled")]
    public async Task A_location_only_a_lost_attempt_told_gets_no_signal(string name)
    {
        var step = await StepAsync(name);
        var (world, order) = waiting!.Value;
        var (rows, signals, gone) = (await NotificationsAsync(), factory.Signals.Count, 0);
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, times: 1);
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            commands.Before = text =>
            {
                if (gone == 0 && factory.Deadlocks.Made == 1 && text.StartsWith("UPDATE inventory.ProductAllocations SET Quantity = Quantity", StringComparison.Ordinal))
                {
                    gone = Task.Run(() => world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == order)
                        .ExecuteUpdateAsync(set => set.SetProperty(o => o.CancelledAt, DateTimeOffset.UtcNow), Ct)), Ct).GetAwaiter().GetResult();
                }
            };
            using var answer = await step.SendAsync();
            Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Equal((1, 1), (factory.Deadlocks.Made, gone));
        Assert.Equal(rows, await NotificationsAsync());
        Assert.Equal(signals, factory.Signals.Count);
    }

    /// <summary>The order stands when its depot's pick list is opened; that one, too, starts over by itself.</summary>
    [Fact]
    public async Task The_pick_list_a_fetch_opens_runs_again_too()
    {
        var step = await StepAsync("order opened from the depot");
        await factory.Deadlocks.ArmAsync("INSERT", "PickLists", times: 1);

        using var answer = await step.SendAsync();

        Assert.Equal((1, HttpStatusCode.Created), (factory.Deadlocks.Made, answer.StatusCode));
        await step.StandsAsync();
    }

    /// <summary>What the refusal of each says, and that what the step had written by then is gone.</summary>
    [Theory]
    [InlineData("distribution list")]
    [InlineData("full count")]
    [InlineData("goods not found")]
    [InlineData("pick list of a transfer")]
    [InlineData("transfer")]
    [InlineData("order")]
    [InlineData("order that fetches")]
    public async Task A_refused_step_says_why_and_has_written_nothing(string name)
    {
        var (send, status, message) = await RefusedStepAsync(name);
        var (before, signals) = (await TablesAsync(), factory.Signals.Count);

        using var refused = await send();

        Assert.Contains(message, await DistributionListTestData.RefusedAsync(refused, status), StringComparison.Ordinal);
        Assert.Equal(before, await TablesAsync());
        Assert.Equal(signals, factory.Signals.Count);
    }

    /// <summary>Notifications others wrote meanwhile are counted apart: after three deadlocks ten of them still leave the last attempt.</summary>
    [Theory]
    [InlineData("order cancelled")]
    [InlineData("transfer cancelled")]
    public async Task Notifications_of_others_do_not_use_up_the_attempts_of_a_deadlock(string name)
    {
        const int others = 10;
        var step = await StepAsync(name);
        var signals = factory.Signals.Count;
        var (inserting, taken, taking) = (0, 0, false);
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, StockPosting.MaxAttempts - 1);
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            commands.Before = text =>
            {
                if (taking || !text.Contains("INSERT INTO [inventory].[Notifications]", StringComparison.Ordinal)
                    || inserting++ < StockPosting.MaxAttempts - 1 || taken == others)
                {
                    return;
                }

                (taking, taken) = (true, taken + 1);
                Task.Run(() => waiting!.Value.World.NoteAsync(NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, waiting.Value.Order), Ct).GetAwaiter().GetResult();
                taking = false;
            };
            using var answer = await step.SendAsync();
            Assert.True(answer.IsSuccessStatusCode, $"{(int)answer.StatusCode}: {await answer.Content.ReadAsStringAsync(Ct)}");
        }

        Assert.Equal((StockPosting.MaxAttempts - 1, others), (factory.Deadlocks.Made, taken));
        Assert.Equal(others + 1, await waiting!.Value.World.InventoryAsync(db => db.Notifications.CountAsync(n => n.DocumentId == waiting.Value.Order, Ct)));
        Assert.Equal(signals + 1, factory.Signals.Count);
    }

    /// <summary>
    /// A product that comes on the order between the look at its lines and its lock, without a new version of the order: that attempt
    /// counts like a deadlock, and with them.
    /// </summary>
    [Theory]
    [InlineData(3, 0, true)]
    [InlineData(1, 2, true)]
    [InlineData(2, 2, false)]
    [InlineData(4, 0, false)]
    public async Task An_order_that_moved_meanwhile_starts_over_and_counts_as_an_attempt(int moves, int deadlocks, bool written)
    {
        var step = await StepAsync("order cancelled");
        var (world, order) = moving!.Value;
        var products = new List<Guid>();
        for (var i = 0; i < moves; i++)
        {
            products.Add((await world.BearingAsync()).Id);
        }

        var (signals, moved, attempts) = (factory.Signals.Count, 0, 0);
        await factory.Deadlocks.ArmAsync(step.Verb, step.Table, deadlocks);
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            commands.Before = text =>
            {
                if (!text.StartsWith("UPDATE inventory.ProductAllocations SET Quantity = Quantity", StringComparison.Ordinal))
                {
                    return;
                }

                attempts++;
                if (moved < moves)
                {
                    var product = products[moved++];
                    Task.Run(() => AddLineAsync(world, order, product, moved + 1), Ct).GetAwaiter().GetResult();
                }
            };
            using var answer = await step.SendAsync();
            Assert.Equal(written ? HttpStatusCode.OK : HttpStatusCode.Conflict, answer.StatusCode);
            if (!written)
            {
                Assert.Equal(StockPosting.BusyMessage, await DistributionListTestData.RefusedAsync(answer, HttpStatusCode.Conflict));
            }
        }

        Assert.Equal((moves, deadlocks, StockPosting.MaxAttempts), (moved, factory.Deadlocks.Made, attempts));
        Assert.Equal(signals + (written ? 1 : 0), factory.Signals.Count);
        if (written)
        {
            await step.StandsAsync();
        }
        else
        {
            Assert.Null((await world.OrderRowAsync(order)).CancelledAt);
        }
    }

    private static Task<int> AddLineAsync(StockWorld world, Guid order, Guid product, int lineNo) => world.InventoryAsync(db =>
    {
        db.OrderLines.Add(new CustomerOrderLine { Id = Guid.CreateVersion7(), OrderId = order, LineNo = lineNo, ProductId = product, Quantity = 1 });
        return db.SaveChangesAsync(Ct);
    });

    /// <summary>The order that waits for what the step frees.</summary>
    private (StockWorld World, Guid Order)? waiting;

    /// <summary>The order the step writes.</summary>
    private (StockWorld World, Guid Order)? moving;

    private async Task<Step> StepAsync(string name)
    {
        factory.Deadlocks.Disarm();
        return name switch
        {
            "distribution list made" or "distribution list closed" => await DistributionStepAsync(name),
            "full count begun" or "full count ended" => await RoundStepAsync(name),
            "goods not found" or "mark withdrawn" => await MissStepAsync(name),
            "pick list of a transfer" => await PickListStepAsync(),
            "transfer cancelled" => await TransferStepAsync(),
            _ => await OrderStepAsync(name),
        };
    }

    private async Task<Step> DistributionStepAsync(string name)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        if (name == "distribution list made")
        {
            var form = new CreateDistributionListRequest(Key, world.Branch.Id, [order]);
            return new("INSERT", "DistributionListOrders", () => world.Admin.DistributeAsync(form), () => StandsAsync(open: true));
        }

        var list = (await world.DistributedAsync(order)).Header.Id;
        return new("UPDATE", "DistributionListOrders", () => world.Admin.CloseListAsync(list), () => StandsAsync(open: false));

        async Task StandsAsync(bool open)
        {
            var stored = await world.InventoryAsync(db => db.DistributionLists.AsNoTracking().SingleAsync(l => l.BranchId == world.Branch.Id, Ct));
            var entry = await world.InventoryAsync(db => db.DistributionListOrders.AsNoTracking().SingleAsync(o => o.OrderId == order, Ct));
            var line = await world.InventoryAsync(db => db.DistributionListLines.AsNoTracking().SingleAsync(l => l.OrderId == order, Ct));
            Assert.Equal((open, open, stored.Id, stored.Id, 5m), (stored.ClosedAt is null, entry.IsOpen, entry.ListId, line.ListId, line.Quantity));
            Assert.Equal(5m, await world.InAreaAsync(order, BinKind.Outgoing));
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    private async Task<Step> RoundStepAsync(string name)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        if (name == "full count begun")
        {
            var key = Key;
            return new("INSERT", "CountRounds", () => world.Admin.StartRoundAsync(world.Branch.Id, key), () => StandsAsync(open: true, places: 0));
        }

        var round = await world.RoundStartedAsync();
        return new("UPDATE", "CountRounds",
            () => world.Admin.CloseRoundAsync(round.Header.Id, int.MaxValue), () => StandsAsync(open: false, places: round.Places.Count));

        async Task StandsAsync(bool open, int places)
        {
            var stored = await world.InventoryAsync(db => db.CountRounds.AsNoTracking().SingleAsync(r => r.BranchId == world.Branch.Id, Ct));
            Assert.Equal((open, places), (stored.ClosedAt is null, await world.InventoryAsync(db => db.CountRoundShelves.CountAsync(s => s.RoundId == stored.Id, Ct))));
        }
    }

    private async Task<Step> MissStepAsync(string name)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "AA01", 5);
        var list = await world.ListedAsync((product, 4));
        if (name == "goods not found")
        {
            var key = Key;
            return new("INSERT", "ShelfMisses",
                () => world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id, key), () => StandsAsync(live: true));
        }

        var marked = await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("AA01").Id);
        var miss = marked.Lines.Single().Misses.Single().Id;
        return new("UPDATE", "CountTasks", () => world.Admin.WithdrawMissAsync(list.Header.Id, miss), () => StandsAsync(live: false));

        async Task StandsAsync(bool live)
        {
            var mark = await world.InventoryAsync(db => db.ShelfMisses.AsNoTracking().SingleAsync(m => m.PickListId == list.Header.Id, Ct));
            var task = await world.InventoryAsync(db => db.CountTasks.AsNoTracking().SingleAsync(t => t.BranchId == world.Branch.Id, Ct));
            Assert.Equal((live, live, task.Id, 4m), (mark.WithdrawnAt is null, task.ClosedAt is null, mark.TaskId, mark.MissingQuantity));
            Assert.Equal(5m, await world.QuantityAsync(product, "AA01"));
            Assert.Equal([1m], await world.AssertAllocationsAsync(product));
        }
    }

    private async Task<Step> PickListStepAsync()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var product = (await start.Source.BearingAsync()).Id;
        await start.Source.ReceiveAsync(product, "A-01", 5);
        var route = start.For(await start.OpenedAsync(new TransferProduct(product, 3)));
        var key = Key;
        return new("INSERT", "PickLists", () => route.Source.Admin.OpenTransferListAsync(route.Document.Id, key), async () =>
        {
            await ListStandsAsync(route, 3);
            Assert.Equal(TransferStatus.Preparing, (await route.ReadAsync()).Header.Status);
            Assert.Equal(5m, await route.Source.QuantityAsync(product, "A-01"));
        });
    }

    /// <summary>The transfer has one pick list with one line.</summary>
    private static async Task ListStandsAsync(TransferRoute route, decimal quantity)
    {
        var list = await route.Source.InventoryAsync(db => db.PickLists.AsNoTracking().SingleAsync(l => l.SourceDocumentId == route.Document.Id, Ct));
        var line = await route.Source.InventoryAsync(db => db.PickListLines.AsNoTracking().SingleAsync(l => l.ListId == list.Id, Ct));
        Assert.Equal((true, quantity), (list.ClosedAt is null, line.PlannedQuantity));
    }

    /// <summary>One that fetches goods for an order: what it had allocated is free at the depot, and another order waits for it there.</summary>
    private async Task<Step> TransferStepAsync()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(5, 3);
        var waits = (await route.Source.OrderedAsync((product, 9))).Header.Id;
        waiting = (route.Source, waits);
        return new("INSERT", "Notifications", () => route.Source.Admin.CancelTransferAsync(route.Document.Id, "Mal hasarlı"), async () =>
        {
            Assert.Equal(TransferStatus.Cancelled, (await route.ReadAsync()).Header.Status);
            Assert.Equal((0m, 3m), (await route.OrderAsync(order)).Fetching());
            Assert.Equal([(NotificationKind.ArrivedGoods, waits, 1)], await route.Source.NotedAsync());
            Assert.Equal((3m, 0m), await route.AssertAllocationsAsync(product));
            Assert.Equal(5m, await route.Source.QuantityAsync(product, "A-01"));
        }, Told: 1);
    }

    private async Task<Step> OrderStepAsync(string name)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        var product = (await depot.BearingAsync()).Id;
        await depot.ReceiveAsync(product, "A-01", 5);
        if (name == "order cancelled")
        {
            var holder = await depot.OrderedAsync((product, 5));
            var waits = (await depot.OrderedAsync((product, 3))).Header.Id;
            var cancel = new CancelOrderRequest(Key, await depot.VersionAsync(holder.Header.Id));
            (waiting, moving) = ((depot, waits), (depot, holder.Header.Id));
            return new("INSERT", "Notifications", () => depot.Admin.OrderActionAsync(holder.Header.Id, "cancel", cancel), async () =>
            {
                Assert.NotNull((await depot.OrderRowAsync(holder.Header.Id)).CancelledAt);
                Assert.Single(await depot.EventsAsync(holder.Header.Id), e => e.Kind == OrderEventKind.Cancelled);
                Assert.Equal([(NotificationKind.ArrivedGoods, waits, 1)], await depot.NotedAsync());
                Assert.Equal([5m], await depot.AssertAllocationsAsync(product));
            }, Told: 1);
        }

        var fetched = name == "order opened from the depot";
        var customer = await shop.Admin.CreatePartyAsync(isSupplier: false);
        var at = fetched ? shop : depot;
        var form = OrderTestData.Order(at, customer.Id, new OperationLine(product, 3)) with
        {
            Priority = OrderPriority.Urgent, SourceBranchId = fetched ? depot.Branch.Id : null,
        };
        return new("INSERT", "Notifications", () => at.Admin.ReserveAsync(form), async () =>
        {
            var order = await at.InventoryAsync(db => db.CustomerOrders.AsNoTracking().SingleAsync(o => o.PartyId == customer.Id, Ct));
            var line = await at.OrderLineAsync(order.Id, product);
            Assert.Equal((3m, fetched ? 0m : 3m), (line.Quantity, line.AllocatedQuantity));
            Assert.Single(await at.EventsAsync(order.Id), e => e.Kind == OrderEventKind.Created);
            Assert.Equal([(NotificationKind.UrgentOrder, order.Id, 1)], await at.NotedAsync());
            Assert.Equal([2m], await depot.AssertAllocationsAsync(product));
            if (fetched)
            {
                var transfer = await depot.InventoryAsync(db => db.Transfers.AsNoTracking().SingleAsync(t => t.OrderId == order.Id, Ct));
                Assert.Equal([(NotificationKind.UrgentOrder, transfer.Id, 1)], await depot.NotedAsync());
                await ListStandsAsync(route with { Document = new DocumentRef(DocumentKind.Transfer, transfer.Id) }, 3);
            }
        }, Told: fetched ? 2 : 1);
    }

    private async Task<(Func<Task<HttpResponseMessage>> SendAsync, HttpStatusCode Status, string Message)> RefusedStepAsync(string name)
    {
        factory.Deadlocks.Disarm();
        var start = await TransferRoute.CreateAsync(factory);
        var world = start.Source;
        var product = (await world.BearingAsync()).Id;
        switch (name)
        {
            case "distribution list":
                var unpicked = (await world.OrderedAsync((product, 1))).Header.Id;
                return (() => world.Admin.DistributeAsync(new(Key, world.Branch.Id, [unpicked])), HttpStatusCode.Conflict, "teslim edilecek mal yok.");
            case "full count":
                await world.RoundStartedAsync();
                return (() => world.Admin.StartRoundAsync(world.Branch.Id), HttpStatusCode.Conflict, "tam sayımı sürüyor");
            case "goods not found":
                await world.ReceiveAsync(product, "A-01", 5);
                var list = await world.ListedAsync((product, 4));
                return (() => world.Admin.MarkMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-02").Id), HttpStatusCode.Conflict, "Bu rafta sistemde bu ürün yok.");
            case "pick list of a transfer":
                await world.ReceiveAsync(product, "A-01", 5);
                var opened = (await start.OpenedAsync(new TransferProduct(product, 3))).Header.Id;
                await world.Admin.TransferListOpenedAsync(opened);
                return (() => world.Admin.OpenTransferListAsync(opened), HttpStatusCode.Conflict, "açık toplama listesi var");
            case "transfer":
                // By then the transfer was cancelled, its allocation released and its list closed.
                var (_, bound, fetched) = await start.BoundAsync(5, 3);
                await world.PostedAsync(bound.Picking(fetched, 1));
                return (() => world.Admin.CancelTransferAsync(bound.Document.Id, "Mal hasarlı"), HttpStatusCode.Conflict, "önce rafa geri alın.");
            case "order that fetches":
                // By then the depot's allocation row of the product, which it never had, was opened.
                var asking = await start.Target.OrderedAsync((product, 1));
                var fetch = start.Fetch(asking, (product, 1));
                return (() => start.Target.Admin.OrderActionAsync(asking.Header.Id, "fetches", fetch), HttpStatusCode.BadRequest, "Gönderen lokasyonda satılabilir 0 var.");
            default:
                var order = (await world.OrderedAsync((product, 1))).Header;
                return (() => world.Admin.OrderActionAsync(order.Id, "allocate", new AllocateOrderRequest(Key, order.Version)), HttpStatusCode.BadRequest,
                    "Tahsis edilecek serbest mal yok.");
        }
    }

    /// <summary>What the step tells of is stored once, and one signal went out when it was committed.</summary>
    private async Task ToldAsync(Step step, int rows, int signals)
    {
        Assert.Equal(rows + step.Told, await NotificationsAsync());
        var sent = factory.Signals.Skip(signals).ToList();
        Assert.Equal(step.Told == 0 ? [] : [step.Told], sent.Select(s => s.Committed));
    }

    private async Task<int> NotificationsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Notifications.CountAsync(Ct);
    }

    /// <summary>Every table of the module with its number of rows and a checksum of them: the same before and after means nothing was written.</summary>
    private async Task<List<string>> TablesAsync()
    {
        await using var connection = new SqlConnection(factory.DatabaseConnection);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = """
            DECLARE @sql nvarchar(max) = (
                SELECT STRING_AGG(CAST(CONCAT('SELECT ''', t.name, ' '' + CONCAT(COUNT(*), '' '', CHECKSUM_AGG(BINARY_CHECKSUM(*))) FROM inventory.', QUOTENAME(t.name)) AS nvarchar(max)), ' UNION ALL ')
                FROM sys.tables t WHERE t.schema_id = SCHEMA_ID('inventory'));
            EXEC sp_executesql @sql;
            """;
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var tables = new List<string>();
        while (await reader.ReadAsync(Ct))
        {
            tables.Add(reader.GetString(0));
        }

        tables.Sort(StringComparer.Ordinal);
        Assert.NotEmpty(tables);
        return tables;
    }
}

/// <summary>The API with a <see cref="DeadlockMaker"/> on the inventory context that also keeps the notification signals.</summary>
public sealed class DocumentDeadlockApiFactory : NotificationApiFactory
{
    public DocumentDeadlockApiFactory() => Deadlocks = new DeadlockMaker(() => DatabaseConnection);

    internal DeadlockMaker Deadlocks { get; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.ConfigureDbContext<InventoryDbContext>((_, options) => options.AddInterceptors(Deadlocks)));
    }
}
