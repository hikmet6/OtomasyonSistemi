using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>Full counts (T2-10, K7) for the tests.</summary>
internal static class CountRoundTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public static Task<HttpResponseMessage> StartRoundAsync(this HttpClient client, Guid branchId, string? key = null, string? note = null) =>
        client.PostAsJsonAsync("/api/count-rounds", new StartCountRoundRequest(key ?? StockOperationTestData.NewKey(), branchId, note), Ct);

    /// <summary>Begins a full count of the world's location; fails the test unless it was begun.</summary>
    public static async Task<CountRoundDetail> RoundStartedAsync(this StockWorld world, string? note = null)
    {
        using var response = await world.Admin.StartRoundAsync(world.Branch.Id, note: note);
        return await CountTestData.ReadAsync<CountRoundDetail>(response);
    }

    public static async Task<CountRoundDetail> RoundAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<CountRoundDetail>($"/api/count-rounds/{id}", Ct))!;

    public static async Task<CountRoundPage> RoundsAsync(this HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<CountRoundPage>("/api/count-rounds" + query, Ct))!;

    public static Task<HttpResponseMessage> CloseRoundAsync(this HttpClient client, Guid id, int? confirmUncounted = null) =>
        client.PostAsJsonAsync($"/api/count-rounds/{id}/close", new CloseCountRoundRequest(confirmUncounted), Ct);

    /// <summary>Ends it, whatever was not counted.</summary>
    public static async Task<CountRoundDetail> RoundClosedAsync(this StockWorld world, Guid id, int? confirmUncounted = int.MaxValue)
    {
        using var response = await world.Admin.CloseRoundAsync(id, confirmUncounted);
        return await CountTestData.ReadAsync<CountRoundDetail>(response);
    }

    public static CountRoundPlace Place(this CountRoundDetail round, string code) => round.Places.Single(p => p.BinCode == code);

    public static CountRoundPlaceState StateOf(this CountRoundDetail round, string code) => round.Place(code).State;

    /// <summary>Counts a shelf and finishes; with a difference the count waits for approval.</summary>
    public static async Task<CountDetail> FinishedAsync(this HttpClient client, Guid binId, params CountLineInput[] lines)
    {
        var count = await client.StartedAsync(binId);
        if (lines.Length > 0)
        {
            await client.CountedAsync(count.Header.Id, lines);
        }

        await client.SubmittedAsync(count.Header.Id, confirmEmpty: lines.Length == 0);
        return count;
    }

    /// <summary>Approves a waiting count as it stands, with "Sayım farkı".</summary>
    public static async Task<ApproveCountResult> ApprovedAsItStandsAsync(this HttpClient client, Guid countId)
    {
        var review = await client.ReviewAsync(countId);
        var reason = await client.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        return await client.ApprovedAsync(countId, new ApproveCountRequest(StockOperationTestData.NewKey(), review.Stamp, reason.Id));
    }
}
