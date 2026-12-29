using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Distribution;
using static Otomasyon.IntegrationTests.DistributionListTestData;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-09, K7, K8: a list closes by itself in the delivery or the cancellation that settles its last order, and never stands in the
/// way of either.
/// </summary>
public sealed class DistributionListCloseTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 15;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01");

    private static FormattableString ListRow(Guid list) => $"SELECT Id AS [Value] FROM inventory.DistributionLists WITH (UPDLOCK, ROWLOCK) WHERE Id = {list}";

    private static Task<HttpResponseMessage> DeliverAsync(StockWorld world, Guid order) =>
        world.Admin.PostAsJsonAsync($"/api/orders/{order}/deliver", new DeliverOrderRequest(Key), Ct);

    private static async Task<HttpResponseMessage> CancelAsync(StockWorld world, Guid order) =>
        await world.Admin.PostAsJsonAsync($"/api/orders/{order}/cancel", new CancelOrderRequest(Key, await world.VersionAsync(order), null), Ct);

    private static async Task<HttpResponseMessage> LowerAsync(StockWorld world, Guid order, Guid product, decimal quantity) =>
        await world.Admin.PostAsJsonAsync(
            $"/api/orders/{order}/quantities", new ChangeOrderQuantitiesRequest(Key, await world.VersionAsync(order), [new OrderQuantity(product, quantity)]), Ct);

    [Fact]
    public async Task Each_delivery_has_its_slip_and_the_last_one_closes_the_list()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (p2, o2, _) = await world.PickedOrderAsync(5, 5);
        var (p3, o3, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(o1, o2, o3)).Header.Id;

        var slips = new[] { (await world.DeliveredAsync(o1)).Operation!.DeliveryNoteCode, (await world.DeliveredAsync(o2)).Operation!.DeliveryNoteCode };
        await world.DeliveredAsync(o3, p3, 2);
        var open = await world.ListAsync(list);
        Assert.Equal((true, 2), (open.Header.IsOpen, open.Header.DeliveredCount));
        Assert.Equal(slips, open.Orders.Take(2).Select(o => Assert.Single(o.Slips).Code));
        Assert.Equal((DistributionState.Partly, 5m, 2m, 3m), open.Of(o3, p3));

        var last = await world.DeliveredAsync(o3, p3, 3);
        var closed = await world.ListAsync(list);
        Assert.Equal((false, 3), (closed.Header.IsOpen, closed.Header.DeliveredCount));
        Assert.Equal(closed.Header.CreatedByName, closed.Header.ClosedByName);
        Assert.Equal((DistributionState.Delivered, 5m, 5m, 0m), closed.Of(o3, p3));
        Assert.Equal(2, closed.Orders[2].Slips.Count);
        Assert.Equal((DistributionState.Delivered, DistributionState.Delivered), (closed.Of(o1, p1).State, closed.Of(o2, p2).State));

        // Undone afterwards, the closed list says as before that the goods were given.
        await world.ReverseByApiAsync(last.Operation!.MovementId);
        var after = await world.ListAsync(list);
        Assert.Equal((false, (DistributionState.Delivered, 5m, 5m, 0m)), (after.Header.IsOpen, after.Of(o3, p3)));
    }

    [Fact]
    public async Task Cancelling_what_is_left_closes_the_list_and_says_so()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (p2, o2, _) = await world.PickedOrderAsync(5, 5);
        var (p3, o3, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(o1, o2, o3)).Header.Id;

        await world.CancelledAsync(o1);
        await world.DeliveredAsync(o2);
        await world.DeliveredAsync(o3, p3, 1);
        Assert.True((await world.ListAsync(list)).Header.IsOpen);
        await world.CancelledAsync(o3);

        var closed = await world.ListAsync(list);
        Assert.Equal((false, 1), (closed.Header.IsOpen, closed.Header.DeliveredCount));
        Assert.Equal((DistributionState.Cancelled, DistributionState.Delivered, DistributionState.Partly), (closed.Of(o1, p1).State, closed.Of(o2, p2).State, closed.Of(o3, p3).State));
    }

    /// <summary>More was picked for the order since: without its list the second device would give the five on the paper once more.</summary>
    [Fact]
    public async Task What_the_list_has_is_delivered_from_it_once()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(order, other)).Header.Id;
        await world.PickedMoreAsync(order, product, 5, wanted: 10);
        var name = (await world.ListAsync(list)).Orders[0].Goods[0].Designation;

        using var some = await world.DeliverFromAsync(list, order, new DeliverLine(product, 2));
        Assert.Equal(HttpStatusCode.OK, some.StatusCode);
        using var tooMuch = await world.DeliverFromAsync(list, order, new DeliverLine(product, 2), new DeliverLine(product, 2));
        Assert.Equal($"{name}: listede 3 kaldı, 4 istendi. Miktara yeniden bakın.", await RefusedAsync(tooMuch, HttpStatusCode.Conflict));
        using var rest = await world.DeliverFromAsync(list, order, new DeliverLine(product, 3));
        Assert.Equal(HttpStatusCode.OK, rest.StatusCode);
        using var again = await world.DeliverFromAsync(list, order, new DeliverLine(product, 3));

        Assert.Equal($"{name}: listedeki mal teslim edildi. Miktara yeniden bakın.", await RefusedAsync(again, HttpStatusCode.Conflict));
        Assert.Equal((DistributionState.Delivered, 5m, 5m, 0m), (await world.ListAsync(list)).Of(order, product));
        // The other five are the order's own business, as before.
        await world.DeliveredAsync(order, product, 5);
    }

    [Fact]
    public async Task Two_devices_delivering_one_order_from_its_list_at_the_same_moment_deliver_it_once()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var (_, other, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(order, other)).Header.Id;
        await world.PickedMoreAsync(order, product, 5, wanted: 10);

        var answers = await world.WhileHeldAsync(
            $"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, ROWLOCK) WHERE Id = {order}",
            () => world.DeliverFromAsync(list, order, new DeliverLine(product, 5)), () => world.DeliverFromAsync(list, order, new DeliverLine(product, 5)));

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Select(a => a.StatusCode).Order());
        Assert.Equal((DistributionState.Delivered, 5m, 5m, 0m), (await world.ListAsync(list)).Of(order, product));
        Array.ForEach(answers, a => a.Dispose());
    }

    [Fact]
    public async Task Nothing_is_delivered_from_a_list_that_is_closed_or_does_not_have_it()
    {
        const string gone = "Bu sipariş açık bir dağıtım listesinde değil; liste kapanmış olabilir. Listeyi yenileyin.";
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var (foreign, other, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(order)).Header.Id;
        var second = (await world.DistributedAsync(other)).Header.Id;

        using var elsewhere = await world.DeliverFromAsync(second, order, new DeliverLine(product, 1));
        Assert.Equal(gone, await RefusedAsync(elsewhere, HttpStatusCode.Conflict));
        using var nowhere = await world.DeliverFromAsync(Guid.NewGuid(), order, new DeliverLine(product, 1));
        Assert.Equal(gone, await RefusedAsync(nowhere, HttpStatusCode.Conflict));

        // A product the order got after the list was made is on the order and not on the list.
        await world.ReceiveAsync(foreign, "A-01", 1);
        await world.Admin.ActedAsync(order, "lines", new AddOrderLinesRequest(Key, [new OperationLine(foreign, 1)]) { Version = await world.VersionAsync(order) });
        var picks = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(picks.Header.Id, new PickLineRequest(picks.Lines[0].Id, world.Bin("A-01").Id, 1));
        using var added = await world.DeliverFromAsync(list, order, new DeliverLine(foreign, 1));
        Assert.EndsWith("bu listede yok. Miktara yeniden bakın.", await RefusedAsync(added, HttpStatusCode.Conflict), StringComparison.Ordinal);

        await world.ListClosedAsync(list);
        using var closed = await world.DeliverFromAsync(list, order, new DeliverLine(product, 1));
        Assert.Equal(gone, await RefusedAsync(closed, HttpStatusCode.Conflict));
        Assert.Equal(0, await world.CountAsync($"SELECT COUNT(*) FROM inventory.DeliveryNotes WHERE OrderId = '{order}'"));
    }

    [Fact]
    public async Task An_order_lowered_after_the_list_gives_only_what_it_still_wants_and_the_others_are_not_held_up()
    {
        var world = await WorldAsync();
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (_, o2, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(o1, o2)).Header.Id;
        await world.QuantitySetAsync(o1, p1, 2);

        using var tooMuch = await world.Admin.PostAsJsonAsync($"/api/orders/{o1}/deliver", new DeliverOrderRequest(Key, [new DeliverLine(p1, 5)]), Ct);
        Assert.False(tooMuch.IsSuccessStatusCode);
        await world.DeliveredAsync(o2);
        await world.DeliveredAsync(o1, p1, 1);
        Assert.True((await world.ListAsync(list)).Header.IsOpen);
        await world.DeliveredAsync(o1, p1, 1);

        // Three of the five on the paper did not go, and nobody wants them any more: nothing of the list is to come.
        var shown = await world.ListAsync(list);
        Assert.Equal((false, 1, (DistributionState.Partly, 5m, 2m, 0m)), (shown.Header.IsOpen, shown.Header.DeliveredCount, shown.Of(o1, p1)));
    }

    /// <summary>The lowering itself settles the order when what is wanted was given before; one product still wanted keeps the list open.</summary>
    [Fact]
    public async Task An_order_lowered_to_what_was_delivered_closes_its_list()
    {
        var world = await WorldAsync();
        var (p1, p2) = ((await world.BearingAsync()).Id, (await world.BearingAsync()).Id);
        await world.ReceiveAsync(p1, "A-01", 5);
        await world.ReceiveAsync(p2, "A-01", 5);
        var order = (await world.OrderedAsync((p1, 5), (p2, 5))).Header.Id;
        var picks = await world.Admin.PickListOpenedAsync(order);
        foreach (var line in picks.Lines)
        {
            await world.Admin.PickedAsync(picks.Header.Id, new PickLineRequest(line.Id, world.Bin("A-01").Id, 5));
        }

        var list = (await world.DistributedAsync(order)).Header.Id;
        await world.DeliveredAsync(order, p1, 2);
        await world.QuantitySetAsync(order, p1, 2);
        Assert.True((await world.ListAsync(list)).Header.IsOpen); // the other product is still to come
        await world.QuantitySetAsync(order, p2, 0);

        var closed = await world.ListAsync(list);
        Assert.Equal((false, (DistributionState.Partly, 5m, 2m, 0m), (DistributionState.Partly, 5m, 0m, 0m)), (closed.Header.IsOpen, closed.Of(order, p1), closed.Of(order, p2)));
    }

    /// <summary>What the customer had before the list was made counts too: three listed after two were given, and then only two are wanted.</summary>
    [Fact]
    public async Task What_was_delivered_before_the_list_settles_a_lowered_order_too()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        await world.DeliveredAsync(order, product, 2);
        var list = (await world.DistributedAsync(order)).Header.Id;
        await world.QuantitySetAsync(order, product, 3);
        Assert.True((await world.ListAsync(list)).Header.IsOpen);
        await world.QuantitySetAsync(order, product, 2);

        var closed = await world.ListAsync(list);
        Assert.Equal((false, (DistributionState.NotDelivered, 3m, 0m, 0m)), (closed.Header.IsOpen, closed.Of(order, product)));
    }

    [Fact]
    public async Task The_closing_delivery_sent_again_is_answered_as_it_was_written()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(order)).Header.Id;
        var form = new DeliverOrderRequest(Key, [new DeliverLine(product, 5)]) { DistributionListId = list };
        var first = await world.Admin.ActedAsync(order, "deliver", form);
        var closed = await world.ListAsync(list);
        Assert.False(closed.Header.IsOpen);

        var again = await world.Admin.ActedAsync(order, "deliver", form);

        Assert.Equal((first.Operation!.DeliveryNoteCode, true), (again.Operation!.DeliveryNoteCode, again.Operation.AlreadyPosted));
        var after = await world.ListAsync(list);
        Assert.Equal((false, closed.Header.ClosedAt, 1), (after.Header.IsOpen, after.Header.ClosedAt, after.Orders[0].Slips.Count));

        // The list is part of what the key stands for.
        using var other = await world.Admin.PostAsJsonAsync($"/api/orders/{order}/deliver", form with { DistributionListId = null }, Ct);
        Assert.Equal(Otomasyon.Modules.Inventory.Stock.StockPosting.KeyReusedMessage, await RefusedAsync(other, HttpStatusCode.Conflict));
    }

    /// <summary>Both are sent before either is written: the one that finds the list closed by the other is answered with its slip.</summary>
    [Fact]
    public async Task The_closing_delivery_sent_twice_at_once_is_answered_twice()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(order)).Header.Id;
        await world.PickedMoreAsync(order, product, 5, wanted: 10);
        var form = new DeliverOrderRequest(Key, [new DeliverLine(product, 5)]) { DistributionListId = list };
        Task<HttpResponseMessage> SendAsync() => world.Admin.PostAsJsonAsync($"/api/orders/{order}/deliver", form, Ct);

        var answers = await world.WhileHeldAsync($"SELECT Id AS [Value] FROM inventory.Reservations WITH (UPDLOCK, ROWLOCK) WHERE Id = {order}", SendAsync, SendAsync);

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        Assert.Equal((DistributionState.Delivered, 5m, 5m, 0m), (await world.ListAsync(list)).Of(order, product));
        Array.ForEach(answers, a => a.Dispose());
    }

    /// <summary>Without a race: neither of the two sees the other one's slip before it holds the list, and the second closes it.</summary>
    [Theory]
    [InlineData("delivers", 2)]
    [InlineData("cancels", 1)]
    [InlineData("lowers", 1)]
    public async Task The_last_two_settled_at_the_same_moment_close_the_list(string other, int delivered)
    {
        var world = await WorldAsync();
        var (_, o1, _) = await world.PickedOrderAsync(1, 1);
        var (p2, o2, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(o1, o2)).Header.Id;
        await world.DeliveredAsync(o2, p2, 1);

        var answers = await world.WhileHeldAsync(ListRow(list), () => DeliverAsync(world, o1), () => other switch
        {
            "cancels" => CancelAsync(world, o2),
            "lowers" => LowerAsync(world, o2, p2, 1),
            _ => DeliverAsync(world, o2),
        });

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        var closed = await world.ListAsync(list);
        Assert.Equal((false, delivered), (closed.Header.IsOpen, closed.Header.DeliveredCount));
        Array.ForEach(answers, a => a.Dispose());
    }

    /// <summary>Everything that touches a list at once: none of them fails or loses a deadlock to another.</summary>
    [Fact]
    public async Task Deliveries_a_cancellation_a_closing_and_a_new_list_do_not_hold_each_other()
    {
        var world = await WorldAsync();
        using var deadlocks = await DeadlockWatch.StartAsync(world);
        for (var round = 0; round < Rounds; round++)
        {
            var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
            var (_, o2, _) = await world.PickedOrderAsync(1, 1);
            var (_, o3, _) = await world.PickedOrderAsync(1, 1);
            var (p4, o4, _) = await world.PickedOrderAsync(5, 5);
            var list = (await world.DistributedAsync(o1, o2, o3, o4)).Header.Id;
            await world.DeliveredAsync(o4, p4, 1);
            var version = await world.VersionAsync(o3);

            var answers = await Task.WhenAll(
                LowerAsync(world, o4, p4, 1),
                world.Admin.PostAsJsonAsync($"/api/orders/{o1}/deliver", new DeliverOrderRequest(Key, [new DeliverLine(p1, 2)]), Ct),
                DeliverAsync(world, o2),
                world.Admin.PostAsJsonAsync($"/api/orders/{o3}/cancel", new CancelOrderRequest(Key, version, null), Ct),
                world.Admin.CloseListAsync(list),
                world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [o1])));

            Assert.All(answers.Take(5), a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
            Assert.Contains(answers[5].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
            var (old, made) = (await world.ListAsync(list), answers[5].StatusCode == HttpStatusCode.Created ? await PickingTestData.ReadAsync<DistributionListDetail>(answers[5]) : null);
            Assert.False(old.Header.IsOpen);

            // The slip belongs to one of the two lists, or to none when it was written between them.
            var given = old.Of(o1, p1).Delivered + (made is null ? 0m : (await world.ListAsync(made.Header.Id)).Of(o1, p1).Delivered);
            Assert.Contains(given, new[] { 0m, 2m });
            Assert.False(made is not null && given == 0m && made.Of(o1, p1).Quantity == 5m, "A list of five does not say that two of them were given.");
            Array.ForEach(answers, a => a.Dispose());
        }

        Assert.Empty(deadlocks.Lost);
    }

    /// <summary>A delivery made while the list was open and one made before it, on a server whose clock was set back meanwhile.</summary>
    [Fact]
    public async Task A_clock_set_back_loses_no_delivery_of_the_list()
    {
        await using var own = new ClockApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var (p1, o1, _) = await world.PickedOrderAsync(5, 5);
        var (_, o2, _) = await world.PickedOrderAsync(1, 1);
        await world.DeliveredAsync(o1, p1, 1);
        own.Clock.Offset = TimeSpan.FromMinutes(-10);
        var list = (await world.DistributedAsync(o1, o2)).Header.Id;
        Assert.Equal((DistributionState.NotDelivered, 4m, 0m, 4m), (await world.ListAsync(list)).Of(o1, p1));

        own.Clock.Offset = TimeSpan.FromMinutes(10);
        await world.DeliveredAsync(o1);
        own.Clock.Offset = TimeSpan.FromMinutes(5);
        await world.CancelledAsync(o2);

        var closed = await world.ListAsync(list);
        Assert.Equal((false, 1, DistributionState.Delivered), (closed.Header.IsOpen, closed.Header.DeliveredCount, closed.Of(o1, p1).State));
    }

    /// <summary>The clock goes back after the list was made: what is delivered from it is still its own, and closes it.</summary>
    [Fact]
    public async Task A_delivery_written_with_an_earlier_time_than_its_list_is_the_lists()
    {
        await using var own = new ClockApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        own.Clock.Offset = TimeSpan.FromMinutes(10);
        var list = (await world.DistributedAsync(order)).Header.Id;
        own.Clock.Offset = TimeSpan.Zero;

        using var given = await world.DeliverFromAsync(list, order, new DeliverLine(product, 2));
        Assert.Equal((true, (DistributionState.Partly, 5m, 2m, 3m)), ((await world.ListAsync(list)).Header.IsOpen, (await world.ListAsync(list)).Of(order, product)));
        await world.DeliveredAsync(order);

        Assert.Equal((false, (DistributionState.Delivered, 5m, 5m, 0m)), ((await world.ListAsync(list)).Header.IsOpen, (await world.ListAsync(list)).Of(order, product)));
    }

    /// <summary>The clock goes back after a list was closed: what is delivered from the next one does not change how the closed one looks.</summary>
    [Fact]
    public async Task A_list_made_with_an_earlier_time_than_the_closing_of_the_last_one_shares_no_delivery_with_it()
    {
        await using var own = new ClockApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var first = (await world.DistributedAsync(order)).Header.Id;
        own.Clock.Offset = TimeSpan.FromMinutes(10);
        await world.ListClosedAsync(first);
        own.Clock.Offset = TimeSpan.Zero;
        var second = (await world.DistributedAsync(order)).Header.Id;
        await world.DeliveredAsync(order);

        Assert.Equal((DistributionState.NotDelivered, 5m, 0m, 0m), (await world.ListAsync(first)).Of(order, product));
        Assert.Equal((DistributionState.Delivered, 5m, 5m, 0m), (await world.ListAsync(second)).Of(order, product));
    }

    /// <summary>Eight wanted, four on the vehicle: the other four are given at the counter from the shelf, and the vehicle's are still to come.</summary>
    [Fact]
    public async Task What_the_counter_gives_from_a_shelf_is_not_of_the_list()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 8);
        var order = (await world.OrderedAsync((product, 8))).Header.Id;
        var picks = await world.Admin.PickListOpenedAsync(order);
        await world.Admin.PickedAsync(picks.Header.Id, new PickLineRequest(picks.Lines[0].Id, world.Bin("A-01").Id, 4));
        var list = (await world.DistributedAsync(order)).Header.Id;

        await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 4) { FromBinId = world.Bin("A-01").Id }]));
        var open = await world.ListAsync(list);
        Assert.Equal((true, (DistributionState.NotDelivered, 4m, 0m, 4m), 0), (open.Header.IsOpen, open.Of(order, product), open.Orders[0].Slips.Count));

        // From the list nothing goes that is not on the vehicle.
        using var shelf = await world.Admin.PostAsJsonAsync(
            $"/api/orders/{order}/deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 1) { FromBinId = world.Bin("A-01").Id }]) { DistributionListId = list }, Ct);
        Assert.Equal("Dağıtım listesinden teslimde mal raftan verilmez.", await RefusedAsync(shelf, HttpStatusCode.BadRequest));

        using var given = await world.DeliverFromAsync(list, order, new DeliverLine(product, 4));
        Assert.Equal(HttpStatusCode.OK, given.StatusCode);
        var closed = await world.ListAsync(list);
        Assert.Equal((false, (DistributionState.Delivered, 4m, 4m, 0m), 1), (closed.Header.IsOpen, closed.Of(order, product), closed.Orders[0].Slips.Count));
    }

    /// <summary>The time of the closing belongs to the list, the time of its making does not: two lists one after the other share no slip.</summary>
    [Fact]
    public void Events_at_the_same_instant_belong_to_the_list_that_ends_there()
    {
        var at = DateTimeOffset.UnixEpoch.AddDays(1);
        Assert.Equal((true, false, true), (
            DistributionListRules.IsWithin(at, at.AddTicks(-1), at),
            DistributionListRules.IsWithin(at, at, null),
            DistributionListRules.IsWithin(at.AddTicks(1), at, null)));
    }

    [Fact]
    public async Task The_depot_that_reads_the_list_delivers_none_of_it()
    {
        var world = await WorldAsync();
        var (_, order, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(order)).Header.Id;
        var warehouse = await world.OperatorAsync([InventoryPermissions.ReservationsView, PickListPermissions.Execute]);

        using var refused = await warehouse.PostAsJsonAsync($"/api/orders/{order}/deliver", new DeliverOrderRequest(Key), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        var read = await warehouse.GetFromJsonAsync<DistributionListDetail>($"/api/distribution-lists/{list}", Ct);
        Assert.True(read!.Header.IsOpen);
        // Slips need their own right, their numbers too.
        await world.DeliveredAsync(order);
        read = await warehouse.GetFromJsonAsync<DistributionListDetail>($"/api/distribution-lists/{list}", Ct);
        Assert.Equal((false, DistributionState.Delivered, 0), (read!.Header.IsOpen, read.Orders[0].State, read.Orders[0].Slips.Count));
    }

    [Fact]
    public async Task The_database_reads_what_was_committed_without_waiting_for_who_writes()
    {
        var world = await WorldAsync();

        // The closing rests on it: under the list's lock it reads the other orders and waits for none of them.
        Assert.Equal(1, await world.CountAsync("SELECT CAST(is_read_committed_snapshot_on AS int) FROM sys.databases WHERE name = DB_NAME()"));
    }
}
