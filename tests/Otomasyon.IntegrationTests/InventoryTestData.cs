using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Locations, bins and users with location access for the bin tests.</summary>
internal static class InventoryTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static async Task<BranchInfo> CreateBranchAsync(HttpClient admin, string code, bool hasReservedArea = false, string? name = null)
    {
        using var response = await admin.PostAsJsonAsync(
            "/api/branches", new CreateBranchRequest(code, name ?? code, BranchType.Warehouse, HasReservedArea: hasReservedArea), Ct);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BranchInfo>(Ct))!;
    }

    public static Task<HttpResponseMessage> PostBinAsync(HttpClient client, Guid branchId, string code, string? note = null) =>
        client.PostAsJsonAsync($"/api/branches/{branchId}/bins", new CreateBinRequest(code, note), Ct);

    public static async Task<BinInfo> CreateBinAsync(HttpClient client, Guid branchId, string code, string? note = null)
    {
        using var response = await PostBinAsync(client, branchId, code, note);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<BinInfo>(Ct))!;
    }

    public static async Task<List<BinInfo>> ListAsync(HttpClient client, Guid branchId, string query = "")
    {
        using var response = await client.GetAsync($"/api/branches/{branchId}/bins{query}", Ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<List<BinInfo>>(Ct))!;
    }

    public static async Task<List<string>> ShelfCodesAsync(HttpClient client, Guid branchId, string query = "") =>
        [.. (await ListAsync(client, branchId, query)).Where(b => b.Kind == BinKind.Shelf).Select(b => b.Code)];

    public static Task<HttpResponseMessage> PutBinAsync(HttpClient client, Guid binId, string code, string? note, bool isActive) =>
        client.PutAsJsonAsync($"/api/bins/{binId}", new UpdateBinRequest(code, note, isActive), Ct);

    /// <summary>A user holding the given permissions personally and the given access at each location.</summary>
    public static async Task<(UserSummary User, HttpClient Client)> UserAsync(
        OtomasyonApiFactory factory, HttpClient admin, string userName, string[] permissions, params UserBranchAccessEntry[] access)
    {
        var (user, client) = await factory.SignedInWithAsync(admin, userName, permissions);
        using var set = await admin.PutAsJsonAsync($"/api/users/{user.Id}/branch-access", new SetUserBranchAccessRequest(access), Ct);
        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        return (user, client);
    }
}
