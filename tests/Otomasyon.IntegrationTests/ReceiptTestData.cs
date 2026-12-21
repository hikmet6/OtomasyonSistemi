using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Goods receipt calls (T2-01) for the tests: open, lines, read, cancel.</summary>
internal static class ReceiptTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static OpenReceiptRequest Open(StockWorld world, string? key = null, DateOnly? arrival = null, Guid? supplierId = null, string? externalNo = null) =>
        new(key ?? StockOperationTestData.NewKey(), world.Branch.Id, supplierId ?? world.Supplier.Id, arrival, externalNo);

    public static Task<HttpResponseMessage> OpenReceiptAsync(this HttpClient client, OpenReceiptRequest request) =>
        client.PostAsJsonAsync("/api/receipts", request, Ct);

    public static async Task<ReceiptDetail> OpenedReceiptAsync(this HttpClient client, OpenReceiptRequest request)
    {
        using var response = await client.OpenReceiptAsync(request);
        return await ReadAsync(response);
    }

    public static Task<HttpResponseMessage> SaveLineAsync(this HttpClient client, Guid receiptId, Guid lineId, SaveReceiptLineRequest request) =>
        client.PutAsJsonAsync($"/api/receipts/{receiptId}/lines/{lineId}", request, Ct);

    public static async Task<ReceiptDetail> SavedLineAsync(this HttpClient client, Guid receiptId, Guid lineId, SaveReceiptLineRequest request)
    {
        using var response = await client.SaveLineAsync(receiptId, lineId, request);
        return await ReadAsync(response);
    }

    /// <summary>A line counted as it should be: the document quantity, all sound.</summary>
    public static SaveReceiptLineRequest Line(Guid productId, decimal document, decimal? sound = null, decimal? damaged = null, Guid? conditionId = null, string? lot = null, decimal? price = null) =>
        new(productId, document, conditionId, lot, sound, damaged, price);

    public static async Task<ReceiptDetail> ReceiptAsync(this HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/receipts/{id}", Ct);
        return await ReadAsync(response);
    }

    public static Task<HttpResponseMessage> CancelReceiptAsync(this HttpClient client, Guid id, CancelReceiptRequest request) =>
        client.PostAsJsonAsync($"/api/receipts/{id}/cancel", request, Ct);

    public static async Task<ReceiptDetail> ReadAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created, $"{(int)response.StatusCode}: {text}");
        return (await response.Content.ReadFromJsonAsync<ReceiptDetail>(Ct))!;
    }
}
