using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Calls of the putaway endpoints (T2-02) and the goods they start from.</summary>
internal static class PutawayTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Guid Incoming(this StockWorld world) => world.Area(BinKind.Incoming).Id;

    /// <summary>Goods into the world's Gelenler, as a quick entry (Alış girişi to Gelenler) writes them.</summary>
    public static Task<PostedMovement> ReceiveIntoIncomingAsync(
        this StockWorld world, Guid productId, decimal quantity, Guid? condition = null, DateOnly? date = null, DocumentRef source = default) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(productId, quantity, To: new StockTarget(world.Incoming(), condition), Batch: new NewBatch(date, null, world.Supplier.Id, source))]));

    public static OpenPutawayRequest Open(StockWorld world, params PutawayLineRequest[] lines) =>
        new(StockOperationTestData.NewKey(), world.Branch.Id, Lines: lines.Length == 0 ? null : lines);

    public static Task<HttpResponseMessage> OpenAsync(this HttpClient client, OpenPutawayRequest request) =>
        client.PostAsJsonAsync("/api/putaway", request, Ct);

    /// <summary>Opens a list and fails the test unless it was written (201) or answered again (200).</summary>
    public static async Task<PutawayDetail> OpenedAsync(this HttpClient client, OpenPutawayRequest request)
    {
        using var response = await client.OpenAsync(request);
        return await DetailAsync(response);
    }

    public static async Task<PutawayDetail> DetailAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<PutawayDetail>(text, JsonSerializerOptions.Web)!;
    }

    public static async Task<PutawayDetail> PutawayAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<PutawayDetail>($"/api/putaway/{id}", Ct))!;

    public static async Task<IncomingGoods> IncomingAsync(this HttpClient client, Guid branchId, DocumentRef? source = null) =>
        (await client.GetFromJsonAsync<IncomingGoods>(
            $"/api/putaway/incoming?branchId={branchId}" + (source is { } s ? $"&sourceKind={(int)s.Kind}&sourceId={s.Id}" : string.Empty), Ct))!;

    public static Task<HttpResponseMessage> CloseAsync(this HttpClient client, Guid id, string? reason) =>
        client.PostAsJsonAsync($"/api/putaway/{id}/close", new ClosePutawayRequest(reason), Ct);

    public static Task<HttpResponseMessage> ShelveAsync(this HttpClient client, Guid id, Guid lineId, Guid toBinId, decimal quantity, string? key = null, Guid? unitId = null) =>
        client.PostAsJsonAsync($"/api/putaway/{id}/lines/{lineId}/shelve", new ShelveRequest(key ?? StockOperationTestData.NewKey(), toBinId, quantity, unitId), Ct);

    /// <summary>Shelves and fails the test unless it was written.</summary>
    public static async Task<ShelveResult> ShelvedAsync(this HttpClient client, Guid id, Guid lineId, Guid toBinId, decimal quantity, string? key = null)
    {
        using var response = await client.ShelveAsync(id, lineId, toBinId, quantity, key);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<ShelveResult>(text, JsonSerializerOptions.Web)!;
    }

    public static async Task<PutawayListPage> ListAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<PutawayListPage>("/api/putaway?" + query, Ct))!;

    public static async Task<List<PutawayList>> RowsAsync(this StockWorld world)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().PutawayLists.AsNoTracking()
            .Where(l => l.BranchId == world.Branch.Id).ToListAsync(Ct);
    }

    /// <summary>A user holding these permissions personally, with İşlem (or the given) access at the world's location.</summary>
    public static Task<HttpClient> PutawayUserAsync(this StockWorld world, Modules.Identity.Contracts.BranchAccessLevel level, params string[] permissions) =>
        world.OperatorAsync(permissions, level);
}
