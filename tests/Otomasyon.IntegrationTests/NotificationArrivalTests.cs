using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.SharedKernel.Live;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Beklenen mal geldi" (T2-13, kind 5): an order that waits is told of once when goods become free for it, by whatever makes
/// them free, and again only after they were allocated; goods fetched for an order are told of when they reach its Gidecekler.
/// </summary>
public sealed class NotificationArrivalTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>The arrivals told of at the location, the oldest first: which order, its sequence, and the movement when goods were fetched for it.</summary>
    private static async Task<List<(Guid Order, int Sequence, Guid? Movement)>> ArrivalsAsync(StockWorld world) =>
        [.. (await world.NotificationsAsync()).Where(n => n.Kind == NotificationKind.ArrivedGoods).Select(n => (n.DocumentId, n.Sequence, n.MovementId))];

    /// <summary>The orders the order screen lists as arrived.</summary>
    private static async Task<List<Guid>> ListedAsync(StockWorld world) =>
        [.. (await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?branchId={world.Branch.Id}&state=arrived&take=100", Ct))!.Items.Select(o => o.Id).Order()];

    private static async Task<OrderDetail> AllocatedAsync(StockWorld world, Guid order) =>
        (await world.Admin.ActedAsync(order, "allocate", new AllocateOrderRequest(Key, await world.VersionAsync(order), null))).Order;

    [Fact]
    public async Task Arrival_is_written_once_and_not_on_the_next_entry()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        Assert.Empty(await world.NotificationsAsync());

        await world.ReceiveAsync(product, "A-01", 1);
        await world.ReceiveAsync(product, "A-01", 1);

        var row = Assert.Single(await world.NotificationsAsync());
        Assert.Equal(
            (NotificationKind.ArrivedGoods, DocumentKind.CustomerOrder, order, 1, (Guid?)null),
            (row.Kind, row.DocumentKind, row.DocumentId, row.Sequence, row.MovementId));
        var (signal, pace, committed) = Assert.Single(factory.Signals, s => s.Signal.BranchIds.Contains(world.Branch.Id));
        Assert.Equal((LivePace.Normal, 1, 0), (pace, committed, signal.ProductIds.Count));
    }

    [Fact]
    public async Task Arrival_after_allocation_and_new_stock_is_written_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        await world.ReceiveAsync(product, "A-01", 2);

        await AllocatedAsync(world, order);
        Assert.Single(await ArrivalsAsync(world));
        await world.ReceiveAsync(product, "A-01", 2);

        Assert.Equal([(order, 1, null), (order, 2, null)], await ArrivalsAsync(world));
    }

    /// <summary>Goods nobody waits for, goods another location waits for, and an order that has all it wants.</summary>
    [Fact]
    public async Task Goods_no_order_of_the_location_waits_for_write_none()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (wanted, other) = ((await route.Source.BearingAsync()).Id, (await route.Source.BearingAsync()).Id);
        await route.Target.ReceiveAsync(wanted, "B-01", 3);
        await route.Target.OrderedAsync((wanted, 3));
        await route.Target.OrderedAsync((other, 3));

        await route.Target.ReceiveAsync(wanted, "B-01", 3);
        await route.Source.ReceiveAsync(other, "A-01", 3);

        Assert.Empty(await route.Target.NotificationsAsync());
        Assert.Empty(await route.Source.NotificationsAsync());
    }

    /// <summary>The movement comes in by being undone; the sale itself takes goods and tells nobody.</summary>
    [Fact]
    public async Task Undoing_a_sale_writes_the_arrival_and_selling_writes_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 3);
        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 3, world.Bin("A-01").Id)]));
        var order = (await world.OrderedAsync((product, 5))).Header.Id;

        var undone = await world.ReverseAsync(sale.MovementId, "Yanlış ürün");

        Assert.True(undone.Succeeded, undone.Failure?.Message);
        Assert.Equal([(order, 1, null)], await ArrivalsAsync(world));
    }

    [Fact]
    public async Task Cancelling_another_order_writes_the_arrival()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var holder = (await world.OrderedAsync((product, 5))).Header.Id;
        var waits = (await world.OrderedAsync((product, 3))).Header.Id;
        Assert.Empty(await world.NotificationsAsync());

        await world.CancelledAsync(holder);

        Assert.Equal([(waits, 1, null)], await ArrivalsAsync(world));
        Assert.Equal((Guid?)world.AdminId, Assert.Single(await world.NotificationsAsync()).CreatedBy);
        Assert.Equal(1, factory.SignalsAt(world));
    }

    [Fact]
    public async Task Goods_put_back_from_Gidecekler_write_the_arrival_of_the_order_that_waits_and_not_of_their_own()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var holder = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(holder);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 5));
        var waits = (await world.OrderedAsync((product, 3))).Header.Id;
        await world.CancelledAsync(holder);
        Assert.Empty(await world.NotificationsAsync());

        await world.Admin.ActedAsync(holder, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 5, world.Bin("A-01").Id)]));

        Assert.Equal([(waits, 1, null)], await ArrivalsAsync(world));
    }

    /// <summary>What the depot had allocated is free there, and what the shop has on its shelf is what the order waits for again.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Withdrawing_a_fetch_and_a_sender_cancel_write_the_arrival(bool withdrawn)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(5, 3);
        var atDepot = (await route.Source.OrderedAsync((product, 4))).Header.Id;
        await route.Target.ReceiveAsync(product, "B-01", 4);
        Assert.Empty(await route.Target.NotificationsAsync());
        Assert.Empty(await route.Source.NotificationsAsync());

        if (withdrawn)
        {
            await route.WithdrawnAsync(order.Header.Id, route.Document.Id);
        }
        else
        {
            for (var i = 0; i < 2; i++)
            {
                using var cancelled = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Mal hasarlı");
                Assert.Equal(HttpStatusCode.OK, cancelled.StatusCode);
            }
        }

        Assert.Equal([(order.Header.Id, 1, null)], await ArrivalsAsync(route.Target));
        Assert.Equal([(atDepot, 1, null)], await ArrivalsAsync(route.Source));
        var (signal, _, committed) = Assert.Single(factory.Signals, s => s.Signal.BranchIds.Contains(route.Source.Branch.Id));
        Assert.Equal((2, 2), (signal.BranchIds.Count, committed));
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>The vehicle leaves with one of three: the other two are free at the depot, and the shop's order waits for them again.</summary>
    [Fact]
    public async Task A_departure_without_all_goods_writes_the_arrival_at_both_locations()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(3, 3);
        var atDepot = (await route.Source.OrderedAsync((product, 4))).Header.Id;
        await route.Target.ReceiveAsync(product, "B-01", 4);
        await route.Source.PostedAsync(route.Picking(product, 1));
        Assert.Empty(await route.Target.NotificationsAsync());

        await route.Source.Admin.DispatchedAsync(route.Document.Id);

        Assert.Equal([(order.Header.Id, 1, null)], await ArrivalsAsync(route.Target));
        Assert.Equal([(atDepot, 1, null)], await ArrivalsAsync(route.Source));
    }

    [Fact]
    public async Task Bound_goods_into_Gidecekler_write_the_arrival_once()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(5, 3);
        var form = (await route.ReadAsync()).Arrival();

        for (var i = 0; i < 2; i++)
        {
            using var response = await route.Target.Admin.ReceiveTransferAsync(route.Document.Id, form);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        Assert.Equal(3m, await route.AtShopAsync(product, BinKind.Outgoing));
        var row = Assert.Single(await route.Target.NotificationsAsync(), n => n.Kind == NotificationKind.ArrivedGoods);
        Assert.Equal((DocumentKind.CustomerOrder, order.Header.Id, 1, (Guid?)route.Target.AdminId), (row.DocumentKind, row.DocumentId, row.Sequence, row.CreatedBy));
        Assert.Equal(MovementKind.TransferReceipt, (await route.Target.MovementAsync(row.MovementId!.Value)).Kind);
        Assert.Empty(await ArrivalsAsync(route.Source));
    }

    /// <summary>The order was lowered on the way: what it no longer wants is free, and another order waits for it.</summary>
    [Fact]
    public async Task A_vehicle_that_brings_more_than_its_order_wants_writes_the_arrival_of_both_orders()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(5, 3);
        order = await route.ChangedAsync(order, product, 1);
        var other = (await route.Target.OrderedAsync((product, 2))).Header.Id;

        var movement = (await route.Target.Admin.TakenOverAsync(route.Document.Id)).Operation.MovementId;

        Assert.Equal(
            new[] { (order.Header.Id, 1, (Guid?)movement), (other, 1, null) }.OrderBy(r => r.Item1), (await ArrivalsAsync(route.Target)).OrderBy(r => r.Order));
    }

    [Fact]
    public async Task Arrived_rows_match_the_arrived_orders_of_the_summary()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (a, b, c) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(c, "A-01", 2);
        await world.OrderedAsync((c, 2));
        await world.OrderedAsync((a, 1), (c, 1));
        await world.OrderedAsync((a, 1), (b, 1));
        await world.OrderedAsync((b, 1));
        await world.CancelledAsync((await world.OrderedAsync((a, 1))).Header.Id);

        await world.ReceiveAsync(a, "A-01", 1);
        Assert.Equal(await ListedAsync(world), (await ArrivalsAsync(world)).Select(r => r.Order).Order());
        await world.ReceiveAsync(b, BinAreas.IncomingCode, 1);

        var told = await ArrivalsAsync(world);
        Assert.Equal(3, told.Count);
        Assert.Equal(await ListedAsync(world), told.Select(r => r.Order).Order());
        Assert.Equal(told.Count, (await world.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={world.Branch.Id}", Ct))!.ArrivedWaiting);
    }

    /// <summary>The shop has the goods and asks the depot all the same: whoever wrote the order knows.</summary>
    [Fact]
    public async Task An_order_that_opens_with_free_goods_beside_it_is_not_told_of()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        await route.Target.ReceiveAsync(product, "B-01", 5);
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);

        await route.Target.Admin.ReservedAsync(
            OrderTestData.Order(route.Target, customer.Id, new OperationLine(product, 3)) with { SourceBranchId = route.Source.Branch.Id });

        Assert.Empty(await route.Target.NotificationsAsync());
        Assert.Empty(await route.Source.NotificationsAsync());
    }

    /// <summary>
    /// The order was told of its second product. Another order takes its first one past the allocation: it waits for that
    /// one too now, which is no arrival, though it only then comes among the orders that wait for the product.
    /// </summary>
    [Fact]
    public async Task An_order_that_loses_its_allocation_is_not_told_again_of_what_had_arrived()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (first, second) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(first, "A-01", 5);
        var loser = (await world.OrderedAsync((first, 5), (second, 2))).Header.Id;
        await world.ReceiveAsync(second, "A-01", 2);
        var taker = new DocumentRef(DocumentKind.CustomerOrder, (await world.OrderedAsync((first, 5))).Header.Id);
        Assert.Equal([(loser, 1, null)], await ArrivalsAsync(world));

        await world.PostedAsync(
            new PostingRequest(
                MovementKind.Pick,
                [new PostingLine(first, 5, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Outgoing).Id, Document: taker))],
                Document: taker, OverrideAllocation: true),
            world.Actor with { MayOverrideAllocation = true });

        Assert.Equal(0m, await world.AllocatedAsync(loser, first));
        Assert.Equal([(loser, 1, null)], await ArrivalsAsync(world));
        await world.AssertAllocationsAsync(first, second);
    }

    /// <summary>
    /// The depot loses goods the shop's order fetches: the order waits again at the shop, where free goods lie that nobody was told of.
    /// Another order at the depot whose goods are cut too has none there.
    /// </summary>
    [Theory]
    [InlineData("waste")]
    [InlineData("count")]
    [InlineData("damage")]
    [InlineData("reversal")]
    [InlineData("override")]
    public async Task A_fetch_cut_by_the_depots_loss_writes_the_arrival_at_the_order(string loss)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, product) = (route.Source, (await route.Source.BearingAsync()).Id);
        var entry = await depot.ReceiveAsync(product, "A-01", 5);
        var order = await route.Target.OrderedAsync((product, 3));
        (_, route) = await route.FetchedAsync(order, (product, 3));
        await route.Target.ReceiveAsync(product, "B-01", 4);
        var taker = new DocumentRef(DocumentKind.CustomerOrder, (await depot.OrderedAsync((product, 5))).Header.Id);
        Assert.Empty(await route.Target.NotificationsAsync());

        var all = StockWorld.Out(product, 5, depot.Bin("A-01").Id);
        switch (loss)
        {
            case "waste":
                await depot.PostedAsync(new PostingRequest(MovementKind.Waste, [all], Reason: "Kırık"));
                break;
            case "count":
                await depot.PostedAsync(new PostingRequest(
                    MovementKind.CountAdjustment, [all], Reason: "Sayım farkı", Document: new DocumentRef(DocumentKind.CountSession, Guid.NewGuid())));
                break;
            case "damage":
                await depot.PostedAsync(new PostingRequest(
                    MovementKind.MarkDamaged, [all with { To = new StockTarget(depot.Area(BinKind.Damaged).Id) }], Reason: "Kırık"));
                break;
            case "reversal":
                var undone = await depot.ReverseAsync(entry.MovementId, "Yanlış giriş");
                Assert.True(undone.Succeeded, undone.Failure?.Message);
                break;
            default:
                await depot.PostedAsync(
                    new PostingRequest(
                        MovementKind.Pick, [all with { To = new StockTarget(depot.Area(BinKind.Outgoing).Id, Document: taker) }], Document: taker, OverrideAllocation: true),
                    depot.Actor with { MayOverrideAllocation = true });
                break;
        }

        Assert.Equal([(order.Header.Id, 1, null)], await ArrivalsAsync(route.Target));
        Assert.Equal([order.Header.Id], await ListedAsync(route.Target));
        Assert.Empty(await ArrivalsAsync(depot));
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>
    /// Another entry brings the goods and tells of them between the two readings of this one's look. The sequences are read first, so it
    /// either finds the order arrived already or uses the other's number and starts over; the other way round it would tell twice.
    /// </summary>
    [Fact]
    public async Task An_arrival_told_between_the_two_readings_is_not_told_twice()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = (await world.BearingAsync()).Id;
        var order = (await world.OrderedAsync((product, 9))).Header.Id;
        var (sequences, state, done) = (false, false, false);
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            commands.Before = text =>
            {
                var sequence = text.Contains("[Notifications]", StringComparison.Ordinal) && text.Contains("MAX(", StringComparison.Ordinal);
                var reads = text.Contains("[ProductAllocations]", StringComparison.Ordinal) && text.Contains("[CustomerOrderLines]", StringComparison.Ordinal);
                if (!done && ((sequence && state) || (reads && sequences)))
                {
                    done = true;
                    Task.Run(() => world.ReceiveAsync(product, "A-01", 2), Ct).GetAwaiter().GetResult();
                }

                (sequences, state) = (sequences || sequence, state || reads);
            };
            await world.ReceiveAsync(product, "A-01", 3);
        }

        Assert.True(done);
        Assert.Equal([(order, 1, null)], await ArrivalsAsync(world));
        Assert.Equal(5m, await world.QuantityAsync(product, "A-01"));
    }

    /// <summary>
    /// Others tell of the same order again and again just before this one does. Every such conflict is somebody else's commit and no
    /// deadlock, so it does not use up the few attempts meant for those; without end it does not go on either.
    /// </summary>
    [Theory]
    [InlineData("order", 10)]
    [InlineData("transfer", 10)]
    [InlineData("order", int.MaxValue)]
    [InlineData("transfer", int.MaxValue)]
    public async Task Sequences_taken_many_times_do_not_make_an_order_operation_busy(string by, int times)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(5, 3);
        var world = route.Source;
        var waits = (await world.OrderedAsync((product, 9))).Header.Id;
        var version = await route.Target.VersionAsync(order.Header.Id);
        var (taken, inserting) = (0, 0);
        HttpStatusCode answer;
        using (var commands = new CommandCounter(factory, "InventoryDbContext"))
        {
            commands.Before = text =>
            {
                if (text.Contains("INSERT INTO [inventory].[Notifications]", StringComparison.Ordinal) && inserting++ < times)
                {
                    TakeNext();
                    taken++;
                }
            };
            using var response = by == "order"
                ? await route.Target.Admin.OrderActionAsync(order.Header.Id, "cancel", new CancelOrderRequest(Key, version))
                : await world.Admin.CancelTransferAsync(route.Document.Id, "Mal hasarlı");
            answer = response.StatusCode;
        }

        Assert.Equal(times == int.MaxValue ? (HttpStatusCode.Conflict, StockPosting.MaxMovedAttempts) : (HttpStatusCode.OK, times), (answer, taken));
        Assert.Equal(times == int.MaxValue ? taken : times + 1, (await ArrivalsAsync(world)).Count(a => a.Order == waits));
        await route.AssertAllocationsAsync(product);

        void TakeNext()
        {
            using var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = """
                INSERT INTO inventory.Notifications (Kind, BranchId, DocumentKind, DocumentId, Sequence, CreatedAt)
                SELECT @kind, @branch, @document, @order, COALESCE(MAX(Sequence), 0) + 1, SYSDATETIMEOFFSET()
                FROM inventory.Notifications WHERE Kind = @kind AND BranchId = @branch AND DocumentId = @order
                """;
            command.Parameters.AddWithValue("@kind", (int)NotificationKind.ArrivedGoods);
            command.Parameters.AddWithValue("@document", (int)DocumentKind.CustomerOrder);
            command.Parameters.AddWithValue("@branch", world.Branch.Id);
            command.Parameters.AddWithValue("@order", waits);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>Somebody else told of the same order between this one's look and its row: the attempt starts over and nothing is lost or written twice.</summary>
    [Theory]
    [InlineData("entry")]
    [InlineData("order")]
    [InlineData("transfer")]
    public async Task A_sequence_taken_meanwhile_starts_the_whole_attempt_over(string by)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(5, 3);
        var world = route.Source;
        var waits = (await world.OrderedAsync((product, 9))).Header.Id;
        Task<HttpStatusCode> act;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            db.Notifications.Add(new Notification
            {
                Kind = NotificationKind.ArrivedGoods, BranchId = world.Branch.Id, DocumentKind = DocumentKind.CustomerOrder, DocumentId = waits, Sequence = 1,
                CreatedAt = DateTimeOffset.UtcNow,
            });
            await db.SaveChangesAsync(Ct);
            act = Task.Run(async () =>
            {
                switch (by)
                {
                    case "entry":
                        return (await world.PostAsync(new PostingRequest(
                            MovementKind.Receipt, [new PostingLine(product, 4, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought())]))).Succeeded
                            ? HttpStatusCode.OK : HttpStatusCode.Conflict;
                    case "order":
                        await route.WithdrawnAsync(order.Header.Id, route.Document.Id);
                        return HttpStatusCode.OK;
                    default:
                        using (var cancelled = await world.Admin.CancelTransferAsync(route.Document.Id, "Mal hasarlı"))
                        {
                            return cancelled.StatusCode;
                        }
                }
            }, Ct);
            await db.WaitedForAsync();
            await transaction.CommitAsync(Ct);
        }

        Assert.Equal(HttpStatusCode.OK, await act);
        Assert.Equal([(waits, 1, null), (waits, 2, null)], await ArrivalsAsync(world));
        Assert.Equal(by == "entry" ? 9m : 5m, await world.QuantityAsync(product, "A-01"));
        await route.AssertAllocationsAsync(product);
    }

    /// <summary>Where the notification cannot be written nothing else is: neither goods, nor a batch, nor what an order gave up.</summary>
    [Fact]
    public async Task A_rolled_back_posting_leaves_no_row_and_no_signal()
    {
        await using var own = new NotificationApiFactory();
        var (order, route, product) = await (await TransferRoute.CreateAsync(own)).BoundAsync(5, 3);
        var (_, second, sent) = await route.OnTheWayAsync(3, 3);
        var world = route.Source;
        var fresh = (await world.BearingAsync()).Id;
        var holder = (await world.OrderedAsync((product, 2))).Header.Id;
        await world.OrderedAsync((product, 9), (fresh, 1));
        var movements = await world.InventoryAsync(db => db.StockMovements.CountAsync(Ct));
        var before = own.Signals.Count;
        await world.InventoryAsync(db => db.Database.ExecuteSqlRawAsync(
            "ALTER TABLE inventory.Notifications WITH NOCHECK ADD CONSTRAINT CK_Notifications_Refused CHECK (Sequence < 0)", Ct));

        await Assert.ThrowsAsync<DbUpdateException>(() => world.ReceiveAsync(fresh, "A-01", 4));
        await FailsAsync(second.Target.Admin.ReceiveTransferAsync(second.Document.Id, (await second.ReadAsync()).Arrival()));
        await FailsAsync(world.Admin.OrderActionAsync(holder, "cancel", new CancelOrderRequest(Key, await world.VersionAsync(holder))));
        await FailsAsync(world.Admin.CancelTransferAsync(route.Document.Id, "Mal hasarlı"));

        Assert.Empty(await world.QuantsAsync(fresh));
        Assert.Equal(0, await world.InventoryAsync(db => db.Batches.CountAsync(b => b.ProductId == fresh, Ct)));
        Assert.Equal(movements, await world.InventoryAsync(db => db.StockMovements.CountAsync(Ct)));
        Assert.Equal((0m, 3m), (await second.AtShopAsync(sent, BinKind.Outgoing), await second.AtSourceAsync(sent, BinKind.InTransit)));
        Assert.True((await world.Admin.ReservationAsync(holder)).Header.IsOpen);
        Assert.Equal((TransferStatus.Preparing, 3m), ((await route.ReadAsync()).Header.Status, (await route.OrderAsync(order)).Fetching().Coming));
        Assert.Equal(before, own.Signals.Count);
        await route.AssertAllocationsAsync(product, sent);

        await world.InventoryAsync(db => db.Database.ExecuteSqlRawAsync("ALTER TABLE inventory.Notifications DROP CONSTRAINT CK_Notifications_Refused", Ct));
        await world.ReceiveAsync(fresh, "A-01", 4);
        Assert.Single(await ArrivalsAsync(world));

        static async Task FailsAsync(Task<HttpResponseMessage> call)
        {
            try
            {
                using var response = await call;
                Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            }
            catch (DbUpdateException)
            {
                // The test server hands an unhandled exception on.
            }
        }
    }
}

