using System.Net;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-09, K5: "Rafa koy" writes one batch and condition of the goods to a shelf, in the condition they came back in, and never
/// more than the order does not want.
/// </summary>
public sealed class PutBackMoveTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "A-01", "A-02");

    private static ReturnOrderRequest Unwanted(params ReturnLine[] lines) => new(Key, lines) { OnlyUnwanted = true };

    private static async Task<(HttpStatusCode Status, string? Title)> RefusalAsync(HttpResponseMessage response) =>
        (response.StatusCode, (await StockOperationTestData.ProblemAsync(response)).GetProperty("title").GetString());

    /// <summary>F-2, F-5: the goods named go back, the batch stays, and the condition is the one they came back in.</summary>
    [Fact]
    public async Task The_goods_named_go_back_with_their_batch_and_in_the_condition_they_came_back_in()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 2, new DateOnly(2026, 1, 5), world.Boxed);
        await world.ReceiveAsync(product, "A-02", 3, new DateOnly(2026, 3, 7), world.Boxed);
        var order = (await world.OrderedAsync((product, 5))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(order);
        foreach (var line in list.Lines)
        {
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(line.Id, line.SuggestedBinId!.Value, line.Planned));
        }

        await world.CancelledAsync(order);
        var late = (await world.QuantsAsync(product)).Single(q => q.Quantity == 3).BatchId;

        var first = await world.Admin.ActedAsync(order, "return", Unwanted(
            new ReturnLine(product, 1, world.Bin("A-02").Id) { FromBatchId = late, FromConditionId = world.Boxed, ToConditionId = world.Open }));

        var moved = Assert.Single(first.Operation!.Lines);
        Assert.Equal((late, (Guid?)world.Boxed, (Guid?)world.Open), (moved.BatchId, moved.FromConditionId, moved.ToConditionId));
        var onShelf = Assert.Single(await world.QuantsAsync(product), q => q.BinKind == BinKind.Shelf && q.Quantity > 0);
        Assert.Equal((late, world.Open, world.Bin("A-02").Id, 1m), (onShelf.BatchId, onShelf.ConditionId, onShelf.BinId, onShelf.Quantity));
        Assert.True(first.Order.Header.IsOpen);

        // Undone, they lie in Gidecekler as they were picked; put back again, they are one more movement.
        await world.ReverseByApiAsync(first.Operation.MovementId);
        Assert.Equal(3m, (await world.QuantsAsync(product)).Single(q => q.BatchId == late && q.BinKind == BinKind.Outgoing && q.ConditionId == world.Boxed).Quantity);
        await world.Admin.ActedAsync(order, "return", Unwanted(
            new ReturnLine(product, 1, world.Bin("A-02").Id) { FromBatchId = late, FromConditionId = world.Boxed, ToConditionId = world.Open }));

        // Unnamed, the condition stays; the last of it closes the order.
        var rest = await world.Admin.ActedAsync(order, "return", Unwanted(
            new ReturnLine(product, 2, world.Bin("A-02").Id) { FromBatchId = late, FromConditionId = world.Boxed }, new ReturnLine(product, 2, world.Bin("A-01").Id)));
        Assert.False(rest.Order.Header.IsOpen);
        Assert.Equal(2m, (await world.QuantsAsync(product)).Single(q => q.BatchId == late && q.ConditionId == world.Boxed && q.BinKind == BinKind.Shelf).Quantity);
        Assert.Equal(2m, await world.QuantityAsync(product, "A-01"));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    [Fact]
    public async Task A_batch_that_is_not_there_is_refused_and_so_is_a_condition_the_card_does_not_track()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(3, 3);
        await world.CancelledAsync(order);
        var grease = (await world.GreaseAsync()).Id;
        await world.ReceiveAsync(grease, "A-01", 2);
        var other = (await world.OrderedAsync((grease, 2))).Header.Id;
        var list = await world.Admin.PickListOpenedAsync(other);
        await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2));
        await world.CancelledAsync(other);

        using var missing = await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, 1, world.Bin("A-01").Id) { FromConditionId = world.Open }));
        using var untracked = await world.Admin.OrderActionAsync(other, "return", Unwanted(new ReturnLine(grease, 1, world.Bin("A-01").Id) { ToConditionId = world.Open }));

        Assert.Equal(HttpStatusCode.Conflict, missing.StatusCode);
        Assert.Equal("lines[0].toConditionId", (await StockOperationTestData.FieldErrorAsync(untracked)).Field);
        Assert.Equal((3m, 2m), (await world.InAreaAsync(order, BinKind.Outgoing), await world.InAreaAsync(other, BinKind.Outgoing)));
    }

    /// <summary>S21: whoever puts the goods back says how they came back; "Muhafaza Değiştir" is not asked for.</summary>
    [Fact]
    public async Task Putting_back_in_another_condition_needs_no_permission_to_change_conditions()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(1, 1);
        await world.CancelledAsync(order);
        using var worker = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCancel]);
        using var seller = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver]);
        var form = Unwanted(new ReturnLine(product, 1, world.Bin("A-01").Id) { ToConditionId = world.Open });

        using var refused = await seller.OrderActionAsync(order, "return", form);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.False((await worker.ActedAsync(order, "return", form)).Order.Header.IsOpen);
    }

    /// <summary>F-11: the order wants the goods again while the list still shows them.</summary>
    [Fact]
    public async Task Goods_the_order_wants_again_do_not_go_back()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(5, 5);
        await world.QuantitySetAsync(order, product, 2);

        using (var above = await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, 4, world.Bin("A-01").Id))))
        {
            Assert.Equal((HttpStatusCode.Conflict, CustomerOrderService.PutBackChangedMessage), await RefusalAsync(above));
        }

        // Two lines of one product count together.
        using (var together = await world.Admin.OrderActionAsync(order, "return", Unwanted(
            new ReturnLine(product, 2, world.Bin("A-01").Id), new ReturnLine(product, 2, world.Bin("A-02").Id))))
        {
            Assert.Equal((HttpStatusCode.Conflict, CustomerOrderService.PutBackChangedMessage), await RefusalAsync(together));
        }

        await world.QuantitySetAsync(order, product, 5);
        using var raised = await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, 3, world.Bin("A-01").Id)));
        Assert.Equal((HttpStatusCode.Conflict, CustomerOrderService.PutBackChangedMessage), await RefusalAsync(raised));
        Assert.Equal((5m, 0m, 5m), (await world.Admin.ReservationAsync(order)).Unwanted(product));

        // The order page takes back what is still wanted: it says so by leaving the mark out.
        Assert.Equal(2m, (await world.Admin.ActedAsync(order, "return", new ReturnOrderRequest(Key, [new ReturnLine(product, 3, world.Bin("A-01").Id)]))).Order.State(product).Held);
    }

    [Fact]
    public async Task A_reservation_has_nothing_the_list_could_take()
    {
        var world = await WorldAsync();
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveAsync(product, "A-01", 2);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product, 2)))).Order.Header.Id;

        using var refused = await world.Admin.OrderActionAsync(id, "return", Unwanted(new ReturnLine(product, 1, world.Bin("A-01").Id)));

        Assert.Equal((HttpStatusCode.Conflict, CustomerOrderService.PutBackChangedMessage), await RefusalAsync(refused));
    }

    /// <summary>F-12: sent again under its key, also when the order is closed or wants the goods by then, it is one movement.</summary>
    [Fact]
    public async Task Sent_again_it_is_one_movement_and_another_condition_under_the_key_is_refused()
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(3, 3);
        await world.QuantitySetAsync(order, product, 1);
        var form = Unwanted(new ReturnLine(product, 2, world.Bin("A-01").Id) { FromConditionId = world.Boxed, ToConditionId = world.Open });

        var first = await world.Admin.ActedAsync(order, "return", form);
        await world.QuantitySetAsync(order, product, 3);
        var again = await world.Admin.ActedAsync(order, "return", form);
        using var other = await world.Admin.OrderActionAsync(order, "return", form with { Lines = [form.Lines![0] with { ToConditionId = null }] });

        Assert.Equal((true, first.Operation!.MovementId), (again.Operation!.AlreadyPosted, again.Operation.MovementId));
        using var unmarked = await world.Admin.OrderActionAsync(order, "return", form with { OnlyUnwanted = false });
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (other.StatusCode, unmarked.StatusCode));
        Assert.Equal((2m, 1m), (await world.QuantityAsync(product, "A-01"), await world.InAreaAsync(order, BinKind.Outgoing)));
    }

    /// <summary>F-10: the first writes, the other is told that nothing is left, never a second movement.</summary>
    [Fact]
    public async Task Two_devices_on_one_row_put_it_back_once()
    {
        var world = await WorldAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, _) = await world.PickedOrderAsync(3, 3);
            var cancelled = round % 2 == 0;
            await (cancelled ? world.CancelledAsync(order) : world.QuantitySetAsync(order, product, 1));
            var quantity = cancelled ? 3m : 2m;

            var statuses = await StartLine.RunAsync(2, async _ =>
            {
                using var response = await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, quantity, world.Bin("A-01").Id)));
                Assert.True((int)response.StatusCode < 500, await response.Content.ReadAsStringAsync(Ct));
                return response.StatusCode;
            });

            Assert.Single(statuses, s => s == HttpStatusCode.OK);
            Assert.Equal((quantity, 3m - quantity), (await world.QuantityAsync(product, "A-01"), await world.InAreaAsync(order, BinKind.Outgoing)));
        }
    }

    /// <summary>Whichever is first: goods the order wants again are never put back.</summary>
    [Fact]
    public async Task A_put_back_against_raising_the_order_again()
    {
        var world = await WorldAsync();
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, _) = await world.PickedOrderAsync(5, 5);
            var version = (await world.QuantitySetAsync(order, product, 2)).Header.Version;

            var statuses = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, 3, world.Bin("A-01").Id)))
                    : await world.Admin.OrderActionAsync(order, "quantities", new ChangeOrderQuantitiesRequest(Key, version, [new OrderQuantity(product, 5)]));
                Assert.True((int)response.StatusCode < 500, await response.Content.ReadAsStringAsync(Ct));
                return response.StatusCode;
            });

            Assert.Single(statuses, s => s == HttpStatusCode.OK);
            var after = (await world.Admin.ReservationAsync(order)).State(product);
            Assert.Equal(statuses[0] == HttpStatusCode.OK ? (2m, 2m) : (5m, 5m), (after.Quantity, after.Held));
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    /// <summary>F-8: the depot puts back what it picked for a cancelled order, and the last of it ends the transfer.</summary>
    [Fact]
    public async Task The_depot_puts_back_what_it_picked_and_the_transfer_ends_with_the_last_of_it()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 4, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.CancelledAsync(order);
        var goods = (await route.Source.QuantsAsync(product)).Single(q => q.BinKind == BinKind.Outgoing);
        async Task<TransferOperationResult> PutAsync(decimal quantity, Guid? condition)
        {
            using var response = await route.Source.Admin.ReturnTransferAsync(route.Document.Id, new ReturnTransferRequest(Key,
                [new TransferReturnLine(product, quantity, route.Source.Bin("A-01").Id) { FromBatchId = goods.BatchId, FromConditionId = goods.ConditionId, ToConditionId = condition }]));
            return await PickingTestData.ReadAsync<TransferOperationResult>(response);
        }

        var first = await PutAsync(1, route.Source.Open);
        Assert.Equal((TransferStatus.Preparing, (Guid?)route.Source.Open), (first.Transfer.Header.Status, Assert.Single(first.Operation.Lines).ToConditionId));
        Assert.Equal(TransferStatus.Cancelled, (await PutAsync(2, null)).Transfer.Header.Status);
        Assert.Equal((4m, 0m), await route.AssertAllocationsAsync(product));
        await route.Source.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>F-7: a shelf under count or a passive one takes no goods, whatever the list suggested.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_shelf_under_count_or_a_passive_one_is_refused(bool counted)
    {
        var world = await WorldAsync();
        var (product, order, _) = await world.PickedOrderAsync(2, 2);
        await world.CancelledAsync(order);
        await (counted ? world.Admin.StartedAsync(world.Bin("A-01").Id) : world.SetInactiveByHandAsync("A-01"));

        using var refused = await world.Admin.OrderActionAsync(order, "return", Unwanted(new ReturnLine(product, 2, world.Bin("A-01").Id)));

        Assert.True(refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.Conflict);
        Assert.Contains(counted ? "Raf sayımda" : "Pasif rafa", System.Text.RegularExpressions.Regex.Unescape(await refused.Content.ReadAsStringAsync(Ct)), StringComparison.Ordinal);
        Assert.Equal(2m, await world.InAreaAsync(order, BinKind.Outgoing));
    }
}
