using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-06, K17: what does not arrive stays on the way until somebody says what became of it: found (taken over later), kept at
/// the sender, or lost. Each leaves its trace, both sides see it, and none can be undone.
/// </summary>
public sealed class TransferDecisionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Resolver = [TransferPermissions.View, TransferPermissions.Resolve];

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>A transfer of ten with all of it on the way.</summary>
    private async Task<(TransferRoute Route, TransferGoods Goods)> SentAsync(decimal quantity = 10)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = await route.Source.BearingAsync();
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, quantity)));
        await route.PickedAsync(product.Id, quantity, receive: true);
        return (route, Assert.Single((await route.Source.Admin.DispatchedAsync(route.Document.Id)).Transfer.Goods));
    }

    private static KeepTransferRequest Kept(TransferGoods goods, decimal quantity, Guid bin, string? reason = "Araçtan geri indi") =>
        new(Key, [new TransferKeptLine(goods.ProductId, goods.ConditionId, quantity, bin)], reason);

    private static LoseTransferRequest Lost(TransferGoods goods, decimal quantity, string? reason = "Yolda düşmüş") =>
        new(Key, [new TransferGoodsLine(goods.ProductId, goods.ConditionId, quantity)], reason);

    private static async Task<TransferOperationResult> WrittenAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        return await PickingTestData.ReadAsync<TransferOperationResult>(response);
    }

    private static async Task<(HttpStatusCode Status, string? Title)> RefusedAsync(Task<HttpResponseMessage> call)
    {
        using var response = await call;
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        if (text.Length == 0)
        {
            return (response.StatusCode, null);
        }

        var problem = JsonDocument.Parse(text).RootElement;
        return (response.StatusCode, problem.TryGetProperty("errors", out var errors)
            ? errors.EnumerateObject().First().Value[0].GetString()
            : problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task Goods_that_did_not_arrive_are_found_kept_or_lost_and_the_last_one_closes_the_transfer()
    {
        var (route, goods) = await SentAsync();
        var (admin, id, source) = (route.Source.Admin, route.Document.Id, route.Source);
        var batch = Assert.Single(await source.QuantsAsync(goods.ProductId), q => q.Quantity > 0).BatchId;
        await admin.TakenOverAsync(id, new TransferGoodsLine(goods.ProductId, goods.ConditionId, 4));

        var kept = await WrittenAsync(admin.KeepTransferAsync(id, Kept(goods, 3, source.Bin("A-02").Id)));
        Assert.Equal((MovementKind.TransferReturn, TransferStatus.OnTheWay, 3m, 3m),
            ((await source.MovementAsync(kept.Operation.MovementId)).Kind, kept.Transfer.Header.Status, kept.Transfer.Lines[0].Kept, kept.Transfer.Lines[0].OnTheWay));
        await admin.TakenOverAsync(id, new TransferGoodsLine(goods.ProductId, goods.ConditionId, 1)); // found
        var lost = await WrittenAsync(admin.LoseTransferAsync(id, Lost(goods, 2)));

        var line = Assert.Single(lost.Transfer.Lines);
        Assert.Equal((10m, 5m, 3m, 2m, 0m), (line.Sent, line.Received, line.Kept, line.Lost, line.OnTheWay));
        Assert.Equal((TransferStatus.Received, true), (lost.Transfer.Header.Status, lost.Transfer.Header.ReceivedAt is not null));
        var there = (await source.QuantsAsync(goods.ProductId)).Where(q => q.Quantity > 0).ToList();
        Assert.All(there, q => Assert.Equal((batch, goods.ConditionId, DocumentKind.None), (q.BatchId, q.ConditionId, q.DocumentKind)));
        Assert.Equal((3m, 5m, 8m), (await source.QuantityAsync(goods.ProductId, "A-02"), await route.AtTargetAsync(goods.ProductId), there.Sum(q => q.Quantity)));
        await source.AssertLedgerMatchesBalancesAsync(goods.ProductId);

        // Who, when, how much and why, the newest first.
        Assert.Equal(
            [
                (MovementKind.TransferLoss, 2m, "Yolda düşmüş", null), (MovementKind.TransferReceipt, 1m, null, null),
                (MovementKind.TransferReturn, 3m, "Araçtan geri indi", "A-02"), (MovementKind.TransferReceipt, 4m, null, null),
                (MovementKind.TransferDispatch, 10m, null, (string?)null),
            ],
            lost.Transfer.Steps.Select(s => (s.Kind, Assert.Single(s.Lines).Quantity, s.Reason, s.Lines[0].Place)));
        Assert.All(lost.Transfer.Steps, s => Assert.False(string.IsNullOrEmpty(s.ByName)));
        Assert.Equal(lost.Transfer.Slips[0].Code, lost.Transfer.Steps[^1].SlipCode);
    }

    /// <summary>K6: the vehicle turned back, or everything is lost: nothing is on the way any more, though nothing arrived.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_transfer_none_of_which_arrived_closes_too(bool lost)
    {
        var (route, goods) = await SentAsync(4);
        var (admin, id) = (route.Source.Admin, route.Document.Id);

        var written = await WrittenAsync(lost
            ? admin.LoseTransferAsync(id, Lost(goods, 4))
            : admin.KeepTransferAsync(id, Kept(goods, 4, route.Source.Area(BinKind.Incoming).Id)));

        Assert.Equal((TransferStatus.Received, 0m), (written.Transfer.Header.Status, written.Transfer.Lines[0].Received));
        Assert.Equal(lost ? 0m : 4m, await route.Source.QuantityAsync(goods.ProductId, BinAreas.IncomingCode));
        Assert.Equal(lost ? null : "Gelenler", written.Transfer.Steps[0].Lines[0].Place);
        Assert.Equal((HttpStatusCode.Conflict, TransferService.NothingOnTheWayMessage), await RefusedAsync(admin.LoseTransferAsync(id, Lost(goods, 1))));
    }

    [Fact]
    public async Task A_decision_names_goods_that_are_on_the_way_a_shelf_of_the_sender_and_a_reason()
    {
        var (route, goods) = await SentAsync(5);
        var (admin, id, shelf) = (route.Source.Admin, route.Document.Id, route.Source.Bin("A-01").Id);

        Assert.Equal((HttpStatusCode.Conflict, "En çok 5 yolda."), await RefusedAsync(admin.LoseTransferAsync(id, Lost(goods, 6))));
        Assert.Equal((HttpStatusCode.Conflict, "En çok 5 yolda."), await RefusedAsync(admin.KeepTransferAsync(id, Kept(goods, 6, shelf))));
        foreach (var reason in new[] { null, " " })
        {
            Assert.Equal((HttpStatusCode.BadRequest, "Bu işlem için gerekçe yazın."), await RefusedAsync(admin.LoseTransferAsync(id, Lost(goods, 1, reason))));
            Assert.Equal((HttpStatusCode.BadRequest, "Bu işlem için gerekçe yazın."), await RefusedAsync(admin.KeepTransferAsync(id, Kept(goods, 1, shelf, reason))));
        }

        foreach (var elsewhere in new[] { route.Target.Bin("B-01").Id, route.Source.Area(BinKind.Damaged).Id, route.Source.Area(BinKind.Outgoing).Id, Guid.NewGuid() })
        {
            Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.KeepTransferAsync(id, Kept(goods, 1, elsewhere)))).Status);
        }

        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.LoseTransferAsync(id, new LoseTransferRequest(Key, [], "Boş")))).Status);
        Assert.Equal(HttpStatusCode.BadRequest, (await RefusedAsync(admin.LoseTransferAsync(id, Lost(goods, 1) with { IdempotencyKey = null }))).Status);
        Assert.Equal((TransferStatus.OnTheWay, 5m, 1), ((await route.ReadAsync()).Header.Status, await route.AtSourceAsync(goods.ProductId, BinKind.InTransit), (await route.ReadAsync()).Steps.Count));
    }

    /// <summary>K8: a repeated form gets its first answer, whatever happened since, and never writes again.</summary>
    [Fact]
    public async Task A_decision_sent_again_is_answered_as_it_was_written()
    {
        var (route, goods) = await SentAsync(5);
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        var (kept, lost) = (Kept(goods, 2, route.Source.Bin("A-02").Id), Lost(goods, 3));

        var first = await WrittenAsync(admin.KeepTransferAsync(id, kept));
        var second = await WrittenAsync(admin.LoseTransferAsync(id, lost));
        Assert.Equal(TransferStatus.Received, second.Transfer.Header.Status);

        var (again, twice) = (await WrittenAsync(admin.KeepTransferAsync(id, kept)), await WrittenAsync(admin.LoseTransferAsync(id, lost)));
        Assert.Equal((first.Operation.MovementId, true), (again.Operation.MovementId, again.Operation.AlreadyPosted));
        Assert.Equal((second.Operation.MovementId, true), (twice.Operation.MovementId, twice.Operation.AlreadyPosted));
        Assert.Equal((2m, 3m), (twice.Transfer.Lines[0].Kept, twice.Transfer.Lines[0].Lost));

        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.LoseTransferAsync(id, lost with { Reason = "Başka" })));
        Assert.Equal((HttpStatusCode.Conflict, StockPosting.KeyReusedMessage), await RefusedAsync(admin.LoseTransferAsync(id, Lost(goods, 2) with { IdempotencyKey = kept.IdempotencyKey })));
    }

    /// <summary>K15, K16: only who may decide at the sending location does; the receiver sees the decision without the shelf.</summary>
    [Fact]
    public async Task The_sender_decides_and_the_receiver_reads_it_without_the_shelf()
    {
        var (route, goods) = await SentAsync(5);
        var id = route.Document.Id;
        using var manager = await route.Source.OperatorAsync(Resolver);
        using var watching = await route.Source.OperatorAsync(Resolver, BranchAccessLevel.View);
        using var receiving = await route.Target.OperatorAsync([.. Resolver, TransferPermissions.Receive]);
        using var sending = await route.Source.OperatorAsync([TransferPermissions.View, TransferPermissions.Create]);

        Assert.True((await manager.TransferAsync(id)).CanResolve);
        foreach (var client in new[] { watching, receiving, sending })
        {
            Assert.False((await client.TransferAsync(id)).CanResolve);
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.LoseTransferAsync(id, Lost(goods, 1)))).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await RefusedAsync(client.KeepTransferAsync(id, Kept(goods, 1, route.Source.Bin("A-01").Id)))).Status);
        }

        await WrittenAsync(manager.KeepTransferAsync(id, Kept(goods, 2, route.Source.Bin("A-02").Id)));
        await WrittenAsync(manager.LoseTransferAsync(id, Lost(goods, 1)));

        var seen = await receiving.TransferAsync(id);
        Assert.Equal((2m, 1m, 2m), (seen.Lines[0].Kept, seen.Lines[0].Lost, seen.Lines[0].OnTheWay));
        Assert.Equal(["Yolda düşmüş", "Araçtan geri indi", null], seen.Steps.Select(s => s.Reason));
        Assert.All(seen.Steps.SelectMany(s => s.Lines), l => Assert.Null(l.Place));
        Assert.Equal("A-02", (await watching.TransferAsync(id)).Steps[1].Lines[0].Place);
    }

    /// <summary>K17: neither is undone, in general "Geri al" or anywhere else.</summary>
    [Fact]
    public async Task A_decision_is_not_undone()
    {
        var (route, goods) = await SentAsync(5);
        var (admin, id) = (route.Source.Admin, route.Document.Id);
        foreach (var written in new[]
        {
            await WrittenAsync(admin.KeepTransferAsync(id, Kept(goods, 2, route.Source.Bin("A-02").Id))), await WrittenAsync(admin.LoseTransferAsync(id, Lost(goods, 1))),
        })
        {
            var reason = (await admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi")).Id;
            Assert.Equal((HttpStatusCode.BadRequest, StockPosting.TransferReversalMessage), await RefusedAsync(admin.PostAsJsonAsync(
                $"/api/stock/movements/{written.Operation.MovementId}/reverse", new ReverseMovementRequest(reason, null), TestContext.Current.CancellationToken)));
        }
    }
}
