using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-04 under real SQL Server concurrency (K7, K9, K11): 20 rounds from a barrier each. After every round the allocation is
/// the sum of the lines and no more than Raf + Gelenler, no balance is below zero, no order got more than it wants, and every
/// delivery and sale has its one slip.
/// </summary>
public sealed class PickingConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static async Task<int> SucceededAsync(IEnumerable<HttpResponseMessage> responses)
    {
        var succeeded = 0;
        foreach (var response in responses)
        {
            Assert.True(
                response.IsSuccessStatusCode || response.StatusCode is HttpStatusCode.Conflict or HttpStatusCode.BadRequest,
                $"{(int)response.StatusCode}: {await response.Content.ReadAsStringAsync(Ct)}");
            succeeded += response.IsSuccessStatusCode ? 1 : 0;
            response.Dispose();
        }

        return succeeded;
    }

    /// <summary>One form sent twice, the second a little later in every round: it meets the first at each of its steps.</summary>
    private static Task<HttpResponseMessage[]> TwiceAsync(int round, Func<Task<HttpResponseMessage>> send) =>
        StartLine.RunAsync(2, async i =>
        {
            await Task.Delay(i * round * 2, Ct);
            return await send();
        });

    private static async Task<(Guid ProductId, Guid OrderId, PickListDetail List)> RoundAsync(StockWorld world, decimal stock, decimal wanted)
    {
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", stock);
        var order = (await world.OrderedAsync((product.Id, wanted))).Header.Id;
        return (product.Id, order, await world.Admin.PickListOpenedAsync(order));
    }

    [Fact]
    public async Task Of_two_workers_on_one_line_one_wins()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, list) = await RoundAsync(world, 10, 3);
            var line = new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 3);

            var responses = await StartLine.RunAsync(2, _ => world.Admin.PickAsync(list.Header.Id, line));

            Assert.Equal(1, await SucceededAsync(responses));
            Assert.Equal((3m, 0m, 3m, 0m, 0m, 7m), (await world.Admin.ReservationAsync(order)).State());
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    [Fact]
    public async Task Workers_on_different_lines_of_one_order_all_pick()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            Guid[] products = [(await world.BearingAsync()).Id, (await world.BearingAsync()).Id, (await world.BearingAsync()).Id];
            foreach (var product in products)
            {
                await world.ReceiveAsync(product, "A-01", 4);
            }

            var order = (await world.OrderedAsync([.. products.Select(p => (p, 4m))])).Header.Id;
            var list = await world.Admin.PickListOpenedAsync(order);

            var responses = await StartLine.RunAsync(3, i => world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[i].Id, world.Bin("A-01").Id, 4)));

            Assert.Equal(3, await SucceededAsync(responses));
            Assert.Equal(PickCloseKind.Completed, (await world.Admin.PickListAsync(list.Header.Id)).Header.CloseKind);
            await world.AssertOrderHoldsAsync(order, products);
        }
    }

    [Fact]
    public async Task A_picking_and_a_delivery_from_the_shelf_never_give_the_order_more_than_it_wants()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, list) = await RoundAsync(world, 20, 5);

            var responses = await StartLine.RunAsync(4, i => i % 2 == 0
                ? world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 3))
                : world.Admin.OrderActionAsync(order, "deliver", new DeliverOrderRequest(Key, [new DeliverLine(product, 3) { FromBinId = world.Bin("A-01").Id }])));

            Assert.Equal(1, await SucceededAsync(responses));
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    [Fact]
    public async Task A_picking_and_the_cancellation_leave_no_goods_under_a_cancelled_order()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, list) = await RoundAsync(world, 5, 5);
            var version = (await world.Admin.ReservationAsync(order)).Header.Version;

            var responses = await StartLine.RunAsync(2, i => i == 0
                ? world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 5))
                : world.Admin.OrderActionAsync(order, "cancel", new CancelOrderRequest(Key, version)));

            Assert.Equal(1, await SucceededAsync(responses));
            var after = await world.Admin.ReservationAsync(order);
            Assert.Equal(after.Header.CancelledAt is null ? 5m : 0m, after.State().Held);
            Assert.False((await world.Admin.PickListAsync(list.Header.Id)).Header.IsOpen);
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    [Fact]
    public async Task Pickings_sales_and_the_approval_of_a_count_share_the_goods()
    {
        var world = await StockWorld.CreateAsync(factory, false, [.. Enumerable.Range(0, Rounds).Select(i => $"S-{i:00}"), "A-01"]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        for (var round = 0; round < Rounds; round++)
        {
            var bin = world.Bin($"S-{round:00}");
            var product = await world.GreaseAsync();
            await world.ReceiveAsync(product.Id, bin.Code, 6);
            await world.ReceiveAsync(product.Id, "A-01", 7); // once the count took four away, one is left beside the order's eight
            var order = (await world.OrderedAsync((product.Id, 8))).Header.Id;
            var list = await world.Admin.PickListOpenedAsync(order);
            var count = await world.Admin.StartedAsync(bin.Id);
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product.Id, 2));
            await world.Admin.SubmittedAsync(count.Header.Id);
            var stamp = (await world.Admin.ReviewAsync(count.Header.Id)).Stamp;

            var responses = await StartLine.RunAsync(5, i => i switch
            {
                0 => world.Admin.ApproveCountAsync(count.Header.Id, new ApproveCountRequest(Key, stamp, reason.Id)),
                1 or 2 => world.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 2)),
                _ => world.Admin.OperateAsync("/stock/sales", new StockOperationRequest(Key, [new OperationLine(product.Id, 1)], world.Branch.Id, customer.Id)),
            });

            Assert.Equal(HttpStatusCode.OK, responses[0].StatusCode);
            Assert.InRange(await SucceededAsync(responses[1..3]), 1, 2);
            Assert.InRange(await SucceededAsync(responses[3..]), 1, 2);
            await world.AssertOrderHoldsAsync(order, product.Id);
            var (sales, slips) = await world.InventoryAsync(async db => (
                await db.StockMovements.CountAsync(m => m.PartyId == customer.Id && m.Kind == MovementKind.Sale, Ct),
                await db.DeliveryNotes.CountAsync(n => n.PartyId == customer.Id, Ct)));
            Assert.Equal(sales, slips);
        }
    }

    [Fact]
    public async Task A_double_click_is_one_picking_one_delivery_and_one_slip()
    {
        // In half of the rounds the picking completes the list and the delivery closes the order: the send that comes second
        // then finds both closed, and is still answered from what the first wrote (E-3, E-4).
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var quantity = round % 2 == 0 ? 4m : 2m;
            var (product, order, list) = await RoundAsync(world, 5, 4);
            var pick = new PickRequest(Key, [new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, quantity)]);
            var picks = await TwiceAsync(round, () => world.Admin.PickAsync(list.Header.Id, pick));
            Assert.Equal(2, await SucceededAsync(picks));
            Assert.Equal(quantity, (await world.Admin.ReservationAsync(order)).State().Held);

            var deliver = new DeliverOrderRequest(Key, round % 4 < 2 ? null : [new DeliverLine(product, quantity)]);
            var deliveries = await TwiceAsync(round, () => world.Admin.OrderActionAsync(order, "deliver", deliver));
            Assert.Equal(2, await SucceededAsync(deliveries));
            var after = await world.Admin.ReservationAsync(order);
            Assert.Equal((quantity, 1), (after.State().Delivered, after.DeliveryNotes.Count));
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    [Fact]
    public async Task A_double_click_takes_all_goods_back_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var (product, order, list) = await RoundAsync(world, 5, 4);
            await world.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, world.Bin("A-01").Id, 4));

            var back = new ReturnOrderRequest(Key, round % 2 == 0 ? null : [new ReturnLine(product, 4)]);
            var returns = await TwiceAsync(round, () => world.Admin.OrderActionAsync(order, "return", back));

            Assert.Equal(2, await SucceededAsync(returns));
            Assert.Equal((0m, 5m), ((await world.Admin.ReservationAsync(order)).State().Held, await world.QuantityAsync(product, "A-01")));
            await world.AssertOrderHoldsAsync(order, product);
        }
    }

    [Fact]
    public async Task Of_two_lists_opened_at_once_for_an_order_one_is_written()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        for (var round = 0; round < Rounds; round++)
        {
            var product = await world.BearingAsync();
            await world.ReceiveAsync(product.Id, "A-01", 5);
            var order = (await world.OrderedAsync((product.Id, 5))).Header.Id;
            var same = Key;

            var responses = await StartLine.RunAsync(2, _ => world.Admin.OpenPickListAsync(order, round % 2 == 0 ? null : same));

            Assert.Equal(round % 2 == 0 ? 1 : 2, await SucceededAsync(responses));
            Assert.Equal(1, await world.InventoryAsync(db => db.PickLists.CountAsync(l => l.SourceDocumentId == order, Ct)));
        }
    }
}
