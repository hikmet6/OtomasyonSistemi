using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Calls of the report endpoints (issue 15) and the users and postings their tests need.</summary>
internal static class ReportTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<T> ReportAsync<T>(this HttpClient client, string url)
    {
        using var response = await client.GetAsync("/api" + url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {text}");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
    }

    public static Task<MovementList> MovementsAsync(this HttpClient client, string query = "") =>
        client.ReportAsync<MovementList>("/reports/movements" + query);

    public static Task<MovementLineList> MovementLinesAsync(this HttpClient client, string query = "") =>
        client.ReportAsync<MovementLineList>("/reports/movement-lines" + query);

    public static Task<MovementDetail> MovementAsync(this HttpClient client, Guid id, string query = "") =>
        client.ReportAsync<MovementDetail>($"/reports/movements/{id}" + query);

    public static Task<StockStatusList> StockStatusAsync(this HttpClient client, string query = "") =>
        client.ReportAsync<StockStatusList>("/reports/stock-status" + query);

    public static Task<StockBalanceList> StockBalancesAsync(this HttpClient client, string query = "") =>
        client.ReportAsync<StockBalanceList>("/reports/stock-balances" + query);

    public static Task<BinContentsReportList> BinContentsReportAsync(this HttpClient client, string query = "") =>
        client.ReportAsync<BinContentsReportList>("/reports/bin-contents" + query);

    /// <summary>The answer's text as it went over the wire, for the leak checks (K2).</summary>
    public static async Task<string> TextAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync("/api" + url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{url}: {(int)response.StatusCode} {text}");
        return text;
    }

    /// <summary>The status and the one field (400) or title (403, 404) of a refused report.</summary>
    public static async Task<(HttpStatusCode Status, string? Field, string? Message)> RefusedAsync(this HttpClient client, string url)
    {
        using var response = await client.GetAsync("/api" + url, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrEmpty(text))
        {
            return (response.StatusCode, null, null);
        }

        using var document = JsonDocument.Parse(text);
        if (document.RootElement.TryGetProperty("errors", out var errors))
        {
            var error = errors.EnumerateObject().Single();
            return (response.StatusCode, error.Name, error.Value[0].GetString());
        }

        return (response.StatusCode, null, document.RootElement.TryGetProperty("title", out var title) ? title.GetString() : null);
    }

    /// <summary>A user holding the permissions on the phone channel only (and the login everywhere), with View at the world's location.</summary>
    public static async Task<HttpClient> PhoneOnlyAsync(this StockWorld world, params string[] permissions)
    {
        var name = "telefon." + Guid.NewGuid().ToString("N")[..8];
        var (user, client) = await InventoryTestData.UserAsync(
            world.Factory, world.Admin, name, [], new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.View));
        using var grant = await world.Admin.PutAsJsonAsync($"/api/users/{user.Id}/permissions", new SetUserPermissionsRequest(
            [new(IdentityPermissions.Login, Channels.All, UserPermissionEffect.Grant),
             .. permissions.Select(key => new UserPermissionGrant(key, Channels.Phone, UserPermissionEffect.Grant))]), Ct);
        Assert.Equal(HttpStatusCode.NoContent, grant.StatusCode);
        return client;
    }

    /// <summary>An opening part of <paramref name="lines"/> lines of the card into the bin, tied to a new import.</summary>
    public static Task<PostedMovement> OpeningAsync(this StockWorld world, Guid productId, string binCode, int lines, Guid? importId = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [.. Enumerable.Range(0, lines).Select(_ => new PostingLine(productId, 1, To: new StockTarget(world.Bin(binCode).Id), Batch: new NewBatch(new DateOnly(2026, 1, 1))))],
            Document: new DocumentRef(DocumentKind.OpeningImport, importId ?? Guid.NewGuid())));

    /// <summary>A sale out of a bin, for a customer.</summary>
    public static Task<PostedMovement> SellAsync(this StockWorld world, Guid productId, string binCode, decimal quantity, Guid? customerId = null, decimal? price = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Sale,
            [new PostingLine(productId, quantity, From: new StockSource(null, world.Bin(binCode).Id), Price: price is { } p ? new LinePrice(p) : null)],
            PartyId: customerId));

    /// <summary>A move between two bins of the world.</summary>
    public static Task<PostedMovement> MoveAsync(this StockWorld world, Guid productId, string from, string to, decimal quantity) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Move,
            [new PostingLine(productId, quantity, From: new StockSource(null, world.Bin(from).Id), To: new StockTarget(world.Bin(to).Id))]));

    /// <summary>Goods into the location's Ayrılanlar under a reservation document (the engine only; no reservation row).</summary>
    public static Task<PostedMovement> ReserveAsync(this StockWorld world, Guid productId, string from, decimal quantity, Guid? documentId = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Reserve,
            [new PostingLine(productId, quantity, From: new StockSource(null, world.Bin(from).Id),
                To: new StockTarget(world.Area(BinKind.Reserved).Id, Document: new DocumentRef(DocumentKind.Reservation, documentId ?? Guid.NewGuid())))]));

    /// <summary>Goods from a shelf into the location's Hasarlı area.</summary>
    public static Task<PostedMovement> DamageAsync(this StockWorld world, Guid productId, string from, decimal quantity) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.MarkDamaged,
            [new PostingLine(productId, quantity, From: new StockSource(null, world.Bin(from).Id), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));

    /// <summary>Goods received into the location's Gelenler area.</summary>
    public static Task<PostedMovement> ReceiveIncomingAsync(this StockWorld world, Guid productId, decimal quantity, Guid? condition = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(productId, quantity, To: new StockTarget(world.Area(BinKind.Incoming).Id, condition), Batch: world.Bought())]));
}
