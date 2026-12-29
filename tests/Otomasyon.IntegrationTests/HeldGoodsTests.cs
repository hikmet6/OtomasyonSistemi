using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Goods held in Hasarlı under a goods receipt (T2-01, K7): no ordinary operation takes them. The smart pick matches the
/// document exactly, so a sale, a reservation, a waste, a return to the shelf or a condition change without the receipt
/// finds none of them; the plain damaged goods of the same card stay usable; they are not for sale.
/// </summary>
public sealed class HeldGoodsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static async Task<(StockWorld World, Guid ProductId, DocumentRef Receipt)> HeldAsync(OtomasyonApiFactory factory)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = ReceiptMovementTests.NewReceipt();
        await world.PostedAsync(ReceiptMovementTests.Control(world, receipt, product.Id, 0, 5));
        return (world, product.Id, receipt);
    }

    [Fact]
    public async Task Held_goods_cannot_be_sold_reserved_wasted_restored_or_repacked()
    {
        var (world, productId, _) = await HeldAsync(factory);
        var damaged = world.Area(BinKind.Damaged).Id;
        var branch = new StockSource(world.Branch.Id);
        var named = new StockSource(BinId: damaged);

        var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [new PostingLine(productId, 1, From: branch)]));
        var reserve = await world.PostAsync(new PostingRequest(MovementKind.Reserve,
            [new PostingLine(productId, 1, From: branch, To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())))]));
        var waste = await world.PostAsync(new PostingRequest(MovementKind.Waste, [new PostingLine(productId, 1, From: named)], Reason: "Kırık"));
        var restore = await world.PostAsync(new PostingRequest(MovementKind.RestoreFromDamaged,
            [new PostingLine(productId, 1, From: branch, To: new StockTarget(world.Bin("AA01").Id))]));
        var repack = await world.PostAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(productId, 1, From: named, To: new StockTarget(damaged, world.Open))]));
        var move = await world.PostAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(productId, 1, From: named, To: new StockTarget(world.Bin("AA01").Id))]));

        foreach (var refused in new[] { sale, reserve, waste, restore, repack })
        {
            Assert.Equal(PostingFailureCode.InsufficientStock, refused.Failure!.Code);
        }

        Assert.Equal("lines[0].from", move.Failure!.Field);
        Assert.Equal(5m, (await world.QuantsAsync(productId)).Sum(q => q.Quantity));
    }

    [Fact]
    public async Task An_ordinary_operation_cannot_name_the_receipt_to_reach_them()
    {
        var (world, productId, receipt) = await HeldAsync(factory);

        var waste = await world.PostAsync(new PostingRequest(MovementKind.Waste,
            [new PostingLine(productId, 1, From: new StockSource(world.Branch.Id, Document: receipt))], Reason: "Kırık"));
        var named = await world.PostAsync(new PostingRequest(MovementKind.Waste,
            [new PostingLine(productId, 1, From: new StockSource(BinId: world.Area(BinKind.Damaged).Id, Document: receipt))], Reason: "Kırık"));

        Assert.Equal(("lines[0].from", MovementRules.UntiedMessage), (waste.Failure!.Field, waste.Failure.Message));
        Assert.Equal(("lines[0].from", MovementRules.UntiedMessage), (named.Failure!.Field, named.Failure.Message));
    }

    [Fact]
    public async Task A_counts_difference_never_reaches_held_goods()
    {
        // Hasarlı is counted since T2-10 (K5), but goods held there are the receipt's (review T2-01 engine M-8): the count's own
        // movement takes none of them, whether it names their document or not.
        var (world, productId, held) = await HeldAsync(factory);
        var damaged = world.Area(BinKind.Damaged).Id;
        var count = await world.Admin.StartedAsync(damaged);
        PostingRequest Shortage(DocumentRef from) => new(MovementKind.CountAdjustment,
            [new PostingLine(productId, 1, From: new StockSource(BinId: damaged, Document: from))],
            Reason: "Sayım farkı", Document: new DocumentRef(DocumentKind.CountSession, count.Header.Id));

        var plain = await world.PostAsync(Shortage(DocumentRef.None));
        var named = await world.PostAsync(Shortage(held));

        Assert.Equal(PostingFailureCode.InsufficientStock, plain.Failure!.Code);
        Assert.Equal(MovementRules.UntiedMessage, named.Failure!.Message);
        Assert.Equal(5m, (await world.QuantsAsync(productId)).Single().Quantity);
    }

    [Fact]
    public async Task The_plain_damaged_goods_of_the_same_card_stay_usable_and_held_goods_are_not_for_sale()
    {
        var (world, productId, _) = await HeldAsync(factory);
        await world.ReceiveAsync(productId, "AA01", 4);
        await world.DamageAsync(productId, "AA01", 2);

        await world.PostedAsync(new PostingRequest(MovementKind.Waste,
            [new PostingLine(productId, 1, From: new StockSource(BinId: world.Area(BinKind.Damaged).Id))], Reason: "Kırık"));
        await world.PostedAsync(new PostingRequest(MovementKind.RestoreFromDamaged,
            [new PostingLine(productId, 1, From: new StockSource(world.Branch.Id), To: new StockTarget(world.Bin("AA01").Id))]));
        var tooMuch = await world.PostAsync(new PostingRequest(MovementKind.Waste,
            [new PostingLine(productId, 1, From: new StockSource(BinId: world.Area(BinKind.Damaged).Id))], Reason: "Kırık"));

        var row = Assert.Single((await world.Admin.StockStatusAsync($"?productId={productId}")).Items);
        Assert.Equal(PostingFailureCode.InsufficientStock, tooMuch.Failure!.Code);
        Assert.Equal((3m, 3m, 5m), (row.Shelf, row.Available, row.Damaged));
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }
}
