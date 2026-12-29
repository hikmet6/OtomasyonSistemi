using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Parties.Contracts;
using static Otomasyon.IntegrationTests.DistributionListTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-09, K7: a distribution list is a numbered document of its own. It writes no stock and holds no goods, an order is on one
/// open list at a time, and what became of its orders is read from their slips.
/// </summary>
public sealed class DistributionListTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 15;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01");

    private static async Task<(int Movements, int Slips, decimal Outgoing)> StockOfAsync(StockWorld world, params Guid[] orders) =>
        await world.InventoryAsync(async db => (
            await db.StockMovements.CountAsync(m => m.BranchId == world.Branch.Id, Ct),
            await db.DeliveryNotes.CountAsync(n => n.BranchId == world.Branch.Id, Ct),
            await db.StockQuants.Where(q => orders.Contains(q.DocumentId) && q.BinKind == BinKind.Outgoing).SumAsync(q => q.Quantity, Ct)));

    [Fact]
    public async Task A_list_of_three_orders_has_a_number_and_what_lay_ready_and_moves_nothing()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (p2, o2, _) = await world.PickedOrderAsync(3, 9);
        var (p3, o3, _) = await world.PickedOrderAsync(4, 4);
        await world.QuantitySetAsync(o3, p3, 1);
        var before = await StockOfAsync(world, o1, o2, o3);

        var list = await world.DistributedAsync(o2, o1, o3);

        Assert.Matches("^DL-\\d{6}$", list.Header.Code);
        Assert.Equal((true, 3, 0, world.Branch.Id), (list.Header.IsOpen, list.Header.OrderCount, list.Header.DeliveredCount, list.Header.BranchId));
        Assert.Equal([o2, o1, o3], list.Orders.Select(o => o.OrderId));
        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 5m), list.Of(o1, p1));
        Assert.Equal((DistributionState.NotDelivered, 3m, 0m, 3m), list.Of(o2, p2));
        // Of a lowered order only what the customer still gets.
        Assert.Equal((DistributionState.NotDelivered, 1m, 0m, 1m), list.Of(o3, p3));
        Assert.Equal(before, await StockOfAsync(world, o1, o2, o3));
        Assert.All((await world.OutgoingAsync()).Items, o => Assert.Equal((list.Header.Id, list.Header.Code), (o.ListId, o.ListCode)));
        Assert.Equal(list.Header.Code, (await world.ListAsync(list.Header.Id)).Header.Code);
    }

    [Fact]
    public async Task Goods_in_Ayrilanlar_are_not_on_the_list_and_an_order_with_nothing_picked_is_refused()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var waiting = await world.OrderedAsync((product, 2));

        using var refused = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [waiting.Header.Id]));

        Assert.Equal($"{waiting.Header.Code} için Gidecekler'de teslim edilecek mal yok.", await RefusedAsync(refused, HttpStatusCode.Conflict));

        // An order that was a reservation has its goods there, and they may be delivered, but nobody has picked them.
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header;
        await world.Admin.ActedAsync(reservation.Id, "convert", new ConvertOrderRequest(Key, reservation.Version));
        using var set = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [reservation.Id]));
        Assert.Equal($"{reservation.Code} için Gidecekler'de teslim edilecek mal yok.", await RefusedAsync(set, HttpStatusCode.Conflict));
    }

    /// <summary>One lock order: the orders by id, however the form names them, so while it waits for the first it holds no other.</summary>
    [Fact]
    public async Task A_list_waits_for_whoever_writes_one_of_its_orders()
    {
        var world = await WorldAsync();
        Guid[] orders = [.. new[] { (await world.PickedOrderAsync(1, 1)).Order, (await world.PickedOrderAsync(1, 1)).Order }.Order()];

        var answers = await world.WhileHeldAsync(
            $"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, ROWLOCK) WHERE Id = {orders[0]}",
            async db => Assert.Single(await db.Database.SqlQuery<Guid>(
                $"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, READPAST) WHERE Id = {orders[1]}").ToListAsync(Ct)),
            () => world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [orders[1], orders[0]])));

        Assert.Equal(HttpStatusCode.Created, answers[0].StatusCode);
        answers[0].Dispose();
    }

    [Fact]
    public async Task One_order_that_cannot_go_refuses_the_whole_list_and_takes_no_number()
    {
        var world = await WorldAsync();
        var other = await WorldAsync();
        var (_, good, _) = await world.PickedOrderAsync(1, 1);
        var (_, cancelled, _) = await world.PickedOrderAsync(1, 1);
        await world.CancelledAsync(cancelled);
        var (_, elsewhere, _) = await other.PickedOrderAsync(1, 1);
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 5);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 1)))).Order.Header;
        var first = await world.DistributedAsync(good);
        await world.ListClosedAsync(first.Header.Id);

        async Task<string?> WithAsync(Guid order)
        {
            using var response = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [good, order]));
            return await RefusedAsync(response, HttpStatusCode.Conflict);
        }

        Assert.EndsWith("iptal edilmiş; dağıtım listesine girmez.", await WithAsync(cancelled), StringComparison.Ordinal);
        Assert.Equal($"{reservation.Code} bir ayırma; dağıtım listesine yalnız sipariş girer.", await WithAsync(reservation.Id));
        const string missing = "Seçilen siparişlerden biri bu lokasyonda yok; listeyi yenileyin.";
        Assert.Equal((missing, missing), (await WithAsync(elsewhere), await WithAsync(Guid.NewGuid())));

        var next = await world.DistributedAsync(good);
        Assert.Equal(int.Parse(first.Header.Code[3..], null) + 1, int.Parse(next.Header.Code[3..], null));
    }

    [Fact]
    public async Task The_form_names_a_key_a_location_and_one_to_fifty_different_orders()
    {
        var world = await WorldAsync();
        var order = Guid.NewGuid();
        async Task<string?> SendAsync(string? key, params Guid[] orders)
        {
            using var response = await world.Admin.DistributeAsync(new CreateDistributionListRequest(key, world.Branch.Id, orders));
            return await RefusedAsync(response, HttpStatusCode.BadRequest);
        }

        Assert.Equal("İşlem anahtarı gerekli.", await SendAsync(null, order));
        Assert.Equal("En az bir sipariş seçin.", await SendAsync(Key));
        Assert.Equal("Bir sipariş listeye bir kez girer.", await SendAsync(Key, order, order));
        Assert.Equal("Bir listeye en çok 50 sipariş girer.", await SendAsync(Key, [.. Enumerable.Range(0, 51).Select(_ => Guid.NewGuid())]));
    }

    [Fact]
    public async Task An_order_on_an_open_list_goes_on_no_second_one_until_the_first_is_closed()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var first = await world.DistributedAsync(order);

        using var refused = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [order]));
        Assert.Equal(
            $"{first.Orders[0].Code} zaten açık {first.Header.Code} listesinde; önce o listeyi kapatın.", await RefusedAsync(refused, HttpStatusCode.Conflict));

        await world.DeliveredAsync(order, product, 3);
        var closed = await world.ListClosedAsync(first.Header.Id);
        Assert.Equal((false, (DistributionState.Partly, 5m, 3m, 0m)), (closed.Header.IsOpen, closed.Of(order, product)));
        Assert.Null((await world.OutgoingAsync()).Items.Single().ListId);

        var second = await world.DistributedAsync(order);
        Assert.Equal((DistributionState.NotDelivered, 2m, 0m, 2m), second.Of(order, product));
        await world.DeliveredAsync(order, product, 1);

        // The slip of before belongs to the first list, the one of now to the second.
        var (old, now) = (await world.ListAsync(first.Header.Id), await world.ListAsync(second.Header.Id));
        Assert.Equal((DistributionState.Partly, 5m, 3m, 0m), old.Of(order, product));
        Assert.Equal((DistributionState.Partly, 2m, 1m, 1m), now.Of(order, product));
        Assert.Equal([0, 0], (await world.Admin.ListsAsync($"branchId={world.Branch.Id}")).Items.Select(l => l.DeliveredCount));
        Assert.Single(old.Orders[0].Slips);
        Assert.Single(now.Orders[0].Slips);
        Assert.NotEqual(old.Orders[0].Slips[0].Code, now.Orders[0].Slips[0].Code);
    }

    [Fact]
    public async Task Two_devices_putting_one_order_on_a_list_at_the_same_moment_make_one_list()
    {
        var world = await WorldAsync();
        using var deadlocks = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var (_, first, _) = await world.PickedOrderAsync(1, 1);
            var (_, second, _) = await world.PickedOrderAsync(1, 1);

            // Named in opposite order: the locks are taken in one order all the same.
            var answers = await Task.WhenAll(
                world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [first, second])),
                world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [second, first])));

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
            Assert.Contains(" listesinde; önce o listeyi kapatın.", await RefusedAsync(answers.Single(a => a.StatusCode == HttpStatusCode.Conflict), HttpStatusCode.Conflict), StringComparison.Ordinal);
            Assert.Equal(1, await world.CountAsync($"SELECT COUNT(*) FROM inventory.DistributionListOrders WHERE OrderId = '{first}'"));
            Array.ForEach(answers, a => a.Dispose());
        }

        Assert.Empty(deadlocks.Lost);
    }

    [Fact]
    public async Task The_database_itself_keeps_an_order_on_one_open_list()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var (first, second) = (await world.DistributedAsync(order), await world.DistributedAsync(other));
        var insert = $"INSERT INTO inventory.DistributionListOrders (ListId, OrderId, Position, IsOpen) VALUES ('{second.Header.Id}', '{order}', 2, 1); SELECT 1";

        var refused = await Assert.ThrowsAsync<SqlException>(() => world.CountAsync(insert));
        Assert.Contains("IX_DistributionListOrders_OpenOrder", refused.Message, StringComparison.Ordinal);

        await world.ListClosedAsync(first.Header.Id);
        Assert.Equal(1, await world.CountAsync(insert));
    }

    /// <summary>Whoever writes the tables without the orders' locks meets the index; the form then says which list has the order.</summary>
    [Fact]
    public async Task An_order_put_on_a_list_past_the_locks_is_refused_with_the_name_of_that_list()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(other)).Header;
        var code = (await world.Admin.ReservationAsync(order)).Header.Code;

        var answers = await world.WhileHeldAsync(
            $"INSERT INTO inventory.DistributionListOrders (ListId, OrderId, Position, IsOpen) VALUES ({list.Id}, {order}, 2, 1); SELECT {order} AS [Value]",
            _ => Task.CompletedTask, commits: true, () => world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [order])));

        using var refused = Assert.Single(answers);
        Assert.Equal($"{code} zaten açık {list.Code} listesinde; önce o listeyi kapatın.", await RefusedAsync(refused, HttpStatusCode.Conflict));
    }

    /// <summary>Nothing is delivered to a passive customer, so the vehicle does not go there either.</summary>
    [Fact]
    public async Task An_order_of_a_passive_customer_goes_on_no_list()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var header = (await world.Admin.ReservationAsync(order)).Header;
        using (var passive = await world.Admin.PutAsJsonAsync(
            $"/api/parties/{header.PartyId}", new SavePartyRequest(header.PartyName, PartyKind.Company, IsCustomer: true, IsActive: false), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        using var refused = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [other, order]));

        Assert.Equal($"{header.Code} siparişinin carisi pasif; dağıtım listesine girmez.", await RefusedAsync(refused, HttpStatusCode.Conflict));
    }

    [Fact]
    public async Task The_same_form_sent_again_is_answered_with_the_list_it_made()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var form = new CreateDistributionListRequest(Key, world.Branch.Id, [order]);

        using var made = await world.Admin.DistributeAsync(form);
        using var again = await world.Admin.DistributeAsync(form);
        using var changed = await world.Admin.DistributeAsync(form with { OrderIds = [order, other] });

        var (first, second) = (await PickingTestData.ReadAsync<DistributionListDetail>(made), await PickingTestData.ReadAsync<DistributionListDetail>(again));
        Assert.Equal((HttpStatusCode.Created, HttpStatusCode.OK), (made.StatusCode, again.StatusCode));
        Assert.Equal((first.Header.Id, first.Header.Code), (second.Header.Id, second.Header.Code));
        Assert.Equal("Bu işlem anahtarı başka bir işlem için kullanıldı.", await RefusedAsync(changed, HttpStatusCode.Conflict));

        // Even when it is closed by then.
        await world.ListClosedAsync(first.Header.Id);
        using var late = await world.Admin.DistributeAsync(form);
        Assert.Equal((HttpStatusCode.OK, false), (late.StatusCode, (await PickingTestData.ReadAsync<DistributionListDetail>(late)).Header.IsOpen));
    }

    [Fact]
    public async Task The_same_form_sent_twice_at_once_makes_one_list()
    {
        var world = await WorldAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var (_, order, _) = await world.PickedOrderAsync(1, 1);
            var form = new CreateDistributionListRequest(Key, world.Branch.Id, [order]);

            var answers = await Task.WhenAll(world.Admin.DistributeAsync(form), world.Admin.DistributeAsync(form));

            var lists = await Task.WhenAll(answers.Select(PickingTestData.ReadAsync<DistributionListDetail>));
            Assert.Single(lists.Select(l => l.Header.Code).Distinct());
            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], answers.Select(a => a.StatusCode).Order());
            Array.ForEach(answers, a => a.Dispose());
        }
    }

    [Fact]
    public async Task What_happens_after_the_list_was_closed_does_not_change_how_it_looks()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (p2, o2, _) = await world.PickedOrderAsync(5, 5);
        var list = await world.DistributedAsync(o1, o2);
        var delivery = await world.DeliveredAsync(o1, p1, 5);
        var closed = await world.ListClosedAsync(list.Header.Id);
        Assert.NotNull(closed.Header.ClosedAt);

        await world.ReverseByApiAsync(delivery.Operation!.MovementId);
        await world.CancelledAsync(o2);
        var after = await world.ListAsync(list.Header.Id);

        Assert.Equal(((DistributionState.Delivered, 5m, 5m, 0m), (DistributionState.NotDelivered, 5m, 0m, 0m)), (after.Of(o1, p1), after.Of(o2, p2)));
        Assert.Equal(closed.Header.ClosedAt, after.Header.ClosedAt);
        // The goods are there again, for a new list.
        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 5m), (await world.DistributedAsync(o1)).Of(o1, p1));
        // Closing it again answers with the list as it is.
        Assert.Equal(closed.Header.ClosedAt, (await world.ListClosedAsync(list.Header.Id)).Header.ClosedAt);
    }

    [Fact]
    public async Task On_an_open_list_an_undone_delivery_is_no_delivery_and_a_cancelled_order_says_so()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (p2, o2, _) = await world.PickedOrderAsync(5, 5);
        var (_, o3, _) = await world.PickedOrderAsync(1, 1);
        var list = await world.DistributedAsync(o1, o2, o3);

        var delivery = await world.DeliveredAsync(o1);
        await world.CancelledAsync(o2);
        var shown = await world.ListAsync(list.Header.Id);
        Assert.Equal(((DistributionState.Delivered, 5m, 5m, 0m), (DistributionState.Cancelled, 5m, 0m, 0m)), (shown.Of(o1, p1), shown.Of(o2, p2)));
        Assert.Equal([1, 0, 0], shown.Orders.Select(o => o.Slips.Count));
        Assert.Equal(1, shown.Header.DeliveredCount);

        await world.ReverseByApiAsync(delivery.Operation!.MovementId);
        shown = await world.ListAsync(list.Header.Id);
        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 5m), shown.Of(o1, p1));
        Assert.Empty(shown.Orders[0].Slips);
    }

    [Fact]
    public async Task What_may_be_delivered_now_is_what_the_list_has_left_and_no_more_than_the_order_gives()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 9);
        var list = await world.DistributedAsync(order);

        // More is wanted and picked since: it is not on the list.
        await world.QuantitySetAsync(order, product, 9);
        var pick = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(pick.Header.Id, new PickLineRequest(pick.Lines[0].Id, world.Bin("A-01").Id, 4));
        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 5m), (await world.ListAsync(list.Header.Id)).Of(order, product));

        await world.QuantitySetAsync(order, product, 2);
        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 2m), (await world.ListAsync(list.Header.Id)).Of(order, product));
    }

    [Fact]
    public async Task The_lists_show_the_open_ones_first_and_are_found_by_code_order_and_customer()
    {
        var world = await WorldAsync();
        var (_, o1, _) = await world.PickedOrderAsync(1, 1);
        var (_, o2, _) = await world.PickedOrderAsync(1, 1);
        var (_, o3, _) = await world.PickedOrderAsync(1, 1);
        var (a, b, c) = (await world.DistributedAsync(o1), await world.DistributedAsync(o2), await world.DistributedAsync(o3));
        await world.ListClosedAsync(c.Header.Id);
        var at = $"branchId={world.Branch.Id}";
        async Task<IEnumerable<Guid>> FindAsync(string query) => (await world.Admin.ListsAsync($"{at}{query}")).Items.Select(l => l.Id);

        Assert.Equal([b.Header.Id, a.Header.Id, c.Header.Id], await FindAsync(string.Empty));
        Assert.Equal([b.Header.Id, a.Header.Id], await FindAsync("&open=true"));
        Assert.Equal([c.Header.Id], await FindAsync("&open=false"));
        Assert.Equal([a.Header.Id], await FindAsync("&code=" + a.Header.Code.ToLowerInvariant()));
        Assert.Equal([b.Header.Id], await FindAsync("&code=" + b.Orders[0].Code));
        Assert.Equal([a.Header.Id], await FindAsync("&partyId=" + a.Orders[0].PartyId));
        Assert.Equal((3, 1), ((await world.Admin.ListsAsync($"{at}&take=1")).Total, (await world.Admin.ListsAsync($"{at}&take=1")).Items.Count));
    }

    [Fact]
    public async Task A_closed_list_deleted_in_the_database_takes_nothing_else_with_it_and_its_number_does_not_come_back()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var list = await world.DistributedAsync(order);
        await world.DeliveredAsync(order, product, 2);
        await world.ListClosedAsync(list.Header.Id);
        var before = (await StockOfAsync(world, order), (await world.Admin.ReservationAsync(order)).State(product));

        await world.CountAsync($"DELETE FROM inventory.DistributionLists WHERE Id = '{list.Header.Id}'; SELECT 1");

        Assert.Equal(0, await world.CountAsync(
            $"SELECT (SELECT COUNT(*) FROM inventory.DistributionListOrders WHERE ListId = '{list.Header.Id}') + (SELECT COUNT(*) FROM inventory.DistributionListItems WHERE ListId = '{list.Header.Id}')"));
        var detail = await world.Admin.ReservationAsync(order);
        Assert.Equal(before, (await StockOfAsync(world, order), detail.State(product)));
        Assert.Single(detail.DeliveryNotes);
        Assert.NotEqual(list.Header.Code, (await world.DistributedAsync(order)).Header.Code);
        // Nothing outside the list's own tables refers to it.
        Assert.Equal(0, await world.CountAsync(
            "SELECT COUNT(*) FROM sys.foreign_keys WHERE OBJECT_NAME(referenced_object_id) LIKE 'DistributionList%' AND OBJECT_NAME(parent_object_id) NOT LIKE 'DistributionList%'"));
    }

    [Fact]
    public async Task The_migration_goes_back_only_while_there_is_no_list()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        Task<int> TablesAsync() => ReportingModuleTests.ScalarAsync(own, "SELECT COUNT(*) FROM sys.tables WHERE name LIKE 'DistributionList%'");
        await TransferTableTests.MigrateAsync(own, "_AddOrderTransfers");
        Assert.Equal(0, await TablesAsync());
        await TransferTableTests.MigrateAsync(own, null);
        Assert.Equal(3, await TablesAsync());
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        await world.DistributedAsync(order);

        var refused = await Assert.ThrowsAsync<SqlException>(() => TransferTableTests.MigrateAsync(own, "_AddOrderTransfers"));

        Assert.Equal((50008, 3), (refused.Number, await TablesAsync()));
    }

    [Fact]
    public async Task Who_may_not_deliver_or_does_not_work_there_makes_and_closes_no_list()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var (_, second, _) = await world.PickedOrderAsync(1, 1);
        var list = await world.DistributedAsync(order);
        string[] view = [InventoryPermissions.ReservationsView], deliver = [.. view, InventoryPermissions.ReservationsDeliver];
        var warehouse = await world.OperatorAsync(view);
        var onlyLooks = await world.OperatorAsync(deliver, Modules.Identity.Contracts.BranchAccessLevel.View);
        var stranger = await (await WorldAsync()).OperatorAsync(deliver);
        var form = new CreateDistributionListRequest(Key, world.Branch.Id, [second]);

        foreach (var client in new[] { warehouse, onlyLooks, stranger })
        {
            using var made = await client.DistributeAsync(form);
            using var closed = await client.CloseListAsync(list.Header.Id);
            Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (made.StatusCode, closed.StatusCode));
        }

        // The depot reads the list; it may neither deliver nor is it told an address.
        var read = await warehouse.GetFromJsonAsync<DistributionListDetail>($"/api/distribution-lists/{list.Header.Id}", Ct);
        Assert.Equal((true, 1), (read!.CanOperate, read.Orders.Count));
        Assert.False((await onlyLooks.GetFromJsonAsync<DistributionListDetail>($"/api/distribution-lists/{list.Header.Id}", Ct))!.CanOperate);
        using var hidden = await stranger.GetAsync($"/api/distribution-lists/{list.Header.Id}", Ct);
        using var elsewhere = await stranger.GetAsync($"/api/distribution-lists?branchId={world.Branch.Id}", Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (hidden.StatusCode, elsewhere.StatusCode));
        Assert.Empty((await stranger.ListsAsync(string.Empty)).Items);
        using var none = await world.Admin.GetAsync($"/api/distribution-lists/{Guid.NewGuid()}", Ct);
        Assert.Equal(HttpStatusCode.NotFound, none.StatusCode);
        Assert.True((await world.ListAsync(list.Header.Id)).Header.IsOpen);
    }
}
