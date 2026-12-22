using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The engine's goods receipt kinds (T2-01, K6, K7, K9): the control posts sound goods into Gelenler and holds damaged and
/// excess goods in Hasarlı under the receipt; a decision releases them (to Gelenler or to plain Hasarlı) or returns them to
/// the supplier; their movements are reversed from the receipt's screen only.
/// </summary>
public sealed class ReceiptMovementTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    internal static PostingRequest Control(StockWorld world, DocumentRef receipt, Guid productId, decimal sound, decimal held, DateOnly? arrival = null, Guid? supplier = null)
    {
        var batch = new NewBatch(arrival, null, supplier ?? world.Supplier.Id, receipt);
        var lines = new List<PostingLine>();
        if (sound > 0)
        {
            lines.Add(new PostingLine(productId, sound, To: new StockTarget(world.Area(BinKind.Incoming).Id), Batch: batch));
        }

        if (held > 0)
        {
            lines.Add(new PostingLine(productId, held, To: new StockTarget(world.Area(BinKind.Damaged).Id, Document: receipt), Batch: batch));
        }

        return new PostingRequest(MovementKind.GoodsReceipt, lines, Document: receipt);
    }

    internal static DocumentRef NewReceipt() => new(DocumentKind.GoodsReceipt, Guid.NewGuid());

    [Fact]
    public async Task The_control_puts_sound_goods_in_Gelenler_and_holds_the_rest_in_Hasarli_under_the_receipt_in_one_batch()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = NewReceipt();
        var arrival = new DateOnly(2026, 12, 1);

        var posted = await world.PostedAsync(Control(world, receipt, product.Id, 8, 2, arrival));

        var quants = await world.QuantsAsync(product.Id);
        var incoming = Assert.Single(quants, q => q.BinKind == BinKind.Incoming);
        var held = Assert.Single(quants, q => q.BinKind == BinKind.Damaged);
        Assert.Equal((8m, DocumentKind.None), (incoming.Quantity, incoming.DocumentKind));
        Assert.Equal((2m, DocumentKind.GoodsReceipt, receipt.Id), (held.Quantity, held.DocumentKind, held.DocumentId));
        Assert.Equal(incoming.BatchId, held.BatchId);
        var batch = await world.BatchAsync(incoming.BatchId);
        Assert.Equal((arrival, DocumentKind.GoodsReceipt, receipt.Id), (batch.ReceiptDate, batch.SourceDocumentKind, batch.SourceDocumentId));
        Assert.Equal((MovementKind.GoodsReceipt, DocumentKind.GoodsReceipt), ((await world.MovementAsync(posted.MovementId)).Kind, (await world.MovementAsync(posted.MovementId)).DocumentKind));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_goods_receipt_needs_an_active_supplier_and_its_own_receipt_in_Hasarli()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = NewReceipt();

        var noSupplier = await world.PostAsync(Control(world, receipt, product.Id, 1, 0) with
        {
            Lines = [new PostingLine(product.Id, 1, To: new StockTarget(world.Area(BinKind.Incoming).Id), Batch: new NewBatch(SourceDocument: receipt))],
        });
        var notSupplier = await world.PostAsync(Control(world, receipt, product.Id, 1, 0, supplier: customer.Id));
        var plainHasarli = await world.PostAsync(new PostingRequest(MovementKind.GoodsReceipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Area(BinKind.Damaged).Id), Batch: new NewBatch(null, null, world.Supplier.Id, receipt))], Document: receipt));
        var shelf = await world.PostAsync(new PostingRequest(MovementKind.GoodsReceipt,
            [new PostingLine(product.Id, 1, To: new StockTarget(world.Bin("AA01").Id), Batch: new NewBatch(null, null, world.Supplier.Id, receipt))], Document: receipt));

        Assert.Equal(StockPosting.SupplierRequiredMessage, noSupplier.Failure!.Message);
        Assert.Equal("lines[0].supplierId", notSupplier.Failure!.Field);
        Assert.Equal("lines[0].to", plainHasarli.Failure!.Field);
        Assert.Equal("lines[0].to", shelf.Failure!.Field);
    }

    [Fact]
    public async Task A_release_moves_held_goods_to_Gelenler_or_to_plain_Hasarli_and_a_return_takes_them_out()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = NewReceipt();
        await world.PostedAsync(Control(world, receipt, product.Id, 5, 6));
        var damaged = world.Area(BinKind.Damaged).Id;
        var source = new StockSource(world.Branch.Id, Document: receipt);

        await world.PostedAsync(new PostingRequest(MovementKind.ReceiptRelease, [new PostingLine(product.Id, 2, From: source, To: new StockTarget(world.Area(BinKind.Incoming).Id))], Document: receipt));
        await world.PostedAsync(new PostingRequest(MovementKind.ReceiptRelease, [new PostingLine(product.Id, 1, From: source, To: new StockTarget(damaged))], Document: receipt));
        var returned = await world.PostedAsync(new PostingRequest(MovementKind.SupplierReturn, [new PostingLine(product.Id, 3, From: source)], PartyId: world.Supplier.Id, Document: receipt));

        var quants = await world.QuantsAsync(product.Id);
        Assert.Equal(7m, quants.Where(q => q.BinKind == BinKind.Incoming).Sum(q => q.Quantity));
        Assert.Equal(1m, quants.Where(q => q.BinKind == BinKind.Damaged && q.DocumentKind == DocumentKind.None).Sum(q => q.Quantity));
        Assert.Equal(0m, quants.Where(q => q.DocumentKind == DocumentKind.GoodsReceipt).Sum(q => q.Quantity));
        Assert.Equal(world.Supplier.Id, (await world.MovementAsync(returned.MovementId)).PartyId);
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_reversal_can_carry_its_document_step_in_the_same_transaction()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var receipt = NewReceipt();
        var posted = await world.PostedAsync(Control(world, receipt, product.Id, 3, 0));
        var refusing = new PostingDocumentHeader((_, _) => Task.FromResult<PostingFailure?>(PostingFailure.Invalid("receipt", "Belge değişti.")));
        var ran = false;
        var accepting = new PostingDocumentHeader((_, _) =>
        {
            ran = true;
            return Task.FromResult<PostingFailure?>(null);
        });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var refused = await scope.ServiceProvider.GetRequiredService<IStockPosting>().ReverseAsync(posted.MovementId, "Yanlış", world.Actor, Ct, refusing);
            Assert.Equal("Belge değişti.", refused.Failure!.Message);
        }

        Assert.Equal(3m, (await world.QuantsAsync(product.Id)).Sum(q => q.Quantity));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var reversed = await scope.ServiceProvider.GetRequiredService<IStockPosting>().ReverseAsync(posted.MovementId, "Yanlış", world.Actor, Ct, accepting);
            Assert.True(reversed.Succeeded, reversed.Failure?.Message);
        }

        Assert.True(ran);
        Assert.Equal(0m, (await world.QuantsAsync(product.Id)).Sum(q => q.Quantity));
    }

    [Fact]
    public async Task The_general_reversal_refuses_a_goods_receipt_movement_and_its_detail_offers_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var posted = await world.PostedAsync(Control(world, NewReceipt(), product.Id, 3, 1));
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");

        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{posted.MovementId}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        using var noReason = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{posted.MovementId}/reverse", new ReverseMovementRequest(null, null), Ct);
        var detail = await world.Admin.MovementAsync(posted.MovementId);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains(MovementReversalEndpoints.ReceiptMessage, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Contains(MovementReversalEndpoints.ReceiptMessage, await noReason.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.False(detail.CanReverse);
        Assert.Equal(4m, (await world.QuantsAsync(product.Id)).Sum(q => q.Quantity));
    }

    [Fact]
    public async Task The_kinds_have_their_names()
    {
        await Task.CompletedTask;
        Assert.Equal(("Mal kabul", "Mal kabul kararı", "Tedarikçiye iade"),
            (MovementTexts.KindName(MovementKind.GoodsReceipt), MovementTexts.KindName(MovementKind.ReceiptRelease), MovementTexts.KindName(MovementKind.SupplierReturn)));
        Assert.True(MovementTexts.PriceIsPurchase(MovementKind.GoodsReceipt));
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.False(await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().StockMovements.AnyAsync(m => m.Id == Guid.Empty, Ct));
    }
}
