using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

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
