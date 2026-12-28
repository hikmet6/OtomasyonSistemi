using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two locations and one transfer between them (T2-06), for the tests that post straight to the engine: a movement needs only
/// the document's reference. The sender has the shelf A-01, the receiver B-01.
/// </summary>
internal sealed record TransferRoute(StockWorld Source, StockWorld Target, DocumentRef Document)
{
    public static async Task<TransferRoute> CreateAsync(OtomasyonApiFactory factory, HttpClient? admin = null)
    {
        var source = await StockWorld.CreateAsync(factory, admin ?? await factory.SignedInAsAdministratorAsync(), true, "A-01", "A-02");
        return new TransferRoute(source, await StockWorld.CreateAsync(factory, source.Admin, true, "B-01"), new DocumentRef(DocumentKind.Transfer, Guid.NewGuid()));
    }

    public PostingRequest Picking(Guid productId, decimal quantity) => new(
        MovementKind.Pick,
        [new PostingLine(productId, quantity, From: new StockSource(BinId: Source.Bin("A-01").Id), To: new StockTarget(Source.Area(BinKind.Outgoing).Id, Document: Document))],
        Document: Document);

    public PostingRequest Return(Guid productId, decimal quantity) => new(
        MovementKind.Unreserve,
        [new PostingLine(productId, quantity, From: new StockSource(Source.Branch.Id, Document: Document), To: new StockTarget(Source.Bin("A-01").Id))],
        Document: Document);

    /// <summary>A line of "Araç çıktı": out of Gidecekler, into Yoldaki of the same location.</summary>
    public PostingLine Departure(Guid productId, decimal quantity) => new(
        productId, quantity, From: new StockSource(Source.Branch.Id, Document: Document), To: new StockTarget(Source.Area(BinKind.InTransit).Id, Document: Document));

    public PostingRequest Dispatch(Guid productId, decimal quantity) => new(MovementKind.TransferDispatch, [Departure(productId, quantity)], Document: Document);

    /// <summary>A line of "Teslim al": out of the sender's Yoldaki, into the receiver's Gelenler.</summary>
    public PostingLine Arrival(Guid productId, decimal quantity) => new(
        productId, quantity, From: new StockSource(Source.Branch.Id, Document: Document), To: new StockTarget(Target.Area(BinKind.Incoming).Id));

    public PostingRequest Receipt(Guid productId, decimal quantity) => new(MovementKind.TransferReceipt, [Arrival(productId, quantity)], Document: Document);

    /// <summary>Picks goods into Gidecekler, received on A-01 first when asked.</summary>
    public async Task<PostedMovement> PickedAsync(Guid productId, decimal quantity, bool receive = false)
    {
        if (receive)
        {
            await Source.ReceiveAsync(productId, "A-01", quantity);
        }

        return await Source.PostedAsync(Picking(productId, quantity));
    }

    public Task<PostedMovement> SentAsync(Guid productId, decimal quantity) => Source.PostedAsync(Dispatch(productId, quantity));

    public Task<PostedMovement> ReceivedAsync(Guid productId, decimal quantity) => Source.PostedAsync(Receipt(productId, quantity));

    /// <summary>Goods received, picked and sent: they lie in Yoldaki.</summary>
    public async Task OnTheWayAsync(Guid productId, decimal quantity)
    {
        await PickedAsync(productId, quantity, receive: true);
        await SentAsync(productId, quantity);
    }

    /// <summary>What the sending location has of the product in this kind of place.</summary>
    public async Task<decimal> AtSourceAsync(Guid productId, BinKind kind) =>
        (await Source.QuantsAsync(productId)).Where(q => q.BranchId == Source.Branch.Id && q.BinKind == kind).Sum(q => q.Quantity);

    /// <summary>What lies in Gelenler of the receiving location.</summary>
    public async Task<decimal> AtTargetAsync(Guid productId) => await Target.QuantityAsync(productId, BinAreas.IncomingCode);
}
