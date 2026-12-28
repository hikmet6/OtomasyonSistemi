using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>Calls of the count endpoints (issue 12) and reading their answers.</summary>
internal static class CountTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>What a counter holds: see the counts, count.</summary>
    public static readonly string[] Counter = [InventoryPermissions.CountsView, InventoryPermissions.CountsPerform];

    /// <summary>What an approver holds besides: see the system's quantity, write the difference, the report.</summary>
    public static readonly string[] Approver =
        [InventoryPermissions.CountsView, InventoryPermissions.CountsPerform, InventoryPermissions.CountsApprove, InventoryPermissions.CountsDifferences];

    public static Task<HttpResponseMessage> StartCountAsync(this HttpClient client, Guid binId, string? key = null, string? note = null) =>
        client.PostAsJsonAsync("/api/counts", new StartCountRequest(key ?? StockOperationTestData.NewKey(), binId, note), Ct);

    /// <summary>Starts a count and fails the test unless it was opened (201) or answered again (200).</summary>
    public static async Task<CountDetail> StartedAsync(this HttpClient client, Guid binId, string? key = null, string? note = null)
    {
        using var response = await client.StartCountAsync(binId, key, note);
        return await ReadAsync<CountDetail>(response);
    }

    public static async Task<CountDetail> CountAsync(this HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<CountDetail>($"/api/counts/{id}", Ct))!;

    public static async Task<CountList> CountsAsync(this HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<CountList>("/api/counts" + query, Ct))!;

    public static async Task<UncountedBinList> UncountedAsync(this HttpClient client, Guid branchId, string query = "") =>
        (await client.GetFromJsonAsync<UncountedBinList>($"/api/counts/uncounted?branchId={branchId}{query}", Ct))!;

    public static async Task<CountSummary> CountSummaryAsync(this HttpClient client, Guid? branchId = null) =>
        (await client.GetFromJsonAsync<CountSummary>("/api/counts/summary" + (branchId is { } b ? $"?branchId={b}" : string.Empty), Ct))!;

    /// <summary>The open count tasks (T2-05).</summary>
    public static async Task<CountTaskList> CountTasksAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<CountTaskList>("/api/counts/tasks" + query, Ct))!;

    public static Task<HttpResponseMessage> AddCountLinesAsync(this HttpClient client, Guid id, params CountLineInput[] lines) =>
        client.PostAsJsonAsync($"/api/counts/{id}/lines", new AddCountLinesRequest(lines), Ct);

    /// <summary>Adds lines and fails the test unless they were written; the count as it stands after.</summary>
    public static async Task<CountDetail> CountedAsync(this HttpClient client, Guid id, params CountLineInput[] lines)
    {
        using var response = await client.AddCountLinesAsync(id, lines);
        return await ReadAsync<CountDetail>(response);
    }

    /// <summary>A line of a new pile: a new line id.</summary>
    public static CountLineInput Pile(Guid productId, decimal quantity, Guid? conditionId = null, Guid? unitId = null) =>
        new(Guid.NewGuid(), productId, quantity, unitId, conditionId);

    public static Task<HttpResponseMessage> SubmitCountAsync(this HttpClient client, Guid id, bool confirmEmpty = false) =>
        client.PostAsJsonAsync($"/api/counts/{id}/submit", new SubmitCountRequest(confirmEmpty), Ct);

    public static async Task<SubmitCountResult> SubmittedAsync(this HttpClient client, Guid id, bool confirmEmpty = false)
    {
        using var response = await client.SubmitCountAsync(id, confirmEmpty);
        return await ReadAsync<SubmitCountResult>(response);
    }

    public static async Task<CountReview> ReviewAsync(this HttpClient client, Guid id)
    {
        using var response = await client.GetAsync($"/api/counts/{id}/review", Ct);
        return await ReadAsync<CountReview>(response);
    }

    public static Task<HttpResponseMessage> ApproveCountAsync(this HttpClient client, Guid id, ApproveCountRequest request) =>
        client.PostAsJsonAsync($"/api/counts/{id}/approve", request, Ct);

    public static async Task<ApproveCountResult> ApprovedAsync(this HttpClient client, Guid id, ApproveCountRequest request)
    {
        using var response = await client.ApproveCountAsync(id, request);
        return await ReadAsync<ApproveCountResult>(response);
    }

    public static Task<HttpResponseMessage> ReturnCountAsync(this HttpClient client, Guid id, string note) =>
        client.PostAsJsonAsync($"/api/counts/{id}/return", new ReturnCountRequest(note), Ct);

    public static Task<HttpResponseMessage> CancelCountAsync(this HttpClient client, Guid id, string? note = null) =>
        client.PostAsJsonAsync($"/api/counts/{id}/cancel", new CancelCountRequest(note), Ct);

    /// <summary>
    /// Puts a count into a state straight in the database (the read tests of step 4 run before submit and approve exist):
    /// a closed one lets its shelf go, and <paramref name="reviewedAt"/> backdates its close.
    /// </summary>
    public static async Task SetCountStateAsync(this StockWorld world, Guid id, CountStatus status, DateTimeOffset? reviewedAt = null)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var at = reviewedAt ?? DateTimeOffset.UtcNow;
        await db.CountSessions.Where(c => c.Id == id).ExecuteUpdateAsync(set => set
            .SetProperty(c => c.Status, status)
            .SetProperty(c => c.ReviewedAt, status is CountStatus.Approved or CountStatus.Cancelled ? at : null), Ct);
        if (status is CountStatus.Approved or CountStatus.Cancelled)
        {
            await db.Bins.Where(b => b.CountLockId == id).ExecuteUpdateAsync(set => set.SetProperty(b => b.CountLockId, (Guid?)null), Ct);
        }
    }

    /// <summary>Moves a count's start back in time.</summary>
    public static async Task BackdateCountAsync(this StockWorld world, Guid id, TimeSpan by)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().CountSessions.Where(c => c.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(c => c.CreatedAt, c => c.CreatedAt.AddMinutes(-by.TotalMinutes)), Ct);
    }

    /// <summary>Counts a shelf with these lines and, when it differs, approves it with "Sayım farkı": the count and its approval.</summary>
    public static async Task<(CountDetail Count, ApproveCountResult? Approval)> CountedAndApprovedAsync(
        this StockWorld world, string binCode, params CountLineInput[] lines)
    {
        var count = await world.Admin.StartedAsync(world.Bin(binCode).Id);
        if (lines.Length > 0)
        {
            await world.Admin.CountedAsync(count.Header.Id, lines);
        }

        if ((await world.Admin.SubmittedAsync(count.Header.Id, confirmEmpty: lines.Length == 0)).Status == CountStatus.Approved)
        {
            return (count, null);
        }

        var review = await world.Admin.ReviewAsync(count.Header.Id);
        var reason = await world.Admin.ReasonAsync(StockReasonScope.CountDifference, "Sayım farkı");
        return (count, await world.Admin.ApprovedAsync(count.Header.Id, new ApproveCountRequest(StockOperationTestData.NewKey(), review.Stamp, reason.Id)));
    }

    /// <summary>The body of a successful answer; fails the test on any other status.</summary>
    public static async Task<T> ReadAsync<T>(HttpResponseMessage response)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.IsSuccessStatusCode, $"{(int)response.StatusCode}: {text}");
        return JsonSerializer.Deserialize<T>(text, JsonSerializerOptions.Web)!;
    }

    /// <summary>The status and the title of a problem answer.</summary>
    public static async Task<(HttpStatusCode Status, string? Title)> RefusedAsync(HttpResponseMessage response)
    {
        var problem = await StockOperationTestData.ProblemAsync(response);
        return (response.StatusCode, problem.TryGetProperty("title", out var title) ? title.GetString() : null);
    }
}
