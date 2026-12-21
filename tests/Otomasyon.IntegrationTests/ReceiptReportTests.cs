using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The receipts in the reports (T2-01, K12, K15, K16): Stok Durumu's "Kontrolde" column (goods that came and wait for
/// their control, not for sale, a card with no stock included), the MK- code and link in the movement history, the
/// receipt lines, the discrepancy list and the pending-work summary, each with its Excel file and location access.
/// </summary>
public sealed class ReceiptReportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<List<string[]>> FileAsync(HttpClient client, string key, string query)
    {
        using var response = await client.GetAsync($"/api/excel/exports/{key}?{query}", Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{key}: {(int)response.StatusCode} {await response.Content.ReadAsStringAsync(Ct)}");
        return ExcelTestData.ReadSheet(await response.Content.ReadAsByteArrayAsync(Ct));
    }

    private static IEnumerable<string> Column(List<string[]> rows, string header)
    {
        var index = Array.IndexOf(rows[0], header);
        Assert.True(index >= 0, $"No column {header}: {string.Join(" | ", rows[0])}");
        return [.. rows.Skip(1).Select(r => r[index])];
    }

    [Fact]
    public async Task Goods_waiting_for_their_control_show_in_control_and_not_for_sale_a_card_without_stock_too()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var grease = await world.GreaseAsync();
        await world.ReceiveAsync(grease.Id, "AA01", 2);
        var receipt = await world.Admin.ReceiptWithAsync(world,
            ReceiptTestData.Line(bearing.Id, 5, null, null), ReceiptTestData.Line(grease.Id, 4, 3, 0));
        var query = $"?branchId={world.Branch.Id}";

        var waiting = (await world.Admin.StockStatusAsync(query)).Items;
        var stranger = await (await StockWorld.CreateAsync(factory, true, "BB01")).OperatorAsync([InventoryPermissions.StockView]);
        var hidden = (await stranger.StockStatusAsync($"?productId={bearing.Id}")).Items;
        var file = await FileAsync(world.Admin, "stok-durumu", $"branchId={world.Branch.Id}");

        var bearingRow = Assert.Single(waiting, r => r.ProductId == bearing.Id);
        var greaseRow = Assert.Single(waiting, r => r.ProductId == grease.Id);
        Assert.Equal((5m, 0m, 0m), (bearingRow.InControl, bearingRow.Available, bearingRow.Shelf));
        Assert.Equal(bearing.InternalCode, bearingRow.InternalCode);
        Assert.Equal((3m, 2m), (greaseRow.InControl, greaseRow.Available));
        Assert.Empty(hidden);
        Assert.Equal(["3", "5"], Column(file, "Kontrolde").Order(StringComparer.Ordinal));
        Assert.DoesNotContain((await world.Admin.StockStatusAsync(query + "&onlyAvailable=true")).Items, r => r.ProductId == bearing.Id);

        await world.Admin.SavedLineAsync(receipt.Id, receipt.Lines[0].LineId, ReceiptTestData.Line(bearing.Id, 5, 5, 0) with { Version = receipt.Lines[0].Version });
        await world.Admin.ControlledAsync(await world.Admin.ReceiptAsync(receipt.Id));

        var after = (await world.Admin.StockStatusAsync(query)).Items;
        Assert.All(after, r => Assert.Equal(0m, r.InControl));
        Assert.Equal(5m, after.Single(r => r.ProductId == bearing.Id).Incoming);
    }

    [Fact]
    public async Task A_cancelled_receipt_leaves_the_in_control_column()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var reason = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var receipt = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 5, null, null));

        using (await world.Admin.CancelReceiptAsync(receipt.Id, new CancelReceiptRequest(reason.Id)))
        {
        }

        Assert.Empty((await world.Admin.StockStatusAsync($"?productId={bearing.Id}")).Items);
    }

    [Fact]
    public async Task The_movement_history_names_the_receipt_by_its_code_and_links_to_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 2, 2, 0)));

        var movement = Assert.Single((await world.Admin.MovementsAsync($"?productId={bearing.Id}")).Items);

        Assert.Contains(receipt.Code, movement.Document, StringComparison.Ordinal);
        Assert.Equal($"/mal-kabul/{receipt.Id}", movement.DocumentLink);
        Assert.StartsWith("MK-", receipt.Code, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_discrepancy_list_filters_by_type_and_state_and_exports_the_same()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var grease = await world.GreaseAsync();
        var receipt = await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world,
            ReceiptTestData.Line(bearing.Id, 5, 4, 0), ReceiptTestData.Line(grease.Id, 2, 2, 1)));
        await world.Admin.DecidedAsync(receipt.Id, receipt.Of(DiscrepancyType.Short), DiscrepancyDecision.Accept);
        var branch = $"branchId={world.Branch.Id}";

        var open = await world.Admin.ReportAsync<DiscrepancyList>($"/receipts/discrepancies?{branch}");
        var all = await world.Admin.ReportAsync<DiscrepancyList>($"/receipts/discrepancies?{branch}&state=all");
        var shortOnes = await world.Admin.ReportAsync<DiscrepancyList>($"/receipts/discrepancies?{branch}&state=all&type=Short");
        var file = await FileAsync(world.Admin, "uyusmazliklar", $"{branch}&state=all");

        Assert.Equal([(DiscrepancyType.Excess, 1m), (DiscrepancyType.Damaged, 1m)], open.Items.Select(d => (d.Type, d.Quantity)).Order());
        Assert.Equal(3, all.Total);
        var accepted = Assert.Single(shortOnes.Items);
        Assert.Equal((receipt.Code, bearing.InternalCode, DiscrepancyStatus.Accepted, world.Supplier.Title), (accepted.ReceiptCode, accepted.InternalCode, accepted.Status, accepted.SupplierName));
        Assert.Equal(3, file.Count - 1);
        Assert.Contains("Eksik", Column(file, "Tür"));
        Assert.Contains(receipt.Code, Column(file, "Mal kabul no"));
    }

    [Fact]
    public async Task The_receipt_lists_export_and_the_summary_counts_what_waits()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var waiting = await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 5, null, null));
        await world.Admin.ControlledAsync(await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(bearing.Id, 3, 2, 0)));
        var branch = $"branchId={world.Branch.Id}";

        var summary = await world.Admin.ReportAsync<ReceiptSummary>($"/receipts/summary?{branch}");
        var lines = await world.Admin.ReportAsync<ReceiptLineList>($"/receipts/lines?{branch}&state=all");
        var receipts = await FileAsync(world.Admin, "mal-kabuller", $"{branch}&state=all");
        var lineFile = await FileAsync(world.Admin, "mal-kabul-kalemleri", $"{branch}&state=all");
        var stranger = await (await StockWorld.CreateAsync(factory, true, "BB01")).OperatorAsync([InventoryPermissions.ReceivingView]);
        var none = await stranger.ReportAsync<ReceiptSummary>("/receipts/summary");

        Assert.Equal((1, 1), (summary.AwaitingControl, summary.OpenDiscrepancies));
        Assert.Equal((0, 0), (none.AwaitingControl, none.OpenDiscrepancies));
        Assert.Equal(2, lines.Total);
        Assert.Contains(lines.Items, l => l.ReceiptCode == waiting.Code && l.DocumentQuantity == 5m && l.CountedSound == null);
        Assert.Equal(2, receipts.Count - 1);
        Assert.Contains(ReceiptTexts.AwaitingControl, Column(receipts, "Durum"));
        Assert.Equal(["3", "5"], Column(lineFile, "Belge miktarı").Order(StringComparer.Ordinal));
    }
}
