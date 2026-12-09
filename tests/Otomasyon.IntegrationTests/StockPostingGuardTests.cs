using System.Net;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the posting refuses before it writes (issue 10): access at the location, counted and inactive bins, the closed
/// Ayrılanlar, documents in the wrong place, another location, a missing reason and a kind in the wrong place.
/// </summary>
public sealed class StockPostingGuardTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static PostingRequest Receipt(StockWorld world, Guid productId, Guid binId, DocumentRef document = default) =>
        new(MovementKind.Receipt, [new PostingLine(productId, 1, To: new StockTarget(binId, Document: document), Batch: world.Bought())]);

    [Fact]
    public async Task Only_operate_access_at_that_location_may_post()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await InventoryTestData.CreateBranchAsync(world.Admin, "G" + Guid.NewGuid().ToString("N")[..7].ToUpperInvariant());
        var product = await world.BearingAsync();
        var (viewer, viewerClient) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.goren", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        var (elsewhere, elsewhereClient) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.baskayerde", [],
            new UserBranchAccessEntry(other.Id, BranchAccessLevel.Operate));
        var (worker, workerClient) = await InventoryTestData.UserAsync(factory, world.Admin, "stok.isleyen", [],
            new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.Operate));
        viewerClient.Dispose();
        elsewhereClient.Dispose();
        workerClient.Dispose();

        var seen = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id), new PostingActor(viewer.Id));
        var away = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id), new PostingActor(elsewhere.Id));
        var done = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id), new PostingActor(worker.Id));

        Assert.Equal((PostingFailureCode.Forbidden, StockPosting.NoAccessMessage), (seen.Failure!.Code, seen.Failure.Message));
        Assert.Equal(PostingFailureCode.Forbidden, away.Failure!.Code);
        Assert.True(done.Succeeded, done.Failure?.Message);
        Assert.Equal(worker.Id, (await world.MovementAsync(done.Posted!.MovementId)).CreatedBy);
    }

    [Fact]
    public async Task A_counted_bin_lets_nothing_out_and_by_default_nothing_in()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var named = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        var picked = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: world.Branch.Id)]));
        var entry = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id));

        Assert.Equal((PostingFailureCode.Invalid, CountLockPolicy.ExitMessage, "lines[0].from"), (named.Failure!.Code, named.Failure.Message, named.Failure.Field));
        Assert.Equal(PostingFailureCode.InsufficientStock, picked.Failure!.Code);
        Assert.Equal((CountLockPolicy.EntryMessage, "lines[0].to"), (entry.Failure!.Message, entry.Failure.Field));
        Assert.Equal(5m, await world.QuantityAsync(product.Id, "A-01"));

        await world.SetCountLockAsync("A-01", null);
        Assert.True((await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]))).Succeeded);
    }

    [Fact]
    public async Task An_inactive_bin_takes_no_goods()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        using (var response = await InventoryTestData.PutBinAsync(world.Admin, world.Bin("A-01").Id, "A-01", null, isActive: false))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var outcome = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id));

        Assert.Equal((StockPosting.InactiveTargetMessage, "lines[0].to"), (outcome.Failure!.Message, outcome.Failure.Field));
        Assert.Empty(await world.QuantsAsync(product.Id));
    }

    [Fact]
    public async Task A_closed_reserved_area_takes_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Reserve,
        [
            new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id),
                To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: new DocumentRef(DocumentKind.Reservation, Guid.NewGuid()))),
        ]));

        Assert.Equal(StockPosting.ClosedReservedMessage, outcome.Failure!.Message);
    }

    [Fact]
    public async Task Ayrilanlar_holds_goods_only_for_a_document_and_a_shelf_holds_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        PostingRequest Reserve(DocumentRef document) => new(MovementKind.Reserve,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: document))]);

        var bare = await world.PostAsync(Reserve(DocumentRef.None));
        var held = await world.PostAsync(Reserve(new DocumentRef(DocumentKind.Reservation, Guid.NewGuid())));
        var shelf = await world.PostAsync(Receipt(world, product.Id, world.Bin("A-01").Id, new DocumentRef(DocumentKind.GoodsReceipt, Guid.NewGuid())));

        Assert.Equal("lines[0].to", bare.Failure!.Field);
        Assert.True(held.Succeeded, held.Failure?.Message);
        Assert.Equal("lines[0].to", shelf.Failure!.Field);
        Assert.Equal(1m, await world.QuantityAsync(product.Id, BinAreas.ReservedCode));
    }

    [Fact]
    public async Task One_posting_stays_at_one_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var other = await StockWorld.CreateAsync(factory, true, "B-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);

        var outcome = await world.PostAsync(new PostingRequest(MovementKind.Move,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(other.Bin("B-01").Id))]));

        Assert.Equal(MovementRules.CrossBranchMessage, outcome.Failure!.Message);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
    }

    [Fact]
    public async Task A_correction_needs_a_reason_and_a_kind_keeps_to_its_places()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 2);
        var correction = new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-02").Id));

        var bare = await world.PostAsync(new PostingRequest(MovementKind.Correction, [correction]));
        var intoDamaged = await world.PostAsync(Receipt(world, product.Id, world.Area(BinKind.Damaged).Id));
        var saleWithTarget = await world.PostAsync(new PostingRequest(MovementKind.Sale, [correction]));
        var corrected = await world.PostAsync(new PostingRequest(MovementKind.Correction, [correction], Reason: "Yanlış rafta"));

        Assert.Equal("reason", bare.Failure!.Field);
        Assert.Equal(PostingFailureCode.Invalid, intoDamaged.Failure!.Code);
        Assert.Equal(PostingFailureCode.Invalid, saleWithTarget.Failure!.Code);
        Assert.True(corrected.Succeeded, corrected.Failure?.Message);
        Assert.Equal(1m, await world.QuantityAsync(product.Id, "A-02"));
    }

    [Fact]
    public async Task An_unknown_card_or_bin_is_not_found()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();

        var card = await world.PostAsync(Receipt(world, Guid.NewGuid(), world.Bin("A-01").Id));
        var bin = await world.PostAsync(Receipt(world, product.Id, Guid.NewGuid()));

        Assert.Equal((PostingFailureCode.NotFound, "lines[0].productId"), (card.Failure!.Code, card.Failure.Field));
        Assert.Equal((PostingFailureCode.NotFound, "lines[0].to"), (bin.Failure!.Code, bin.Failure.Field));
    }
}
