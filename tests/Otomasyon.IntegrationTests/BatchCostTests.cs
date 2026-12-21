using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Costs;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A batch's purchase price after the fact (T2-01, K10, K11; owner ruling S2): an empty price is filled once with the cost
/// permission, only the change permission (the administrator) changes it again, every write keeps who, when and the old
/// value, the batch and the ledger never change, and the reports read the price that stands.
/// </summary>
public sealed class BatchCostTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private Task<StockWorld> WorldAsync() => StockWorld.CreateAsync(factory, true, "AA01");

    private static string Url(Guid batchId) => $"/api/stock/batches/{batchId}/cost";

    private static Task<HttpResponseMessage> WriteAsync(HttpClient client, Guid batchId, decimal? cost, int sequence, string? currency = null, decimal? rate = null) =>
        client.PostAsJsonAsync(Url(batchId), new SetBatchCostRequest(cost, currency, rate, sequence), Ct);

    private static async Task<BatchCostDetail> ReadAsync(HttpClient client, Guid batchId) =>
        (await client.GetFromJsonAsync<BatchCostDetail>(Url(batchId), Ct))!;

    private static async Task<BatchCostDetail> WrittenAsync(HttpClient client, Guid batchId, decimal? cost, int sequence, string? currency = null, decimal? rate = null)
    {
        using var response = await WriteAsync(client, batchId, cost, sequence, currency, rate);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
        return System.Text.Json.JsonSerializer.Deserialize<BatchCostDetail>(text, System.Text.Json.JsonSerializerOptions.Web)!;
    }

    [Fact]
    public async Task The_receipt_page_shows_the_batch_price_that_stands_after_the_control()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(product.Id, 4, 4, 0));
        var controlled = await world.Admin.ControlledAsync(receipt);
        var batchId = Assert.Single(controlled.Lines).BatchId!.Value;
        var clerk = await world.OperatorAsync([InventoryPermissions.ReceivingView]);

        await WrittenAsync(world.Admin, batchId, 12.5m, 0);
        await WrittenAsync(world.Admin, batchId, 13m, 1, "USD", 34m);
        var shown = Assert.Single((await world.Admin.ReceiptAsync(receipt.Id)).Lines);
        var hidden = Assert.Single((await clerk.ReceiptAsync(receipt.Id)).Lines);

        Assert.Null(controlled.Lines[0].UnitPrice);
        Assert.Equal((13m, "USD", 34m), (shown.UnitPrice!.Value, shown.Currency, shown.Rate!.Value));
        Assert.Equal((null, null, null), (hidden.UnitPrice, hidden.Currency, hidden.Rate));
    }

    [Fact]
    public async Task An_empty_price_is_filled_once_and_then_only_the_administrator_changes_it()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var received = await world.ReceiveAsync(product.Id, "AA01", 4);
        var batchId = received.Lines[0].BatchId;
        var clerk = await world.OperatorAsync([InventoryPermissions.CostView]);

        var empty = await ReadAsync(clerk, batchId);
        var filled = await WrittenAsync(clerk, batchId, 12.5m, empty.Sequence);
        using var again = await WriteAsync(clerk, batchId, 13m, filled.Sequence);
        var changed = await WrittenAsync(world.Admin, batchId, 11m, filled.Sequence, "USD", 34.5m);

        Assert.Equal((null, 0, true), (empty.UnitCost, empty.Sequence, empty.CanWrite));
        Assert.Equal((12.5m, "TRY", 1, false), (filled.UnitCost!.Value, filled.Currency, filled.Sequence, filled.CanWrite));
        Assert.Equal(HttpStatusCode.Forbidden, again.StatusCode);
        Assert.Equal((11m, "USD", 34.5m, 2, true), (changed.UnitCost!.Value, changed.Currency, changed.Rate, changed.Sequence, changed.CanWrite));
    }

    [Fact]
    public async Task Every_write_keeps_who_when_and_the_old_value()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var received = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 3, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(10m))]));
        var batchId = received.Lines[0].BatchId;
        var before = DateTimeOffset.UtcNow.AddMinutes(-1);

        await WrittenAsync(world.Admin, batchId, 9m, 0);
        var detail = await WrittenAsync(world.Admin, batchId, 0m, 1);

        Assert.Equal(0m, detail.UnitCost);
        Assert.Equal(2, detail.History.Count);
        var first = detail.History.Single(h => h.Sequence == 1);
        var second = detail.History.Single(h => h.Sequence == 2);
        Assert.Equal((9m, (decimal?)10m, "TRY", (Guid?)world.AdminId), (first.UnitCost, first.PreviousUnitCost, first.PreviousCurrency, first.CreatedBy));
        Assert.Equal((0m, (decimal?)9m), (second.UnitCost, second.PreviousUnitCost));
        Assert.True(first.CreatedAt > before);
        Assert.False(string.IsNullOrEmpty(first.CreatedByName));
    }

    [Fact]
    public async Task The_batch_and_the_ledger_stay_as_they_were_and_corrections_are_only_added()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var received = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 3, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(10m))]));
        var batchId = received.Lines[0].BatchId;

        await WrittenAsync(world.Admin, batchId, 9m, 0);

        Assert.Equal(10m, (await world.BatchAsync(batchId)).UnitCost);
        Assert.Equal(10m, Assert.Single((await world.MovementAsync(received.MovementId)).Lines).UnitPrice);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("UPDATE inventory.BatchCostCorrections SET UnitCost = 1", Ct));
        await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("DELETE FROM inventory.BatchCostCorrections", Ct));
        var stored = await db.BatchCostCorrections.SingleAsync(c => c.BatchId == batchId, Ct);
        stored.UnitCost = 1m;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task Two_writes_from_the_same_price_end_in_one_change_and_one_conflict()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var batchId = (await world.ReceiveAsync(product.Id, "AA01", 2)).Lines[0].BatchId;
        var other = await factory.SignedInAsAdministratorAsync();

        var answers = await StartLine.RunAsync(2, async i =>
        {
            using var response = await WriteAsync(i == 0 ? world.Admin : other, batchId, 10m + i, 0);
            return response.StatusCode;
        });
        using var stale = await WriteAsync(world.Admin, batchId, 20m, 0);

        Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], answers.Order());
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        Assert.Equal(1, (await ReadAsync(world.Admin, batchId)).Sequence);
    }

    [Fact]
    public async Task A_price_is_never_emptied_and_follows_the_currency_rules()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var batchId = (await world.ReceiveAsync(product.Id, "AA01", 2)).Lines[0].BatchId;

        using var empty = await WriteAsync(world.Admin, batchId, null, 0);
        using var negative = await WriteAsync(world.Admin, batchId, -1m, 0);
        using var currency = await WriteAsync(world.Admin, batchId, 1m, 0, "XXX");

        Assert.Equal("unitCost", (await StockOperationTestData.FieldErrorAsync(empty)).Field);
        Assert.Equal("unitCost", (await StockOperationTestData.FieldErrorAsync(negative)).Field);
        Assert.Equal("currency", (await StockOperationTestData.FieldErrorAsync(currency)).Field);
    }

    [Fact]
    public async Task Writing_needs_the_cost_permission_and_operate_access_where_the_batch_came_in()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var batchId = (await world.ReceiveAsync(product.Id, "AA01", 2)).Lines[0].BatchId;
        var noCost = await world.OperatorAsync([InventoryPermissions.StockView]);
        var looker = await world.OperatorAsync([InventoryPermissions.CostView], BranchAccessLevel.View);
        var (_, stranger) = await InventoryTestData.UserAsync(factory, world.Admin, "yabanci." + Guid.NewGuid().ToString("N")[..6], [InventoryPermissions.CostView]);

        using var noCostRead = await noCost.GetAsync(Url(batchId), Ct);
        using var lookerWrite = await WriteAsync(looker, batchId, 5m, 0);
        using var strangerRead = await stranger.GetAsync(Url(batchId), Ct);
        using var missing = await world.Admin.GetAsync(Url(Guid.NewGuid()), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, noCostRead.StatusCode);
        Assert.False((await ReadAsync(looker, batchId)).CanWrite);
        Assert.Equal(HttpStatusCode.Forbidden, lookerWrite.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, strangerRead.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Opening_and_quick_entry_batches_take_a_price_the_same_way()
    {
        var world = await WorldAsync();
        var product = await world.GreaseAsync();
        var opening = await world.OpeningAsync(product.Id, "AA01", 1);
        var entry = await world.ReceiveAsync(product.Id, "AA01", 2);

        var opened = await WrittenAsync(world.Admin, opening.Lines[0].BatchId, 3m, 0);
        var entered = await WrittenAsync(world.Admin, entry.Lines[0].BatchId, 4m, 0);

        Assert.Equal((3m, 4m), (opened.UnitCost!.Value, entered.UnitCost!.Value));
    }

    [Fact]
    public async Task New_goods_at_the_old_price_do_not_join_a_corrected_batch()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var date = new DateOnly(2026, 10, 5);
        PostingRequest Entry() => new(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(date), Price: new LinePrice(10m))]);
        var first = await world.PostedAsync(Entry());
        await WrittenAsync(world.Admin, first.Lines[0].BatchId, 12m, 0);

        var second = await world.PostedAsync(Entry());
        var third = await world.PostedAsync(Entry());

        Assert.NotEqual(first.Lines[0].BatchId, second.Lines[0].BatchId);
        Assert.Equal(second.Lines[0].BatchId, third.Lines[0].BatchId);
        Assert.Equal(10m, (await ReadAsync(world.Admin, second.Lines[0].BatchId)).UnitCost);
        Assert.Equal(12m, (await ReadAsync(world.Admin, first.Lines[0].BatchId)).UnitCost);
    }

    [Fact]
    public async Task The_reports_read_the_price_that_stands()
    {
        var world = await WorldAsync();
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 2, box.Id, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(120m))]));
        var sale = await world.SellAsync(product.Id, "AA01", 4, customer.Id, 25m);
        var batchId = receipt.Lines[0].BatchId;

        await WrittenAsync(world.Admin, batchId, 11m, 0);

        var balance = Assert.Single((await world.Admin.StockBalancesAsync($"?productId={product.Id}")).Items);
        Assert.Equal((new ReportPrice(11m, "TRY", null), batchId), (balance.UnitCost, balance.BatchId));
        var lines = (await world.Admin.MovementLinesAsync($"?productId={product.Id}")).Items;
        var bought = lines.Single(l => l.MovementId == receipt.MovementId);
        var sold = lines.Single(l => l.MovementId == sale.MovementId);
        Assert.Equal((new ReportPrice(132m, "TRY", null), new ReportPrice(11m, "TRY", null), batchId), (bought.PurchasePrice, bought.UnitCost, bought.BatchId));
        Assert.Equal((new ReportPrice(25m, "TRY", null), new ReportPrice(11m, "TRY", null)), (sold.SalePrice, sold.UnitCost));
    }
}
