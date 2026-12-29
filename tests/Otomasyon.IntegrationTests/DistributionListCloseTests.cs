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
        await world.DeliveredAsync(o1, p1, 2);

        // Three of the five on the paper did not go, so somebody looks at the list and closes it.
        var shown = await world.ListAsync(list);
        Assert.Equal((true, 1, (DistributionState.Partly, 5m, 2m, 0m)), (shown.Header.IsOpen, shown.Header.DeliveredCount, shown.Of(o1, p1)));
        Assert.False((await world.ListClosedAsync(list)).Header.IsOpen);
    }

    [Fact]
    public async Task The_closing_delivery_sent_again_is_answered_as_it_was_written()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        var list = (await world.DistributedAsync(order)).Header.Id;
        var form = new DeliverOrderRequest(Key, [new DeliverLine(product, 5)]);
        var first = await world.Admin.ActedAsync(order, "deliver", form);
        var closed = await world.ListAsync(list);

        var again = await world.Admin.ActedAsync(order, "deliver", form);

        Assert.Equal((first.Operation!.DeliveryNoteCode, true), (again.Operation!.DeliveryNoteCode, again.Operation.AlreadyPosted));
        var after = await world.ListAsync(list);
        Assert.Equal((false, closed.Header.ClosedAt, 1), (after.Header.IsOpen, after.Header.ClosedAt, after.Orders[0].Slips.Count));
    }

    /// <summary>Without a race: neither of the two sees the other one's slip before it holds the list, and the second closes it.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_last_two_settled_at_the_same_moment_close_the_list(bool cancels)
    {
        var world = await WorldAsync();
        var (_, o1, _) = await world.PickedOrderAsync(1, 1);
        var (_, o2, _) = await world.PickedOrderAsync(1, 1);
        var list = (await world.DistributedAsync(o1, o2)).Header.Id;

        var answers = await world.WhileHeldAsync(
            ListRow(list), () => DeliverAsync(world, o1), () => cancels ? CancelAsync(world, o2) : DeliverAsync(world, o2));

        Assert.All(answers, a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
        var closed = await world.ListAsync(list);
        Assert.Equal((false, cancels ? 1 : 2), (closed.Header.IsOpen, closed.Header.DeliveredCount));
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
            var list = (await world.DistributedAsync(o1, o2, o3)).Header.Id;
            var version = await world.VersionAsync(o3);

            var answers = await Task.WhenAll(
                world.Admin.PostAsJsonAsync($"/api/orders/{o1}/deliver", new DeliverOrderRequest(Key, [new DeliverLine(p1, 2)]), Ct),
                DeliverAsync(world, o2),
                world.Admin.PostAsJsonAsync($"/api/orders/{o3}/cancel", new CancelOrderRequest(Key, version, null), Ct),
                world.Admin.CloseListAsync(list),
                world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, [o1])));

            Assert.All(answers.Take(4), a => Assert.Equal(HttpStatusCode.OK, a.StatusCode));
            Assert.Contains(answers[4].StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict });
            var (old, made) = (await world.ListAsync(list), answers[4].StatusCode == HttpStatusCode.Created ? await PickingTestData.ReadAsync<DistributionListDetail>(answers[4]) : null);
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