/// <summary>What the search for arrivals costs a posting (T2-13, A4), by the commands it sends.</summary>
public sealed class NotificationArrivalCostTests(NotificationApiFactory factory) : IClassFixture<NotificationApiFactory>
{
    private const int Lines = 500;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>The commands that ask for orders or notifications; what else a posting sends is as it was.</summary>
    private static int Asked(CommandCounter counter) => counter.Texts.Count(t =>
        t.Contains("[CustomerOrderLines]", StringComparison.Ordinal) || t.Contains("[Notifications]", StringComparison.Ordinal));

    [Fact]
    public async Task An_ordinary_sale_asks_nothing_and_an_entry_nobody_waits_for_asks_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, other) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.OrderedAsync((other, 3));
        await world.ReceiveAsync(product, "A-01", 5);

        using (var entry = new CommandCounter(factory, "InventoryDbContext"))
        {
            await world.ReceiveAsync(product, "A-01", 5);
            TestContext.Current.SendDiagnosticMessage($"entry: {Asked(entry)} of {entry.Count}");
            Assert.Equal(1, Asked(entry));
        }

        using var sale = new CommandCounter(factory, "InventoryDbContext");
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product, 1, world.Bin("A-01").Id)]));
        TestContext.Current.SendDiagnosticMessage($"sale: {Asked(sale)} of {sale.Count}");
        Assert.Equal(0, Asked(sale));
    }

    /// <summary>The opening import: one question for all its lines while nobody waits; with orders that wait, a row for each and one paced signal.</summary>
    [Fact]
    public async Task An_opening_of_500_lines_adds_one_query_and_with_waiting_orders_writes_one_row_each()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var headers = new[] { "Marka", "Kategori", "Ana kod", "Tam kod", "Miktar", "Birim", "Muhafaza durumu", "Raf kodu", "Lokasyon kodu", "Giriş tarihi" };
        var file = ExcelTestData.Xlsx(headers, [.. Enumerable.Range(1, Lines).Select(i => new[]
        {
            world.Brand.Name, world.Bearings.CodePrefix, "", $"ARR-{i:D4}", "2", world.Piece.Name, "", "A-01", world.Branch.Code, "",
        })]);

        using (var counter = new CommandCounter(factory, "InventoryDbContext"))
        {
            var report = await world.Admin.ImportAsync("acilis-stogu", file);
            Assert.True(report.Created == Lines, report.Describe());
            Assert.Equal(1, Asked(counter));
        }

        var products = await world.InventoryAsync(db => db.StockQuants.Where(q => q.BranchId == world.Branch.Id).Select(q => q.ProductId).Distinct().ToListAsync(Ct));
        Assert.Equal(Lines, products.Count);
        Assert.Empty(await world.NotificationsAsync());

        // Each has all there is of one product and waits for more of it.
        var orders = new List<Guid>();
        for (var i = 0; i < 3; i++)
        {
            orders.Add(await world.WriteOrderAsync(products[i], 5, 2));
        }

        orders.Add(await world.WriteOrderAsync(OrderPriority.Normal, null, (products[3], 5, 2), (products[4], 5, 2)));
        using var waiting = new CommandCounter(factory, "InventoryDbContext");
        await world.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [.. products.Select(p => new PostingLine(p, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: new NewBatch()))],
            Document: new DocumentRef(DocumentKind.OpeningImport, Guid.NewGuid())));

        Assert.Equal(orders.Order(), (await world.NotificationsAsync()).Select(n => n.DocumentId).Order());
        Assert.All(await world.NotificationsAsync(), n => Assert.Equal((NotificationKind.ArrivedGoods, 1), (n.Kind, n.Sequence)));
        var (_, pace, committed) = Assert.Single(factory.Signals, s => s.Signal.BranchIds.Contains(world.Branch.Id));
        Assert.Equal((LivePace.Bulk, 4), (pace, committed));
        Assert.InRange(Asked(waiting), 2, 12);
    }
}

