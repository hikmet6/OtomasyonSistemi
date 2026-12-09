using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The count lock in the posting engine (issue 12, S1 a): nothing goes out of a counted shelf and nothing comes in; the
/// smart pick passes it by; only the count's own difference (a count adjustment carrying that count) passes. A count's
/// surplus may come onto a passive card (10-S5), the undocumented correction entry of 11 may not.
/// </summary>
public sealed class CountLockEngineTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static PostingRequest Receipt(StockWorld world, Guid productId, string bin) =>
        new(MovementKind.Receipt, [new PostingLine(productId, 1, To: new StockTarget(world.Bin(bin).Id), Batch: world.Bought())]);

    private static PostingRequest Move(StockWorld world, Guid productId, string from, string to, MovementKind kind = MovementKind.Move) =>
        new(kind, [new PostingLine(productId, 1, From: new StockSource(BinId: world.Bin(from).Id), To: new StockTarget(world.Bin(to).Id))], Reason: "Deneme");

    private static PostingRequest Shortage(StockWorld world, Guid productId, string bin, decimal quantity, DocumentRef document) =>
        new(MovementKind.CountAdjustment, [new PostingLine(productId, quantity, From: new StockSource(BinId: world.Bin(bin).Id))], Reason: "Sayım farkı", Document: document);

    private static PostingRequest Surplus(StockWorld world, Guid productId, string bin, decimal quantity, DocumentRef document) =>
        new(MovementKind.CountAdjustment,
            [new PostingLine(productId, quantity, To: new StockTarget(world.Bin(bin).Id), Batch: new NewBatch(SourceDocument: document))],
            Reason: "Sayım farkı", Document: document);

    [Fact]
    public async Task Nothing_goes_out_of_a_counted_shelf_and_nothing_comes_in()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReceiveAsync(product.Id, "A-02", 5);
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var sale = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        var receipt = await world.PostAsync(Receipt(world, product.Id, "A-01"));
        var moveOut = await world.PostAsync(Move(world, product.Id, "A-01", "A-02"));
        var moveIn = await world.PostAsync(Move(world, product.Id, "A-02", "A-01"));
        var correctIn = await world.PostAsync(Move(world, product.Id, "A-02", "A-01", MovementKind.Correction));
        var condition = await world.PostAsync(new PostingRequest(MovementKind.ConditionChange,
            [new PostingLine(product.Id, 1, From: new StockSource(BinId: world.Bin("A-01").Id), To: new StockTarget(world.Bin("A-01").Id, world.Open))]));

        Assert.Equal((CountLockPolicy.ExitMessage, "lines[0].from"), (sale.Failure!.Message, sale.Failure.Field));
        Assert.Equal((CountLockPolicy.EntryMessage, "lines[0].to"), (receipt.Failure!.Message, receipt.Failure.Field));
        Assert.Equal(CountLockPolicy.ExitMessage, moveOut.Failure!.Message);
        Assert.Equal((CountLockPolicy.EntryMessage, "lines[0].to"), (moveIn.Failure!.Message, moveIn.Failure.Field));
        Assert.Equal(CountLockPolicy.EntryMessage, correctIn.Failure!.Message);
        Assert.Equal(PostingFailureCode.Invalid, condition.Failure!.Code);
        Assert.Contains("sayımda", condition.Failure.Message, StringComparison.Ordinal);
        Assert.Equal((5m, 5m), (await world.QuantityAsync(product.Id, "A-01"), await world.QuantityAsync(product.Id, "A-02")));
    }

    [Fact]
    public async Task The_smart_pick_passes_a_counted_shelf_by()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5, new DateOnly(2026, 6, 1));
        await world.ReceiveAsync(product.Id, "A-02", 2, new DateOnly(2026, 7, 1));
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var picked = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 2, branchId: world.Branch.Id)]));
        var short_ = await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, branchId: world.Branch.Id)]));

        Assert.All(picked.Lines, l => Assert.Equal(world.Bin("A-02").Id, l.FromBinId));
        Assert.Equal(PostingFailureCode.InsufficientStock, short_.Failure!.Code);
    }

    [Fact]
    public async Task Goods_taken_back_from_a_reservation_do_not_go_onto_a_counted_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-02", 5);
        var document = new DocumentRef(DocumentKind.Reservation, Guid.NewGuid());
        await world.PostedAsync(new PostingRequest(MovementKind.Reserve,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id), To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: document))],
            PartyId: customer.Id, Document: document));
        await world.SetCountLockAsync("A-01", Guid.NewGuid());

        var back = await world.PostAsync(new PostingRequest(MovementKind.Unreserve,
            [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id, Document: document), To: new StockTarget(world.Bin("A-01").Id))],
            PartyId: customer.Id, Document: document));

        Assert.Equal((CountLockPolicy.EntryMessage, "lines[0].to"), (back.Failure!.Message, back.Failure.Field));
    }

    [Fact]
    public async Task The_counts_own_shortage_and_surplus_pass_its_lock_and_nothing_else_does()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var found = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var count = Guid.NewGuid();
        var own = new DocumentRef(DocumentKind.CountSession, count);
        var other = new DocumentRef(DocumentKind.CountSession, Guid.NewGuid());
        await world.SetCountLockAsync("A-01", count);

        var otherShort = await world.PostAsync(Shortage(world, product.Id, "A-01", 1, other));
        var otherSurplus = await world.PostAsync(Surplus(world, found.Id, "A-01", 1, other));
        var undocumented = await world.PostAsync(Surplus(world, found.Id, "A-01", 1, DocumentRef.None));
        var ownShort = await world.PostAsync(Shortage(world, product.Id, "A-01", 2, own));
        var ownSurplus = await world.PostAsync(Surplus(world, found.Id, "A-01", 1, own));

        Assert.Equal(CountLockPolicy.ExitMessage, otherShort.Failure!.Message);
        Assert.Equal(CountLockPolicy.EntryMessage, otherSurplus.Failure!.Message);
        Assert.Equal(CountLockPolicy.EntryMessage, undocumented.Failure!.Message);
        Assert.True(ownShort.Succeeded, ownShort.Failure?.Message);
        Assert.True(ownSurplus.Succeeded, ownSurplus.Failure?.Message);
        Assert.Equal((3m, 1m), (await world.QuantityAsync(product.Id, "A-01"), await world.QuantityAsync(found.Id, "A-01")));
        var batch = await world.BatchAsync(ownSurplus.Posted!.Lines[0].BatchId);
        Assert.Equal(((Guid?)null, DocumentKind.CountSession, count), (batch.SupplierId, batch.SourceDocumentKind, batch.SourceDocumentId));
        var movement = await world.MovementAsync(ownShort.Posted!.MovementId);
        Assert.Equal((MovementKind.CountAdjustment, DocumentKind.CountSession, count), (movement.Kind, movement.DocumentKind, movement.DocumentId));
    }

    [Fact]
    public async Task A_reversal_off_or_onto_a_counted_shelf_is_refused_at_once_with_the_lock_message()
    {
        // Review 12, I-1: a reversal's sources are fixed, so a locked one is refused, never picked again 32 times.
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        var receipt = await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.ReceiveAsync(product.Id, "A-02", 5);
        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-02").Id)]));
        await world.SetCountLockAsync("A-01", Guid.NewGuid());
        await world.SetCountLockAsync("A-02", Guid.NewGuid());

        var watch = System.Diagnostics.Stopwatch.StartNew();
        var offLocked = await world.ReverseAsync(receipt.MovementId, "Yanlış raf");
        var ontoLocked = await world.ReverseAsync(sale.MovementId, "Yanlış satış");
        watch.Stop();

        Assert.Equal((CountLockPolicy.ExitMessage, "lines[0].from"), (offLocked.Failure!.Message, offLocked.Failure.Field));
        Assert.Equal((CountLockPolicy.EntryMessage, "lines[0].to"), (ontoLocked.Failure!.Message, ontoLocked.Failure.Field));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(3), $"The two reversals took {watch.Elapsed}.");
        Assert.Equal((5m, 4m), (await world.QuantityAsync(product.Id, "A-01"), await world.QuantityAsync(product.Id, "A-02")));
    }

    [Fact]
    public async Task When_the_lock_is_gone_everything_passes_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);
        await world.SetCountLockAsync("A-01", Guid.NewGuid());
        await world.SetCountLockAsync("A-01", null);

        Assert.True((await world.PostAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]))).Succeeded);
        Assert.True((await world.PostAsync(Receipt(world, product.Id, "A-01"))).Succeeded);
        Assert.True((await world.PostAsync(Move(world, product.Id, "A-01", "A-02"))).Succeeded);
    }

    [Fact]
    public async Task A_counts_surplus_may_come_onto_a_passive_card_and_the_undocumented_correction_entry_may_not()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var request = new SaveProductRequest(
            product.CategoryId, null, product.BrandId, product.Designation, product.Name, product.UnitId, IsActive: false, RowVersion: product.RowVersion);
        using (var response = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", request, Ct))
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        }

        var count = Guid.NewGuid();
        var counted = await world.PostAsync(Surplus(world, product.Id, "A-01", 2, new DocumentRef(DocumentKind.CountSession, count)));
        var corrected = await world.PostAsync(Surplus(world, product.Id, "A-01", 1, DocumentRef.None));

        Assert.True(counted.Succeeded, counted.Failure?.Message);
        Assert.Equal(StockPosting.PassiveCardMessage, corrected.Failure!.Message);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "A-01"));
    }
}
