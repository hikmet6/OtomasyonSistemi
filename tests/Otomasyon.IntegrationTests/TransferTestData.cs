using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two locations and one transfer between them (T2-06), for the tests that post straight to the engine: a movement needs only
/// the document's reference, made up until <see cref="For"/> names a transfer that was opened. The sender has the shelves A-01
/// and A-02, the receiver B-01.
/// </summary>
internal sealed record TransferRoute(StockWorld Source, StockWorld Target, DocumentRef Document)
{
    public static async Task<TransferRoute> CreateAsync(OtomasyonApiFactory factory, HttpClient? admin = null)
    {
        var source = await StockWorld.CreateAsync(factory, admin ?? await factory.SignedInAsAdministratorAsync(), true, "A-01", "A-02");
        return new TransferRoute(source, await StockWorld.CreateAsync(factory, source.Admin, true, "B-01"), new DocumentRef(DocumentKind.Transfer, Guid.NewGuid()));
    }

    /// <summary>The same two locations with the goods under this transfer.</summary>
    public TransferRoute For(TransferDetail transfer) => this with { Document = new DocumentRef(DocumentKind.Transfer, transfer.Header.Id) };

    /// <summary>A form for a transfer from here to there.</summary>
    public OpenTransferRequest Form(params TransferProduct[] lines) =>
        new(StockOperationTestData.NewKey(), Source.Branch.Id, Target.Branch.Id, lines);

    /// <summary>Opens a transfer and fails the test unless it was written.</summary>
    public async Task<TransferDetail> OpenedAsync(params TransferProduct[] lines)
    {
        using var response = await Source.Admin.OpenTransferAsync(Form(lines));
        return await PickingTestData.ReadAsync<TransferDetail>(response);
    }

    /// <summary>The transfer as the administrator reads it.</summary>
    public Task<TransferDetail> ReadAsync() => Source.Admin.TransferAsync(Document.Id);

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

/// <summary>Calls of the transfer endpoints (T2-06).</summary>
internal static class TransferCalls
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> OpenTransferAsync(this HttpClient client, OpenTransferRequest form) =>
        client.PostAsJsonAsync("/api/transfers", form, Ct);

    /// <summary>"Depoya gönder".</summary>
    public static Task<HttpResponseMessage> SendIncomingAsync(this HttpClient client, SendIncomingRequest form) =>
        client.PostAsJsonAsync("/api/transfers/from-incoming", form, Ct);

    public static async Task<TransferPage> TransfersAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<TransferPage>("/api/transfers?" + query, Ct))!;

    public static async Task<TransferSummary> TransferSummaryAsync(this HttpClient client, Guid? branchId = null) =>
        (await client.GetFromJsonAsync<TransferSummary>("/api/transfers/summary" + (branchId is { } branch ? $"?branchId={branch}" : string.Empty), Ct))!;

    public static async Task<TransferDetail> TransferAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<TransferDetail>($"/api/transfers/{id}", Ct))!;

    public static Task<HttpResponseMessage> OpenTransferListAsync(this HttpClient client, Guid transferId, string? key = null) =>
        client.PostAsJsonAsync("/api/picking", new OpenPickListRequest(key ?? StockOperationTestData.NewKey(), TransferId: transferId), Ct);

    /// <summary>Opens a pick list for a transfer and fails the test unless it was written.</summary>
    public static async Task<PickListDetail> TransferListOpenedAsync(this HttpClient client, Guid transferId, string? key = null)
    {
        using var response = await client.OpenTransferListAsync(transferId, key);
        return await PickingTestData.ReadAsync<PickListDetail>(response);
    }

    public static Task<HttpResponseMessage> DispatchTransferAsync(this HttpClient client, Guid id, DispatchTransferRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/dispatch", form, Ct);

    public static Task<HttpResponseMessage> ReceiveTransferAsync(this HttpClient client, Guid id, ReceiveTransferRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/receive", form, Ct);

    /// <summary>What the screen sends for "Araç çıktı": everything the transfer has in Gidecekler.</summary>
    public static DispatchTransferRequest Departure(this TransferDetail transfer) => new(
        StockOperationTestData.NewKey(),
        [.. transfer.Goods.Where(g => g.InOutgoing > 0).Select(g => new TransferGoodsLine(g.ProductId, g.ConditionId, g.InOutgoing!.Value))]);

    /// <summary>What the screen sends after "Hepsi geldi": everything that is on the way.</summary>
    public static ReceiveTransferRequest Arrival(this TransferDetail transfer) => new(
        StockOperationTestData.NewKey(),
        [.. transfer.Goods.Where(g => g.OnTheWay > 0).Select(g => new TransferGoodsLine(g.ProductId, g.ConditionId, g.OnTheWay))]);

    /// <summary>"Araç çıktı" with all that waits; fails the test unless it was written.</summary>
    public static async Task<TransferOperationResult> DispatchedAsync(this HttpClient client, Guid id)
    {
        using var response = await client.DispatchTransferAsync(id, (await client.TransferAsync(id)).Departure());
        return await PickingTestData.ReadAsync<TransferOperationResult>(response);
    }

    /// <summary>"Teslim al" with these lines, or all that is on the way; fails the test unless it was written.</summary>
    public static async Task<TransferOperationResult> TakenOverAsync(this HttpClient client, Guid id, params TransferGoodsLine[] lines)
    {
        var form = (await client.TransferAsync(id)).Arrival();
        using var response = await client.ReceiveTransferAsync(id, lines.Length == 0 ? form : form with { Lines = lines });
        return await PickingTestData.ReadAsync<TransferOperationResult>(response);
    }

    public static Task<HttpResponseMessage> ReturnTransferAsync(this HttpClient client, Guid id, ReturnTransferRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/return", form, Ct);

    /// <summary>"Gönderende kalmış".</summary>
    public static Task<HttpResponseMessage> KeepTransferAsync(this HttpClient client, Guid id, KeepTransferRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/keep", form, Ct);

    /// <summary>"Kayıp".</summary>
    public static Task<HttpResponseMessage> LoseTransferAsync(this HttpClient client, Guid id, LoseTransferRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/lose", form, Ct);

    /// <summary>"Fazla mal bildir", "Sevke ekle" and "Reddet".</summary>
    public static Task<HttpResponseMessage> ReportSurplusAsync(this HttpClient client, Guid id, ReportSurplusRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/surpluses", form, Ct);

    public static Task<HttpResponseMessage> AddSurplusAsync(this HttpClient client, Guid id, Guid surplusId, AddSurplusRequest form) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/surpluses/{surplusId}/add", form, Ct);

    public static Task<HttpResponseMessage> RejectSurplusAsync(this HttpClient client, Guid id, Guid surplusId, string? reason) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/surpluses/{surplusId}/reject", new RejectSurplusRequest(reason), Ct);

    public static Task<HttpResponseMessage> CancelTransferAsync(this HttpClient client, Guid id, string? reason) =>
        client.PostAsJsonAsync($"/api/transfers/{id}/cancel", new CancelTransferRequest(reason), Ct);
}
