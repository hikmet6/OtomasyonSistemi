using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>Distribution lists (T2-09, K7) for the tests.</summary>
internal static class DistributionListTestData
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    public static Task<HttpResponseMessage> DistributeAsync(this HttpClient client, CreateDistributionListRequest request) =>
        client.PostAsJsonAsync("/api/distribution-lists", request, Ct);

    /// <summary>A list of these orders; fails the test unless it was made.</summary>
    public static async Task<DistributionListDetail> DistributedAsync(this StockWorld world, params Guid[] orders)
    {
        using var response = await world.Admin.DistributeAsync(new CreateDistributionListRequest(Key, world.Branch.Id, orders));
        return await PickingTestData.ReadAsync<DistributionListDetail>(response);
    }

    public static async Task<DistributionListDetail> ListAsync(this StockWorld world, Guid id) =>
        (await world.Admin.GetFromJsonAsync<DistributionListDetail>($"/api/distribution-lists/{id}", Ct))!;

    public static async Task<DistributionListPage> ListsAsync(this HttpClient client, string query) =>
        (await client.GetFromJsonAsync<DistributionListPage>("/api/distribution-lists?" + query, Ct))!;

    public static Task<HttpResponseMessage> CloseListAsync(this HttpClient client, Guid id) =>
        client.PostAsync($"/api/distribution-lists/{id}/close", null, Ct);

    public static async Task<DistributionListDetail> ListClosedAsync(this StockWorld world, Guid id)
    {
        using var response = await world.Admin.CloseListAsync(id);
        return await PickingTestData.ReadAsync<DistributionListDetail>(response);
    }

    /// <summary>"Teslim et" of a quantity of one product, or of all that is ready.</summary>
    public static Task<OrderOperationResult> DeliveredAsync(this StockWorld world, Guid order, Guid? product = null, decimal quantity = 0) =>
        world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(Key, product is { } one ? [new DeliverLine(one, quantity)] : null));

    /// <summary>"Seçilenleri teslim et" of one order: a delivery that names its list.</summary>
    public static Task<HttpResponseMessage> DeliverFromAsync(this StockWorld world, Guid list, Guid order, params DeliverLine[] lines) =>
        world.Admin.PostAsJsonAsync($"/api/orders/{order}/deliver", new DeliverOrderRequest(Key, lines) { DistributionListId = list }, Ct);

    /// <summary>What the list says of an order: its state, and of the product what it has, what was delivered and what may be now.</summary>
    public static (DistributionState State, decimal Quantity, decimal Delivered, decimal Deliverable) Of(this DistributionListDetail list, Guid order, Guid product)
    {
        var entry = list.Orders.Single(o => o.OrderId == order);
        var goods = entry.Goods.Single(g => g.ProductId == product);
        return (entry.State, goods.Quantity, goods.Delivered, goods.Deliverable);
    }

    public static async Task<string?> RefusedAsync(HttpResponseMessage response, HttpStatusCode status)
    {
        var problem = await StockOperationTestData.ProblemAsync(response);
        Assert.True(response.StatusCode == status, $"{(int)response.StatusCode}: {problem}");
        return status == HttpStatusCode.BadRequest ? (await StockOperationTestData.FieldErrorAsync(response)).Message : problem.GetProperty("title").GetString();
    }

    /// <summary>
    /// Holds a row while requests run into it: <paramref name="lockRow"/> is the query that locks it, and the row is let go when so
    /// many requests of the database wait. Nothing is timed but the wait for them.
    /// </summary>
    public static Task<T[]> WhileHeldAsync<T>(this StockWorld world, FormattableString lockRow, params Func<Task<T>>[] requests) =>
        world.WhileHeldAsync(lockRow, _ => Task.CompletedTask, requests);

    /// <summary>The same, with a look at what the waiting requests hold themselves.</summary>
    public static async Task<T[]> WhileHeldAsync<T>(
        this StockWorld world, FormattableString lockRow, Func<InventoryDbContext, Task> look, params Func<Task<T>>[] requests) =>
        await world.WhileHeldAsync(lockRow, look, commits: false, requests);

    /// <summary>The same; <paramref name="commits"/> leaves behind what <paramref name="lockRow"/> wrote.</summary>
    public static async Task<T[]> WhileHeldAsync<T>(
        this StockWorld world, FormattableString lockRow, Func<InventoryDbContext, Task> look, bool commits, params Func<Task<T>>[] requests)
    {
        await using var scope = world.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Task<T>[] running;
        await using (var other = await db.Database.BeginTransactionAsync(Ct))
        {
            await db.Database.SqlQuery<Guid>(lockRow).ToListAsync(Ct);
            running = [.. requests.Select(r => r())];
            var deadline = DateTime.UtcNow.AddSeconds(20);
            while (await db.Database.SqlQuery<int>(
                $"SELECT COUNT(*) AS [Value] FROM sys.dm_exec_requests WHERE database_id = DB_ID() AND blocking_session_id <> 0").SingleAsync(Ct) < requests.Length)
            {
                Assert.True(DateTime.UtcNow < deadline, "The requests never waited for the row.");
                await Task.Delay(50, Ct);
            }

            await look(db);
            await (commits ? other.CommitAsync(Ct) : other.RollbackAsync(Ct));
        }

        return await Task.WhenAll(running);
    }

    public static Task<int> CountAsync(this StockWorld world, string sql) => ReportingModuleTests.ScalarAsync(world.Factory, sql);
}