/// <summary>Holds every posting's first attempt after its plan until as many as awaited are there, so all of them looked before any wrote.</summary>
public sealed class MeetingApiFactory : OtomasyonApiFactory
{
    internal MeetingProbe Probe { get; } = new();

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddSingleton<IPostingProbe>(Probe));
    }

    internal sealed class MeetingProbe : IPostingProbe
    {
        private readonly Lock gate = new();
        private TaskCompletionSource met = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int awaited;

        public void Await(int postings)
        {
            lock (gate)
            {
                (awaited, met) = (postings, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
            }
        }

        public Task AfterPlanAsync(CancellationToken cancellationToken)
        {
            lock (gate)
            {
                if (awaited == 0)
                {
                    return Task.CompletedTask;
                }

                if (--awaited == 0)
                {
                    met.SetResult();
                }

                return met.Task.WaitAsync(TimeSpan.FromSeconds(30), cancellationToken);
            }
        }
    }
}

/// <summary>Arrivals told of by several at once (T2-13, A1): no lock keeps them apart, only the sequence.</summary>
public sealed class NotificationArrivalConcurrencyTests(MeetingApiFactory factory) : IClassFixture<MeetingApiFactory>
{
    private const int Rounds = 10;

    /// <summary>Both saw that nothing had arrived, whether they bring the same product or two of the order's.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Two_entries_at_once_write_one_arrival(bool sameProduct)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        for (var round = 1; round <= Rounds; round++)
        {
            var first = (await world.BearingAsync()).Id;
            var second = sameProduct ? first : (await world.BearingAsync()).Id;
            var order = await world.WriteOrderAsync(OrderPriority.Normal, null, sameProduct ? [(first, 9, 0)] : [(first, 9, 0), (second, 9, 0)]);

            factory.Probe.Await(2);
            await StartLine.RunAsync(2, i => i == 0 ? world.ReceiveAsync(first, "A-01", 2) : world.ReceiveAsync(second, "A-02", 3));

            var row = Assert.Single(await world.NotificationsAsync(), n => n.DocumentId == order);
            Assert.Equal((NotificationKind.ArrivedGoods, 1), (row.Kind, row.Sequence));
            Assert.Equal((2m, 3m), (await world.QuantityAsync(first, "A-01"), await world.QuantityAsync(second, "A-02")));
            await world.AssertAllocationsAsync(first, second);
        }
    }

    /// <summary>Entries of several lines in opposite order, for several orders at once.</summary>
    [Fact]
    public async Task Many_entries_for_many_orders_write_one_arrival_each_and_all_goods_come_in()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 1; round <= Rounds; round++)
        {
            Guid[] products = [(await world.BearingAsync()).Id, (await world.BearingAsync()).Id, (await world.BearingAsync()).Id];
            var orders = new List<Guid>();
            for (var i = 0; i < 4; i++)
            {
                orders.Add(await world.WriteOrderAsync(OrderPriority.Normal, null, [.. products.Select(p => (p, 50m, 0m))]));
            }

            factory.Probe.Await(4);
            await StartLine.RunAsync(4, i => world.PostedAsync(new PostingRequest(
                MovementKind.Receipt,
                [.. (i % 2 == 0 ? products : products.Reverse()).Select(p => new PostingLine(p, 1, To: new StockTarget(world.Bin("A-01").Id), Batch: world.Bought()))])));

            var rows = (await world.NotificationsAsync()).Where(n => orders.Contains(n.DocumentId)).ToList();
            Assert.Equal(orders.Order(), rows.Select(n => n.DocumentId).Order());
            Assert.All(rows, n => Assert.Equal(1, n.Sequence));
            Assert.Equal([4m, 4m, 4m], await world.AssertAllocationsAsync(products));
        }
    }

    /// <summary>Two orders are cancelled at once, each with one of the products a third one waits for.</summary>
    [Fact]
    public async Task Two_cancelled_orders_at_once_write_one_arrival()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        factory.Probe.Await(0);
        for (var round = 1; round <= Rounds; round++)
        {
            Guid[] products = [(await world.BearingAsync()).Id, (await world.BearingAsync()).Id];
            var holders = new List<Guid>();
            foreach (var product in products)
            {
                await world.ReceiveAsync(product, "A-01", 2);
                holders.Add((await world.OrderedAsync((product, 2))).Header.Id);
            }

            var waits = (await world.OrderedAsync((products[0], 1), (products[1], 1))).Header.Id;

            await StartLine.RunAsync(2, i => world.CancelledAsync(holders[i]));

            Assert.Single(await world.NotificationsAsync(), n => n.DocumentId == waits);
        }
    }
}
