using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K7 under real SQL Server concurrency, from a barrier each round: a picking and a cancelling of one transfer, two
/// pickings, a return sent twice. No goods are left under a cancelled transfer and none is picked past what was asked for.
/// </summary>
public sealed class TransferConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private static async Task<(TransferRoute Route, Guid Product, PickListDetail List)> RoundAsync(TransferRoute route, decimal stock, decimal wanted)
    {
        var product = await route.Source.BearingAsync();
        await route.Source.ReceiveAsync(product.Id, "A-01", stock);
        var transfer = await route.OpenedAsync(new TransferProduct(product.Id, wanted));
        return (route.For(transfer), product.Id, await route.Source.Admin.TransferListOpenedAsync(transfer.Header.Id));
    }

    [Fact]
    public async Task A_picking_and_the_cancellation_leave_no_goods_under_a_cancelled_transfer()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, list) = await RoundAsync(shared, 5, 5);
            var admin = route.Source.Admin;

            // One of them starts a little later in every round, so each meets the other at another step.
            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                return i == 0
                    ? await admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3))
                    : await admin.CancelTransferAsync(route.Document.Id, "Vazgeçildi");
            });

            Assert.Equal(1, await SucceededAsync(responses));
            var cancelled = (await route.ReadAsync()).Header.Status == TransferStatus.Cancelled;
            Assert.Equal(cancelled ? 0m : 3m, await route.AtSourceAsync(product, BinKind.Outgoing));
            Assert.Equal(!cancelled, (await admin.PickListAsync(list.Header.Id)).Header.IsOpen);
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }
    }

    [Fact]
    public async Task A_picking_and_the_vehicle_leaving_leave_nothing_behind_in_Gidecekler()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, list) = await RoundAsync(shared, 5, 5);
            var admin = route.Source.Admin;
            await route.PickedAsync(product, 2);
            var departure = (await route.ReadAsync()).Departure();

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                return i == 0
                    ? await admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3))
                    : await admin.DispatchTransferAsync(route.Document.Id, departure);
            });

            // The picking first: Gidecekler holds more than the form named. The vehicle first: the list is closed.
            Assert.Equal(1, await SucceededAsync(responses));
            var left = (await route.ReadAsync()).Header.Status == TransferStatus.OnTheWay;
            Assert.Equal(left ? (0m, 2m) : (5m, 0m), (await route.AtSourceAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.InTransit)));
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }
    }

    [Fact]
    public async Task Two_vehicles_do_not_take_the_same_goods()
    {
        var slips = new List<string>();
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, _) = await RoundAsync(shared, 5, 5);
            await route.PickedAsync(product, 4);
            var departure = (await route.ReadAsync()).Departure();

            var responses = await StartLine.RunAsync(2, _ =>
                route.Source.Admin.DispatchTransferAsync(route.Document.Id, departure with { IdempotencyKey = StockOperationTestData.NewKey() }));

            Assert.Equal(1, await SucceededAsync(responses));
            Assert.Equal((0m, 4m), (await route.AtSourceAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.InTransit)));
            slips.Add(Assert.Single((await route.ReadAsync()).Slips).Code);
        }

        // One slip each, and the vehicle that did not leave used up no number: the series has no gap.
        var numbers = slips.Select(c => int.Parse(c[3..], System.Globalization.CultureInfo.InvariantCulture)).ToList();
        Assert.Equal(Enumerable.Range(numbers[0], Rounds), numbers);
    }

    /// <summary>Two people take over different products at once: each sees the other's under the header's lock, so the last one closes the transfer.</summary>
    [Fact]
    public async Task Two_arrivals_at_once_that_bring_everything_close_the_transfer()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (first, second) = ((await shared.Source.BearingAsync()).Id, (await shared.Source.BearingAsync()).Id);
            var route = shared.For(await shared.OpenedAsync(new TransferProduct(first, 2), new TransferProduct(second, 3)));
            await route.PickedAsync(first, 2, receive: true);
            await route.PickedAsync(second, 3, receive: true);
            var sent = (await route.Source.Admin.DispatchedAsync(route.Document.Id)).Transfer;

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay(i * (round % 5), Ct);
                return await route.Source.Admin.ReceiveTransferAsync(route.Document.Id, new ReceiveTransferRequest(
                    StockOperationTestData.NewKey(), [new TransferGoodsLine(sent.Goods[i].ProductId, sent.Goods[i].ConditionId, sent.Goods[i].OnTheWay)]));
            });

            Assert.Equal(2, await SucceededAsync(responses));
            var header = (await route.ReadAsync()).Header;
            Assert.Equal((TransferStatus.Received, true), (header.Status, header.ReceivedAt is not null));
        }
    }

    /// <summary>
    /// K17: the last goods arrive while they are written off, or put back, at the other end: one of the two is written, and the
    /// goods are at one place only.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Goods_are_not_taken_over_and_decided_on_as_well(bool lost)
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, condition) = await OnTheWayAsync(shared, 5);
            var (admin, id) = (route.Source.Admin, route.Document.Id);
            var arrival = new ReceiveTransferRequest(StockOperationTestData.NewKey(), [new TransferGoodsLine(product, condition, 5)]);

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                return i == 0 ? await admin.ReceiveTransferAsync(id, arrival) : await DecideAsync(route, product, condition, 5, lost);
            });

            Assert.Equal(1, await SucceededAsync(responses));
            var transfer = await route.ReadAsync();
            var line = Assert.Single(transfer.Lines);
            Assert.Equal((TransferStatus.Received, 0m, 5m), (transfer.Header.Status, line.OnTheWay, line.Received + line.Kept + line.Lost));
            Assert.Equal((line.Received, line.Kept), (await route.AtTargetAsync(product), await route.Source.QuantityAsync(product, "A-02")));
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }
    }

    /// <summary>A part comes while the rest is decided on: both are written, and whichever is last closes the transfer.</summary>
    [Fact]
    public async Task An_arrival_and_a_decision_on_the_rest_close_the_transfer_together()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            // Two products, so that neither waits for the other's balance: only the header's lock shows one the other.
            var (first, second) = ((await shared.Source.BearingAsync()).Id, (await shared.Source.BearingAsync()).Id);
            var route = shared.For(await shared.OpenedAsync(new TransferProduct(first, 2), new TransferProduct(second, 3)));
            await route.PickedAsync(first, 2, receive: true);
            await route.PickedAsync(second, 3, receive: true);
            var sent = (await route.Source.Admin.DispatchedAsync(route.Document.Id)).Transfer;
            var arrival = new ReceiveTransferRequest(StockOperationTestData.NewKey(), [new TransferGoodsLine(first, sent.Goods.Single(g => g.ProductId == first).ConditionId, 2)]);

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay(i * (round % 5), Ct);
                return i == 0
                    ? await route.Source.Admin.ReceiveTransferAsync(route.Document.Id, arrival)
                    : await DecideAsync(route, second, sent.Goods.Single(g => g.ProductId == second).ConditionId, 3, lost: true);
            });

            Assert.Equal(2, await SucceededAsync(responses));
            Assert.Equal(TransferStatus.Received, (await route.ReadAsync()).Header.Status);
        }
    }

    private static async Task<(TransferRoute Route, Guid Product, Guid Condition)> OnTheWayAsync(TransferRoute shared, decimal quantity)
    {
        var product = (await shared.Source.BearingAsync()).Id;
        var route = shared.For(await shared.OpenedAsync(new TransferProduct(product, quantity)));
        await route.PickedAsync(product, quantity, receive: true);
        return (route, product, (await route.Source.Admin.DispatchedAsync(route.Document.Id)).Transfer.Goods[0].ConditionId);
    }

    private static Task<HttpResponseMessage> DecideAsync(TransferRoute route, Guid product, Guid condition, decimal quantity, bool lost) => lost
        ? route.Source.Admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(
            StockOperationTestData.NewKey(), [new TransferGoodsLine(product, condition, quantity)], "Yolda kayboldu"))
        : route.Source.Admin.KeepTransferAsync(route.Document.Id, new KeepTransferRequest(
            StockOperationTestData.NewKey(), [new TransferKeptLine(product, condition, quantity, route.Source.Bin("A-02").Id)], "Araçtan geri indi"));

    /// <summary>The header alone holds a picking and a return (K7): each waits for a change of it in progress and then sees it.</summary>
    [Fact]
    public async Task A_picking_and_a_return_wait_for_a_change_of_the_transfer_in_progress()
    {
        var (route, product, list) = await RoundAsync(await TransferRoute.CreateAsync(factory), 5, 5);
        await route.PickedAsync(product, 1);
        var (admin, id, shelf) = (route.Source.Admin, route.Document.Id, route.Source.Bin("A-01").Id);

        var (picking, returning) = await route.Source.InventoryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            await db.Transfers.Where(t => t.Id == id).ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.OnTheWay), Ct);
            var pick = admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, shelf, 1));
            var back = admin.ReturnTransferAsync(id, new ReturnTransferRequest(StockOperationTestData.NewKey(), [new TransferReturnLine(product, 1, shelf)]));
            await Task.Delay(1000, Ct);
            Assert.Equal((false, false), (pick.IsCompleted, back.IsCompleted));
            await transaction.CommitAsync(Ct);
            return (pick, back);
        });

        using var refusedPick = await picking;
        using var refusedReturn = await returning;
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (refusedPick.StatusCode, refusedReturn.StatusCode));
        Assert.Equal((1m, 4m), (await route.AtSourceAsync(product, BinKind.Outgoing), await route.AtSourceAsync(product, BinKind.Shelf)));
    }

    [Fact]
    public async Task Pickings_on_the_list_at_once_never_take_more_than_was_asked_for()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, list) = await RoundAsync(shared, 20, 5);

            var responses = await StartLine.RunAsync(4, _ =>
                route.Source.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3)));

            Assert.Equal(1, await SucceededAsync(responses));
            Assert.Equal(3m, await route.AtSourceAsync(product, BinKind.Outgoing));
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }
    }

    /// <summary>
    /// A picking that is not the list's own is not on the list's line, so only the transfer's own cap, read again under its
    /// lock, keeps the two together within what was asked for.
    /// </summary>
    [Fact]
    public async Task Pickings_on_the_list_and_past_it_never_take_more_than_was_asked_for_together()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, list) = await RoundAsync(shared, 20, 5);
            var past = route.Picking(product, 3) with
            {
                NewDocument = new PostingDocumentHeader((db, ct) => PickSources.CheckAsync(db, route.Document, [new OrderTakeLine(product, 3, true)], ct)),
            };

            var picked = await StartLine.RunAsync(4, async i =>
            {
                if (i % 2 == 0)
                {
                    using var response = await route.Source.Admin.PickAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3));
                    if (response.StatusCode == HttpStatusCode.BadRequest)
                    {
                        // The other picking on the list was written first: the form asks for more than its line has left.
                        Assert.Equal(("lines[0].quantity", PickRules.OverMessage), await StockOperationTestData.FieldErrorAsync(response));
                        return false;
                    }

                    Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict, response.StatusCode.ToString());
                    return response.IsSuccessStatusCode;
                }

                var outcome = await route.Source.PostAsync(past);
                Assert.True(outcome.Succeeded || outcome.Failure!.Code == PostingFailureCode.Conflict, outcome.Failure?.Message);
                return outcome.Succeeded;
            });

            Assert.Equal((1, 3m), (picked.Count(p => p), await route.AtSourceAsync(product, BinKind.Outgoing)));
            await route.Source.AssertLedgerMatchesBalancesAsync(product);
        }
    }

    /// <summary>
    /// A-8: a list is planned under the transfer's lock. Opened while goods go back to a shelf, it plans them as well or is
    /// closed with their return; it never stays open planning too little. The first two rounds take the two orders one after the
    /// other, so both are seen whatever the computer's speed; the rest race.
    /// </summary>
    [Fact]
    public async Task A_list_opened_while_picked_goods_go_back_plans_all_that_is_wanted()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var product = await shared.Source.BearingAsync();
            await shared.Source.ReceiveAsync(product.Id, "A-01", 5);
            var route = shared.For(await shared.OpenedAsync(new TransferProduct(product.Id, 5)));
            await route.PickedAsync(product.Id, 4);
            var admin = route.Source.Admin;
            var form = new ReturnTransferRequest(StockOperationTestData.NewKey(), [new TransferReturnLine(product.Id, 4, route.Source.Bin("A-02").Id)]);

            Task<HttpResponseMessage> StepAsync(int i) =>
                i == 0 ? admin.ReturnTransferAsync(route.Document.Id, form) : admin.OpenTransferListAsync(route.Document.Id);
            HttpResponseMessage[] responses = round < 2
                ? [await StepAsync(round), await StepAsync(1 - round)]
                : await StartLine.RunAsync(2, async i =>
                {
                    await Task.Delay((round % 2 == i ? 1 : 0) * round, Ct);
                    return await StepAsync(i);
                });

            Assert.Equal(2, await SucceededAsync(responses));
            var open = (await route.ReadAsync()).OpenPickList;
            if (round < 2)
            {
                Assert.Equal(round == 0, open is not null);
            }

            if (open is not null)
            {
                Assert.Equal(5m, (await admin.PickListAsync(open.Id)).Lines.Sum(l => l.Planned));
            }
        }
    }

    [Fact]
    public async Task A_list_waits_for_whoever_holds_the_transfer()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        var product = await shared.Source.BearingAsync();
        await shared.Source.ReceiveAsync(product.Id, "A-01", 5);
        var route = shared.For(await shared.OpenedAsync(new TransferProduct(product.Id, 5)));
        var id = route.Document.Id;

        var opening = await route.Source.InventoryAsync(async db =>
        {
            await using var transaction = await db.Database.BeginTransactionAsync(Ct);
            // An update lock lets readers pass: only a list that asks for the lock itself waits here.
            await db.Database.ExecuteSqlAsync($"SELECT 1 FROM inventory.Transfers WITH (UPDLOCK, ROWLOCK) WHERE Id = {id}", Ct);
            var open = route.Source.Admin.OpenTransferListAsync(id);
            await Task.Delay(1000, Ct);
            Assert.False(open.IsCompleted);
            await db.Transfers.Where(t => t.Id == id).ExecuteUpdateAsync(set => set.SetProperty(t => t.Status, TransferStatus.OnTheWay), Ct);
            await transaction.CommitAsync(Ct);
            return open;
        });

        using var refused = await opening;
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Null((await route.ReadAsync()).OpenPickList);
    }

    [Fact]
    public async Task A_return_sent_twice_at_once_is_one_return_and_both_are_answered()
    {
        var shared = await TransferRoute.CreateAsync(factory);
        for (var round = 0; round < Rounds; round++)
        {
            var (route, product, _) = await RoundAsync(shared, 5, 5);
            await route.PickedAsync(product, 4);
            var form = new ReturnTransferRequest(StockOperationTestData.NewKey(), [new TransferReturnLine(product, 4, route.Source.Bin("A-02").Id)]);

            var responses = await StartLine.RunAsync(2, async i =>
            {
                await Task.Delay(i * round, Ct);
                return await route.Source.Admin.ReturnTransferAsync(route.Document.Id, form);
            });

            Assert.Equal(2, await SucceededAsync(responses));
            Assert.Equal((0m, 4m), (await route.AtSourceAsync(product, BinKind.Outgoing), await route.Source.QuantityAsync(product, "A-02")));
        }
    }
}
