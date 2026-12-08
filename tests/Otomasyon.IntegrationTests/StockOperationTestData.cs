using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Calls of the stock operation endpoints (issue 11) and reading their answers.</summary>
internal static class StockOperationTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static string NewKey() => Guid.NewGuid().ToString("N");

    public static Task<HttpResponseMessage> OperateAsync(this HttpClient client, string url, object body) =>
        client.PostAsJsonAsync("/api" + url, body, Ct);

    /// <summary>Posts an operation and fails the test unless it was written.</summary>
    public static async Task<StockOperationResult> OperatedAsync(this HttpClient client, string url, object body)
    {
        using var response = await client.OperateAsync(url, body);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<StockOperationResult>(text, JsonSerializerOptions.Web)!;
    }

    /// <summary>The one field a 400 names, with its message.</summary>
    public static async Task<(string Field, string Message)> FieldErrorAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.BadRequest, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var error = Assert.Single(document.RootElement.GetProperty("errors").EnumerateObject());
        return (error.Name, error.Value[0].GetString()!);
    }

    /// <summary>The body of a problem answer (403, 404, 409).</summary>
    public static async Task<JsonElement> ProblemAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        return JsonDocument.Parse(text).RootElement.Clone();
    }

    /// <summary>The active reason of a scope with this name.</summary>
    public static async Task<StockReasonInfo> ReasonAsync(this HttpClient client, StockReasonScope scope, string name)
    {
        var reasons = await client.GetFromJsonAsync<List<StockReasonInfo>>($"/api/stock/reasons?scope={scope}", Ct);
        return reasons!.Single(r => r.Name == name);
    }

    /// <summary>A user holding these permissions personally, with İşlem (or the given) access at the world's location.</summary>
    public static async Task<HttpClient> OperatorAsync(
        this StockWorld world, string[] permissions, BranchAccessLevel level = BranchAccessLevel.Operate)
    {
        var name = "islem." + Guid.NewGuid().ToString("N")[..8];
        var (_, client) = await InventoryTestData.UserAsync(world.Factory, world.Admin, name, permissions, new UserBranchAccessEntry(world.Branch.Id, level));
        return client;
    }

    /// <summary>A reservation form at the world's location, for the customer, open for the default week.</summary>
    public static CreateReservationRequest Reservation(StockWorld world, Guid customerId, params OperationLine[] lines) =>
        new(NewKey(), world.Branch.Id, customerId, null, null, lines);

    public static Task<HttpResponseMessage> ReserveAsync(this HttpClient client, CreateReservationRequest request) =>
        client.PostAsJsonAsync("/api/reservations", request, Ct);

    /// <summary>Opens a reservation and fails the test unless it was written (201) or answered again (200).</summary>
    public static async Task<ReservationOperationResult> ReservedAsync(this HttpClient client, CreateReservationRequest request)
    {
        using var response = await client.ReserveAsync(request);
        return await ReservationResultAsync(response);
    }

    /// <summary>The answer of a reservation operation; fails the test unless it succeeded.</summary>
    public static async Task<ReservationOperationResult> ReservationResultAsync(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<ReservationOperationResult>(text, JsonSerializerOptions.Web)!;
    }

    public static async Task<ReservationDetail> ReservationAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<ReservationDetail>($"/api/reservations/{id}", Ct))!;
}
