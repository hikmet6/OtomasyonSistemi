using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using static Otomasyon.IntegrationTests.ReportExportTests;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Excel'e aktar" of the pick lists, Gidecekler and the delivery slips (T2-04, K24), and the counts Bekleyen İşler reads
/// (K23): each file shows what its screen shows, and the sale price only to who may see it.
/// </summary>
public sealed class PickingExportTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_pick_list_files_write_the_screen_s_lists_and_lines()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 9);
        var first = await world.OrderedAsync((product.Id, 4));
        var second = await world.OrderedAsync((product.Id, 2));
        var closed = await world.Admin.PickListOpenedAsync(first.Header.Id);
        await world.Admin.PickedAsync(closed.Header.Id, new PickLineRequest(closed.Lines[0].Id, world.Bin("A-01").Id, 1));
        using (var close = await world.Admin.ClosePickListAsync(closed.Header.Id, "Yarın"))
        {
            Assert.True(close.IsSuccessStatusCode);
        }

        var open = await world.Admin.PickListOpenedAsync(second.Header.Id);
        var here = $"branchId={world.Branch.Id}";

        var (lists, name) = await FileAsync(world.Admin, "toplama-listeleri", here + "&state=all");
        var (lines, _) = await FileAsync(world.Admin, "toplama-satirlari", here);
        using var refused = await world.Admin.GetAsync("/api/excel/exports/toplama-listeleri?state=yarim", Ct);

        Assert.StartsWith("Toplama listeleri ", name, StringComparison.Ordinal);
        Assert.Equal([open.Header.Code, closed.Header.Code], Column(lists, "Liste no"));
        Assert.Equal([second.Header.Code, first.Header.Code], Column(lists, "Belge no"));
        Assert.Equal(["Açık", "Kapatıldı"], Column(lists, "Durum"));
        Assert.Equal(["", "Yarın"], Column(lists, "Kapanış gerekçesi"));
        Assert.Equal(["0", "1"], Column(lists, "Toplanan"));
        Assert.Equal([open.Header.Code], Column(lines, "Liste no"));
        Assert.Equal([product.InternalCode], Column(lines, "Ürün kodu"));
        Assert.Equal(["A-01"], Column(lines, "Önerilen raf"));
        Assert.Equal(["2"], Column(lines, "Planlanan"));
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
    }

    [Fact]
    public async Task Gidecekler_writes_a_row_for_each_product_that_waits_and_the_summary_counts_the_documents()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (one, two) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(one.Id, "A-01", 9);
        await world.ReceiveAsync(two.Id, "A-01", 9);
        var order = await world.OrderedAsync((one.Id, 4), (two.Id, 2));
        await world.OrderedAsync((one.Id, 1));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var held = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(one.Id, 1)))).Order.Header;
        Task<OrderSummary?> SummaryAsync() => world.Admin.GetFromJsonAsync<OrderSummary>($"/api/orders/summary?branchId={world.Branch.Id}", Ct);
        var before = await SummaryAsync();
        var list = await world.Admin.PickListOpenedAsync(order.Header.Id);
        await world.Admin.PickedAsync(list.Header.Id, [.. list.Lines.Select(l => new PickLineRequest(l.Id, world.Bin("A-01").Id, l.Planned))]);

        var after = await SummaryAsync();
        var toPick = await world.Admin.GetFromJsonAsync<OrderList>($"/api/orders?state=topick&branchId={world.Branch.Id}", Ct);
        var (rows, _) = await FileAsync(world.Admin, "gidecekler", $"branchId={world.Branch.Id}");
        var (all, _) = await FileAsync(world.Admin, "gidecekler", $"branchId={world.Branch.Id}&includeReserved=true");

        Assert.Equal((2, 0), (before!.ToPick, before.AwaitingDelivery));
        Assert.Equal((1, 1), (after!.ToPick, after.AwaitingDelivery));
        Assert.Equal(1, toPick!.Total);
        Assert.Equal([order.Header.Code, order.Header.Code], Column(rows, "Belge no"));
        Assert.Equal(new[] { one.InternalCode, two.InternalCode }.Order(StringComparer.Ordinal), Column(rows, "Ürün kodu"));
        Assert.Equal(["2", "4"], Column(rows, "Gidecekler").Order());
        Assert.Equal(3, all.Count - 1);
        Assert.Contains(held.Code, Column(all, "Belge no"));
    }

    [Fact]
    public async Task The_slips_file_has_a_row_for_each_product_its_kind_and_the_price_that_stands_only_with_the_permission()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 9);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var sale = await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2, UnitPrice: 20)], world.Branch.Id, customer.Id) { ReceivedBy = "Ahmet Usta" });
        var order = await world.OrderedAsync((product.Id, 1));
        var delivered = await world.Admin.ActedAsync(order.Header.Id, "deliver", new DeliverOrderRequest(
            StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1) { FromBinId = world.Bin("A-01").Id }]));
        using (var corrected = await world.Admin.PostAsJsonAsync(
            $"/api/stock/movements/{sale.MovementId}/sale-price/{product.Id}", new SetSalePriceRequest(0, 25m), Ct))
        {
            Assert.True(corrected.IsSuccessStatusCode, await corrected.Content.ReadAsStringAsync(Ct));
        }

        await world.ReverseByApiAsync(delivered.Operation!.MovementId);
        using var plain = await world.OperatorAsync([DeliveryNotePermissions.View, DeliveryNotePermissions.Export], BranchAccessLevel.View);
        var here = $"branchId={world.Branch.Id}";

        var (rows, name) = await FileAsync(world.Admin, "teslim-fisleri", here);
        var (counter, _) = await FileAsync(world.Admin, "teslim-fisleri", here + "&source=counter");
        var (blind, _) = await FileAsync(plain, "teslim-fisleri", here);

        Assert.StartsWith("Teslim fişleri ", name, StringComparison.Ordinal);
        Assert.Equal([delivered.Operation.DeliveryNoteCode!, sale.DeliveryNoteCode!], Column(rows, "Fiş no"));
        Assert.Equal(["Siparişli", "Tezgah satışı"], Column(rows, "Tür"));
        Assert.Equal(["İptal edildi", ""], Column(rows, "Durum"));
        Assert.Equal([order.Header.Code, ""], Column(rows, "Sipariş no"));
        Assert.Equal(["", "Ahmet Usta"], Column(rows, "Teslim alan"));
        Assert.Equal(["1", "2"], Column(rows, "Miktar"));
        Assert.Equal(["", "25"], Column(rows, "Satış fiyatı"));
        Assert.Equal(["", "TRY"], Column(rows, "Para birimi"));
        Assert.Equal([sale.DeliveryNoteCode!], Column(counter, "Fiş no"));
        Assert.Equal(rows[0].Except(["Satış fiyatı", "Para birimi", "Kur", "Kur durumu"]), blind[0]);
        Assert.Equal(3, rows.Count);
        Assert.DoesNotContain(blind.SelectMany(r => r), cell => cell == "25");
    }
}
