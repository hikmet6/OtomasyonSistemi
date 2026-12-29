using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Calls of the pick list endpoints (T2-04) and what the tests assert after them.</summary>
internal static class PickingTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    public static readonly string[] Picker = [PickListPermissions.View, PickListPermissions.Execute];

    public static Task<HttpResponseMessage> OpenPickListAsync(this HttpClient client, Guid orderId, string? key = null, string? note = null) =>
        client.PostAsJsonAsync("/api/picking", new OpenPickListRequest(key ?? Key, orderId, note), Ct);

    /// <summary>Opens a list and fails the test unless it was written (201) or answered again (200).</summary>
    public static async Task<PickListDetail> PickListOpenedAsync(this HttpClient client, Guid orderId, string? key = null)
    {
        using var response = await client.OpenPickListAsync(orderId, key);
        return await ReadAsync<PickListDetail>(response);
    }

    public static async Task<PickListDetail> PickListAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<PickListDetail>($"/api/picking/{id}", Ct))!;

    public static async Task<PickListPage> PickListsAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<PickListPage>("/api/picking?" + query, Ct))!;

    public static Task<HttpResponseMessage> PickAsync(this HttpClient client, Guid listId, PickRequest request) =>
        client.PostAsJsonAsync($"/api/picking/{listId}/pick", request, Ct);

    public static Task<HttpResponseMessage> PickAsync(this HttpClient client, Guid listId, params PickLineRequest[] lines) =>
        client.PickAsync(listId, new PickRequest(Key, lines));

    /// <summary>Picks and fails the test unless it was written.</summary>
    public static async Task<PickResult> PickedAsync(this HttpClient client, Guid listId, params PickLineRequest[] lines)
    {
        using var response = await client.PickAsync(listId, lines);
        return await ReadAsync<PickResult>(response);
    }

    public static Task<HttpResponseMessage> ClosePickListAsync(this HttpClient client, Guid id, string? reason) =>
        client.PostAsJsonAsync($"/api/picking/{id}/close", new ClosePickListRequest(reason), Ct);

    /// <summary>"Bulunamadı" (T2-05): a line's goods are not on a shelf, in the line's condition unless another is named.</summary>
    public static Task<HttpResponseMessage> MarkMissingAsync(this HttpClient client, Guid listId, PickListLineInfo line, Guid binId, string? key = null, Guid? conditionId = null) =>
        client.PostAsJsonAsync($"/api/picking/{listId}/misses", new MarkMissingRequest(key ?? Key, line.Id, binId, conditionId ?? line.ConditionId, line.BatchId), Ct);

    /// <summary>Marks a line and fails the test unless it was written; the list as it stands after.</summary>
    public static async Task<PickListDetail> MarkedMissingAsync(this HttpClient client, Guid listId, PickListLineInfo line, Guid binId, string? key = null)
    {
        using var response = await client.MarkMissingAsync(listId, line, binId, key);
        return await ReadAsync<PickListDetail>(response);
    }

    public static Task<HttpResponseMessage> WithdrawMissAsync(this HttpClient client, Guid listId, Guid missId) =>
        client.PostAsync($"/api/picking/{listId}/misses/{missId}/withdraw", null, Ct);

    public static async Task<PickListDetail> WithdrawnMissAsync(this HttpClient client, Guid listId, Guid missId)
    {
        using var response = await client.WithdrawMissAsync(listId, missId);
        return await ReadAsync<PickListDetail>(response);
    }

    /// <summary>An order over these lines with its open pick list.</summary>
    public static async Task<PickListDetail> ListedAsync(this StockWorld world, params (Guid ProductId, decimal Quantity)[] lines) =>
        await world.Admin.PickListOpenedAsync((await world.OrderedAsync(lines)).Header.Id);

    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
    }

    /// <summary>What the order has in an area now.</summary>
    public static async Task<decimal> InAreaAsync(this StockWorld world, Guid orderId, BinKind area) =>
        (await world.InventoryAsync(db => Task.FromResult(db.StockQuants.Where(q => q.DocumentId == orderId && q.BinKind == area).Sum(q => q.Quantity))));

    /// <summary>
    /// What every commit of T2-04 leaves: the allocation invariants, an order that got no more than it wants, and exactly one
    /// slip for each delivery and sale.
    /// </summary>
    public static Task AssertOrderHoldsAsync(this StockWorld world, Guid orderId, params Guid[] products) =>
        world.AssertOrderHoldsAsync(orderId, 0m, products);

    /// <summary>The same with <paramref name="putBack"/> of its goods over what it wants, or of a cancelled one, to be put back (T2-09).</summary>
    public static async Task AssertOrderHoldsAsync(this StockWorld world, Guid orderId, decimal putBack, params Guid[] products)
    {
        await world.AssertAllocationsAsync(products);
        var order = await world.Admin.ReservationAsync(orderId);
        Assert.All(order.Lines, l => Assert.True(l.Delivered <= l.Quantity, $"{l.Delivered} of {l.Quantity}"));
        var over = order.Lines.Sum(l => order.Header.CancelledAt is not null ? l.Remaining : Math.Max(0m, l.Delivered + l.Remaining - (l.Quantity ?? 0m)));
        Assert.Equal((putBack, putBack), (over, order.Lines.Sum(l => l.PutBack)));
        var unslipped = await world.InventoryAsync(db => Task.FromResult(
            db.StockMovements.Count(m => m.BranchId == world.Branch.Id && m.DocumentId == orderId && m.Kind == MovementKind.Deliver)
            - order.DeliveryNotes.Count));
        Assert.Equal(0, unslipped);
    }

    public static async Task<Guid> ReverseByApiAsync(this StockWorld world, Guid movementId)
    {
        var reason = (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        return (await ReadAsync<ReverseMovementResult>(response)).MovementId;
    }
}
