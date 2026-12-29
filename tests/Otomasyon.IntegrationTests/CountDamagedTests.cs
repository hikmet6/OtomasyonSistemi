using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Counting Hasarlı with goods of a receipt that wait for a decision there (T2-10, K5): who counts blind cannot tell them from
/// the others, so both are compared with the count; the difference is written to the free goods only, and a shortage beyond
/// those waits for the decision.
/// </summary>
public sealed class CountDamagedTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string HeldMessage = "Eksik, karar bekleyen maldan; önce uyuşmazlığı sonuçlandırın.";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>A world whose Hasarlı holds these goods of one card: held under a receipt, and free ones.</summary>
    private async Task<(StockWorld World, Guid Product, ReceiptDetail Receipt)> WorldAsync(decimal held, decimal free)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = (await world.GreaseAsync()).Id;
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product, held, 0, held)));
        if (free > 0)
        {
            await world.ReceiveAsync(product, "AA01", free);
            await world.DamageAsync(product, "AA01", free);
        }

        return (world, product, receipt);
    }

    private static Guid Damaged(StockWorld world) => world.Area(BinKind.Damaged).Id;

    /// <summary>Hasarlı counted with this much of the product and finished.</summary>
    private static async Task<(Guid Id, CountStatus Status)> FinishedAsync(StockWorld world, Guid product, decimal counted)
    {
        var count = await world.Admin.StartedAsync(Damaged(world));
        if (counted > 0)
        {
            await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, counted));
        }

        return (count.Header.Id, (await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: counted == 0)).Status);
    }

    private static async Task<HttpResponseMessage> ApproveAsync(StockWorld world, Guid id) => await world.Admin.ApproveCountAsync(id, new ApproveCountRequest(
        StockOperationTestData.NewKey(), (await world.Admin.ReviewAsync(id)).Stamp, (await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı")).Id));

    /// <summary>What Hasarlı holds of the product: under the receipt, and free.</summary>
    private static async Task<(decimal Held, decimal Free)> StockAsync(StockWorld world, Guid product)
    {
        var quants = (await world.QuantsAsync(product)).Where(q => q.BinId == Damaged(world)).ToList();
        return (quants.Where(q => q.DocumentKind == DocumentKind.GoodsReceipt).Sum(q => q.Quantity), quants.Where(q => q.DocumentKind == DocumentKind.None).Sum(q => q.Quantity));
    }

    /// <summary>A refusal names the area as the screens do, not as a shelf (review S-M-7).</summary>
    [Fact]
    public async Task More_than_lies_in_Hasarlı_is_refused_with_its_name()
    {
        var (world, product, _) = await WorldAsync(5, 2);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product, 3, Damaged(world))], Reason: "Kırık"));

        Assert.Equal("Hasarlı'da 2 var, 3 istendi.", outcome.Failure!.Message);
    }

    /// <summary>F-13.</summary>
    [Theory]
    [InlineData(5, 0)]
    [InlineData(5, 2)]
    public async Task Goods_waiting_for_a_decision_are_counted_with_the_rest(int held, int free)
    {
        var (world, product, _) = await WorldAsync(held, free);

        var (id, status) = await FinishedAsync(world, product, held + free);

        Assert.Equal(CountStatus.Approved, status);
        var result = await world.InventoryAsync(db => db.CountResults.AsNoTracking().SingleAsync(r => r.SessionId == id, Ct));
        Assert.Equal((held + free, held + free), ((int)result.SystemQuantity, (int)result.CountedQuantity));
        Assert.Equal((held, free), await StockAsync(world, product));
    }

    [Theory]
    [InlineData(6, 1)]
    [InlineData(5, 0)]
    [InlineData(9, 4)]
    public async Task The_difference_is_written_to_the_free_goods_only(int counted, int freeAfter)
    {
        var (world, product, receipt) = await WorldAsync(5, 2);
        var (id, status) = await FinishedAsync(world, product, counted);
        var review = await world.Admin.ReviewAsync(id);

        using var approved = await ApproveAsync(world, id);

        Assert.Equal(CountStatus.PendingApproval, status);
        Assert.Equal((7m, (decimal)counted), (Assert.Single(review.Rows).System, review.Rows[0].Counted));
        var held = Assert.Single(review.Held);
        Assert.Equal((receipt.Id, receipt.Code, product, 5m), (held.ReceiptId, held.ReceiptCode, held.ProductId, held.Quantity));
        Assert.Equal((review.Rows[0].InternalCode, review.Rows[0].ConditionName, review.Rows[0].BaseUnitName), (held.InternalCode, held.ConditionName, held.BaseUnitName));
        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal((5m, freeAfter), await StockAsync(world, product));
        await world.AssertLedgerMatchesBalancesAsync(product);
    }

    /// <summary>F-14: a shortage that only held goods can explain waits for their decision; after it the same count is approved.</summary>
    [Theory]
    [InlineData(0, 4)]
    [InlineData(2, 4)]
    public async Task A_shortage_of_held_goods_waits_for_their_decision(int free, int counted)
    {
        var (world, product, receipt) = await WorldAsync(5, free);
        var (id, _) = await FinishedAsync(world, product, counted);

        using var refused = await ApproveAsync(world, id);

        Assert.Equal((HttpStatusCode.Conflict, HeldMessage), await CountTestData.RefusedAsync(refused));
        Assert.Equal((5m, free), await StockAsync(world, product));
        Assert.Equal(CountStatus.PendingApproval, (await world.Admin.CountAsync(id)).Header.Status);

        await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Accept);
        Assert.Empty((await world.Admin.ReviewAsync(id)).Held);
        using var approved = await ApproveAsync(world, id);

        Assert.Equal(HttpStatusCode.OK, approved.StatusCode);
        Assert.Equal((0m, counted), await StockAsync(world, product));
    }

    /// <summary>With the held goods gone back to the supplier, the shortage has nothing left to be taken from: a new count.</summary>
    [Fact]
    public async Task When_the_held_goods_have_left_since_the_count_goes_back()
    {
        var (world, product, receipt) = await WorldAsync(5, 0);
        var (id, _) = await FinishedAsync(world, product, 4);
        var waiting = await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Damaged), DiscrepancyDecision.Return);
        await world.Admin.SteppedAsync(receipt.Id, waiting.Of(DiscrepancyType.Damaged), "returned");

        using var refused = await ApproveAsync(world, id);

        Assert.Equal((HttpStatusCode.Conflict, "Sayımdan sonra buradan mal çıkmış; 'Yeniden say' ile geri gönderin."), await CountTestData.RefusedAsync(refused));
        Assert.Equal((0m, 0m), await StockAsync(world, product));
    }

    /// <summary>Held goods of another card explain nothing.</summary>
    [Fact]
    public async Task Held_goods_of_another_card_do_not_explain_a_shortage()
    {
        var (world, held, _) = await WorldAsync(5, 0);
        var other = (await world.GreaseAsync()).Id;
        await world.ReceiveAsync(other, "AA01", 3);
        await world.DamageAsync(other, "AA01", 3);
        var count = await world.Admin.StartedAsync(Damaged(world));
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(held, 5), CountTestData.Pile(other, 1));
        await world.Admin.SubmittedAsync(count.Header.Id);
        await world.PostedAsync(new PostingRequest(MovementKind.Waste,
            [StockWorld.Out(other, 2, Damaged(world))], Reason: "Kırık"));

        using var refused = await ApproveAsync(world, count.Header.Id);

        Assert.Equal((HttpStatusCode.Conflict, "Sayımdan sonra buradan mal çıkmış; 'Yeniden say' ile geri gönderin."), await CountTestData.RefusedAsync(refused));
    }

    /// <summary>They lie in Hasarlı alone, so no other count sees them.</summary>
    [Fact]
    public async Task A_count_of_Gelenler_names_no_held_goods()
    {
        var (world, product, _) = await WorldAsync(5, 0);
        await world.ReceiveIntoIncomingAsync(product, 3);
        var count = await world.Admin.StartedAsync(world.Incoming());
        await world.Admin.CountedAsync(count.Header.Id, CountTestData.Pile(product, 2));
        await world.Admin.SubmittedAsync(count.Header.Id);

        var review = await world.Admin.ReviewAsync(count.Header.Id);

        Assert.Equal(3m, Assert.Single(review.Rows).System);
        Assert.Empty(review.Held);
    }
}
