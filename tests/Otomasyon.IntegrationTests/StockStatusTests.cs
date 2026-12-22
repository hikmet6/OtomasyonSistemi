using System.Net;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Stok Durumu (issue 15, step 5): the Liste's columns are the stock screens' (K6, checked against
/// <see cref="IStockAvailability"/>'s levels on thirty cards), its filters and exact total; the Ayrıntılı Liste's
/// batches, the purchase cost for <c>Cost.View</c> only (K2), the balances in Ayrılanlar without a document; location
/// access (K1), the permission and its channel.
/// </summary>
public sealed class StockStatusTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_columns_are_the_stock_screens_on_thirty_cards()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var cards = new List<ProductSummary>();
        for (var i = 0; i < 30; i++)
        {
            var card = await world.BearingAsync();
            cards.Add(card);
            await world.ReceiveAsync(card.Id, "AA01", i + 3, condition: world.Boxed);
            if (i % 2 == 0)
            {
                await world.ReceiveIncomingAsync(card.Id, (i % 5) + 1, world.Open);
            }

            if (i % 3 == 0)
            {
                await world.DamageAsync(card.Id, "AA01", 1);
            }

            if (i % 4 == 0)
            {
                await world.ReserveAsync(card.Id, "AA01", 2);
            }

            if (i % 5 == 0)
            {
                await world.ReceiveAsync(card.Id, "AA02", 2, condition: world.Open);
            }

            if (i == 29)
            {
                await world.SellAsync(card.Id, "AA01", i + 3);
            }
        }

        var report = await world.Admin.StockStatusAsync($"?branchId={world.Branch.Id}&categoryId={world.Bearings.Id}&take=200");
        IReadOnlyDictionary<Guid, ProductStockLevels> levels;
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            levels = await scope.ServiceProvider.GetRequiredService<StockAvailability>().LevelsAsync([.. cards.Select(c => c.Id)], [world.Branch.Id], Ct);
        }

        Assert.Equal(29, report.Total);
        Assert.Equal(cards.Take(29).Select(c => c.InternalCode).Order(StringComparer.Ordinal), report.Items.Select(r => r.InternalCode));
        foreach (var row in report.Items)
        {
            var level = Assert.Single(levels[row.ProductId].Branches);
            Assert.Equal(
                (level.Available - level.Incoming, level.Incoming, level.Available, level.Outgoing, level.Reserved, level.Damaged, level.InTransit),
                (row.Shelf, row.Incoming, row.Available, row.Outgoing, row.Reserved, row.Damaged, row.InTransit));
            Assert.Equal(level.AvailableByCondition.Select(c => (c.ConditionId, c.Name, c.Quantity)), row.AvailableByCondition.Select(c => (c.ConditionId, c.Name, c.Quantity)));
            Assert.Equal((world.Branch.Code, world.Piece.Name, world.Brand.Name), (row.BranchCode, row.BaseUnit, row.BrandName));
        }

        var first = report.Items.Single(r => r.ProductId == cards[0].Id);
        Assert.Equal((2m, 1m, 3m, 2m, 1m), (first.Shelf, first.Incoming, first.Available, first.Reserved, first.Damaged));
        Assert.Equal([("Açık", 3m)], first.AvailableByCondition.Select(c => (c.Name, c.Quantity)));
        Assert.Equal([("Açık", 3m), ("Kutulu", 13m)], report.Items.Single(r => r.ProductId == cards[10].Id).AvailableByCondition.Select(c => (c.Name, c.Quantity)).Order());
        Assert.DoesNotContain(report.Items, r => r.ProductId == cards[29].Id);
        Assert.Empty((await world.Admin.StockBalancesAsync($"?productId={cards[29].Id}")).Items);
        Assert.False(levels.ContainsKey(cards[29].Id));
    }

    [Fact]
    public async Task The_filters_narrow_the_list_and_the_total_counts_card_and_location_pairs()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var child = await world.Admin.PostAsync<CategorySummary>("/api/categories",
            new SaveCategoryRequest(CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), ParentId: world.Grease.Id));
        var grandchild = await world.Admin.PostAsync<CategorySummary>("/api/categories",
            new SaveCategoryRequest(CatalogTestData.NewName("Torun"), CatalogTestData.NewPrefix(), ParentId: child.Id));
        var brand = await world.Admin.CreateBrandAsync();
        var mark = Random.Shared.Next(100_000, 999_999);
        var top = await world.GreaseAsync();
        var deep = await world.Admin.CreateProductAsync(new SaveProductRequest(grandchild.Id, null, brand.Id, $"Z{mark}-77 ZZ", null, world.Piece.Id));
        var damagedOnly = await world.Admin.CreateProductAsync(new SaveProductRequest(child.Id, null, world.Brand.Id, "GRES-" + Guid.NewGuid().ToString("N")[..8], null, world.Piece.Id));
        await world.ReceiveAsync(top.Id, "AA01", 5);
        await other.ReceiveAsync(top.Id, "BB01", 6);
        await world.ReceiveAsync(deep.Id, "AA01", 7);
        await world.ReceiveAsync(damagedOnly.Id, "AA01", 1);
        await world.DamageAsync(damagedOnly.Id, "AA01", 1);

        async Task<IEnumerable<(Guid, Guid)>> KeysAsync(string query) =>
            (await world.Admin.StockStatusAsync("?take=200" + query)).Items.Select(r => (r.ProductId, r.BranchId));

        Assert.Equal([(deep.Id, world.Branch.Id), (damagedOnly.Id, world.Branch.Id)], (await KeysAsync($"&categoryId={child.Id}")).OrderBy(k => k.Item1 == deep.Id ? 0 : 1));
        Assert.Equal([(deep.Id, world.Branch.Id)], await KeysAsync($"&categoryId={grandchild.Id}"));
        Assert.Equal(3, (await world.Admin.StockStatusAsync($"?categoryId={world.Grease.Id}&branchId={world.Branch.Id}")).Total);
        Assert.Equal(2, (await KeysAsync($"&productId={top.Id}")).Count());
        Assert.Equal([(top.Id, other.Branch.Id)], await KeysAsync($"&productId={top.Id}&branchId={other.Branch.Id}"));
        Assert.Equal([(deep.Id, world.Branch.Id)], await KeysAsync($"&brandId={brand.Id}"));
        Assert.Equal([(deep.Id, world.Branch.Id)], await KeysAsync($"&q=z{mark}-77"));
        Assert.Equal([(deep.Id, world.Branch.Id)], await KeysAsync($"&q={deep.InternalCode.ToLowerInvariant()}"));
        Assert.Equal([(deep.Id, world.Branch.Id)], await KeysAsync($"&categoryId={child.Id}&onlyAvailable=true"));
        Assert.Equal(("q", "Aramak için en az 2 karakter yazın."), Field(await world.Admin.RefusedAsync("/reports/stock-status?q=z")));
        Assert.Equal("categoryId", (await world.Admin.RefusedAsync("/reports/stock-status?categoryId=x")).Field);
        Assert.Equal("take", (await world.Admin.RefusedAsync("/reports/stock-status?take=0")).Field);
    }

    [Fact]
    public async Task What_is_allocated_is_taken_off_Satilabilir_and_a_filter_on_the_balances_leaves_both_out()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var part = await world.GreaseAsync();
        var full = await world.GreaseAsync();
        await world.ReceiveAsync(part.Id, "AA01", 5);
        await world.ReceiveIncomingAsync(part.Id, 2);
        await world.ReceiveAsync(full.Id, "AA01", 3);
        await world.WriteOrderAsync(OrderPriority.Normal, null, (part.Id, 6, 6), (full.Id, 4, 3));
        var place = $"?branchId={world.Branch.Id}&categoryId={world.Grease.Id}";
        async Task<List<(Guid, decimal, decimal?, decimal?)>> RowsAsync(string query) =>
            [.. (await world.Admin.StockStatusAsync(place + query)).Items.OrderBy(r => r.ProductId == part.Id ? 0 : 1).Select(r => (r.ProductId, r.Shelf, r.Available, r.Allocated))];

        Assert.Equal([(part.Id, 5m, 1m, 6m), (full.Id, 3m, 0m, 3m)], await RowsAsync(string.Empty));
        Assert.Equal([(part.Id, 5m, 1m, 6m)], await RowsAsync("&onlyAvailable=true"));
        Assert.Equal([(part.Id, 5m, null, null), (full.Id, 3m, null, null)], await RowsAsync("&binKind=Shelf"));
        Assert.Equal([(part.Id, 5m, null, null)], await RowsAsync($"&binId={world.Bin("AA01").Id}&onlyAvailable=true"));
        Assert.Empty(await RowsAsync($"&binId={world.Bin("AA02").Id}&onlyAvailable=true"));
        Assert.Equal(1, (await world.Admin.StockStatusAsync(place + "&onlyAvailable=true")).Total);
    }

    [Fact]
    public async Task The_detailed_list_shows_batches_and_the_cost_only_to_its_holder()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(bearing.Id, 4, To: new StockTarget(world.Bin("AA02").Id, world.Boxed), Batch: world.Bought(new DateOnly(2026, 3, 4), "L-7"), Price: new LinePrice(12.5m))]));
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(bearing.Id, 3, To: new StockTarget(world.Bin("AA01").Id, world.Open), Batch: world.Bought(new DateOnly(2026, 5, 6)))]));
        await world.ReceiveIncomingAsync(bearing.Id, 1);
        var plain = await world.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);
        var cost = await world.OperatorAsync([InventoryPermissions.StockView, InventoryPermissions.CostView], BranchAccessLevel.View);

        var rows = (await cost.StockBalancesAsync($"?productId={bearing.Id}")).Items;
        var text = await plain.TextAsync($"/reports/stock-balances?productId={bearing.Id}");

        Assert.Equal(3, rows.Count);
        var boxed = rows.Single(r => r.BinCode == "AA02");
        Assert.Equal((new DateOnly(2026, 3, 4), "L-7", "Kutulu", 4m, "AA02"), (boxed.ReceiptDate!.Value, boxed.LotNo, boxed.Condition, boxed.Quantity, boxed.Place));
        Assert.Equal(new ReportPrice(12.5m, "TRY", null), boxed.UnitCost);
        Assert.Equal("Gelenler", rows.Single(r => r.BinKind == (int)BinKind.Incoming).Place);
        Assert.DoesNotContain("\"unitCost\"", text, StringComparison.Ordinal);
        Assert.DoesNotContain("\"currency\"", text, StringComparison.Ordinal);
        Assert.Equal(["AA02"], (await cost.StockBalancesAsync($"?productId={bearing.Id}&receiptTo=2026-04-01")).Items.Select(r => r.BinCode));
        Assert.Equal(["AA01"], (await cost.StockBalancesAsync($"?productId={bearing.Id}&conditionId={world.Open}&binKind=Shelf")).Items.Select(r => r.BinCode));
        Assert.Equal(["AA01"], (await cost.StockBalancesAsync($"?productId={bearing.Id}&binId={world.Bin("AA01").Id}")).Items.Select(r => r.BinCode));
        Assert.Equal(HttpStatusCode.BadRequest, (await cost.RefusedAsync("/reports/stock-balances?receiptFrom=2026-05-01&receiptTo=2026-04-01")).Status);
    }

    [Fact]
    public async Task A_balance_in_Ayrilanlar_without_a_document_is_found_with_documentless()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        var reservationId = Guid.NewGuid();
        await world.ReserveAsync(grease.Id, "AA01", 2, reservationId);
        await world.ReserveAsync(grease.Id, "AA01", 1);
        await using (var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon")))
        {
            await connection.OpenAsync(Ct);
            await using var command = connection.CreateCommand();
            command.CommandText = "UPDATE [inventory].[StockQuants] SET [DocumentKind] = 0, [DocumentId] = '00000000-0000-0000-0000-000000000000' WHERE [DocumentId] = @id";
            command.Parameters.AddWithValue("@id", reservationId);
            Assert.Equal(1, await command.ExecuteNonQueryAsync(Ct));
        }

        var orphan = Assert.Single((await world.Admin.StockBalancesAsync($"?productId={grease.Id}&documentless=true")).Items);
        var all = await world.Admin.StockBalancesAsync($"?productId={grease.Id}&binKind=Reserved");

        Assert.Equal(("Ayrılanlar", 2m, string.Empty), (orphan.Place, orphan.Quantity, orphan.Document));
        Assert.Equal(2, all.Total);
        Assert.StartsWith("Ayrılanlar ", all.Items.Single(r => r.Quantity == 1).Place, StringComparison.Ordinal);
        Assert.StartsWith("Ayırma · ", all.Items.Single(r => r.Quantity == 1).Document, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stock_reports_keep_to_the_users_locations_and_need_their_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 2);
        await other.ReceiveAsync(grease.Id, "BB01", 3);
        var reader = await world.OperatorAsync([InventoryPermissions.StockView], BranchAccessLevel.View);
        var nobody = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        var phone = await world.PhoneOnlyAsync(InventoryPermissions.StockView);

        Assert.Equal([world.Branch.Id], (await reader.StockStatusAsync($"?productId={grease.Id}")).Items.Select(r => r.BranchId));
        Assert.Equal([world.Branch.Id], (await reader.StockBalancesAsync($"?productId={grease.Id}")).Items.Select(r => r.BranchId));
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.RefusedAsync($"/reports/stock-status?branchId={other.Branch.Id}")).Status);
        Assert.Equal(HttpStatusCode.Forbidden, (await reader.RefusedAsync($"/reports/stock-balances?branchId={other.Branch.Id}")).Status);
        foreach (var url in new[] { "/reports/stock-status", "/reports/stock-balances", $"/reports/bin-contents?branchId={world.Branch.Id}" })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await nobody.RefusedAsync(url)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await phone.RefusedAsync(url)).Status);
        }
    }

    private static (string?, string?) Field((HttpStatusCode Status, string? Field, string? Message) refused) => (refused.Field, refused.Message);
}
