using System.Globalization;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Web.Ui.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A price agreed per box is kept per base unit (ADR 0018). It keeps enough decimals to be the box price again times any
/// quantity a sale has: 1.000 boxes of 12 at 100 are 100.000,00 everywhere, not 99.999,60.
/// </summary>
public sealed class BoxPriceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(Guid movementId, Guid productId) => $"/api/stock/movements/{movementId}/sale-price/{productId}";

    private static async Task<SalePriceDetail> WrittenAsync(StockWorld world, Guid movementId, Guid productId, SetSalePriceRequest request)
    {
        using var response = await world.Admin.PostAsJsonAsync(Url(movementId, productId), request, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SalePriceDetail>(Ct))!;
    }

    private static async Task<string> RefusedFieldAsync(StockWorld world, Guid movementId, Guid productId, SetSalePriceRequest request)
    {
        using var response = await world.Admin.PostAsJsonAsync(Url(movementId, productId), request, Ct);
        return (await StockOperationTestData.FieldErrorAsync(response)).Field;
    }

    /// <summary>A card sold in units of <paramref name="factor"/> pieces, with this many of them on the shelf.</summary>
    private async Task<(StockWorld World, ProductSummary Product, Guid Box, Guid Customer)> BoxesAsync(decimal factor, decimal boxes)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, factor)]);
        await world.ReceiveAsync(product.Id, "AA01", factor * boxes);
        return (world, product, box.Id, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id);
    }

    private static Task<StockOperationResult> SellAsync(StockWorld world, Guid customer, params OperationLine[] lines) =>
        world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(), lines, world.Branch.Id, customer));

    private static async Task<StockOperationResult> DeliverAsync(StockWorld world, Guid customer, OperationLine line)
    {
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer, line))).Order.Header.Id;
        return (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!;
    }

    private static decimal Money(decimal amount) => Math.Round(amount, 2, MidpointRounding.AwayFromZero);

    /// <summary>What the sale comes to for every reader: the three reports and their Excel, the history and its Excel, the slip and its Excel, the window.</summary>
    private static async Task AssertComesToAsync(decimal amount, StockWorld world, ProductSummary product, StockOperationResult sale)
    {
        var here = $"branchId={world.Branch.Id}";
        Assert.Equal([new ReportAmount("TRY", amount)], (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?{here}")).Totals.Amounts);
        Assert.Equal([new ReportAmount("TRY", amount)], (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-product?{here}")).Totals.Amounts);
        Assert.Equal([new ReportAmount("TRY", amount)], (await world.Admin.ReportAsync<SaleGroupList>($"/reports/sales/groups?{here}")).Totals.Amounts);

        var line = Assert.Single((await world.Admin.MovementAsync(sale.MovementId)).Lines);
        Assert.Equal(amount, Money(line.SalePrice!.Amount * (line.EnteredQuantity ?? line.Quantity)));
        var slip = Assert.Single((await world.Admin.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct))!.Lines);
        Assert.Equal(amount, Money(slip.UnitPrice!.Value * slip.Quantity));
        var window = (await world.Admin.GetFromJsonAsync<SalePriceDetail>(Url(sale.MovementId, product.Id), Ct))!;
        Assert.Equal(amount, Money(window.UnitPrice!.Value * window.Quantity));

        await AssertFileAsync("hareket-satirlari", $"productId={product.Id}&movementId={sale.MovementId}", line.SalePrice.Amount);
        await AssertFileAsync("teslim-fisleri", here, slip.UnitPrice.Value);

        async Task AssertFileAsync(string key, string query, decimal price)
        {
            var (rows, _) = await ReportExportTests.FileAsync(world.Admin, key, query);
            Assert.Contains(price, ReportExportTests.Column(rows, "Satış fiyatı").Where(v => v.Length > 0)
                .Select(v => decimal.Parse(v.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture)));
        }
    }

    [Theory]
    [InlineData(12, "100", "100000")]
    [InlineData(7, "9.99", "9990")]
    public async Task A_thousand_boxes_sold_without_a_price_come_to_the_price_written_later(int pieces, string price, string amount)
    {
        var (perBox, total) = (decimal.Parse(price, CultureInfo.InvariantCulture), decimal.Parse(amount, CultureInfo.InvariantCulture));
        var (world, product, box, customer) = await BoxesAsync(pieces, 1000);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1000, box));

        var written = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, perBox, box));

        await AssertComesToAsync(total, world, product, sale);
        Assert.Equal(perBox, Assert.Single((await world.Admin.MovementAsync(sale.MovementId)).Lines).SalePrice!.Amount);
        Assert.Equal((perBox, box), SalePriceScreen.Start(written));
        var last = (await world.Admin.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={customer}&productId={product.Id}", Ct))!.Price!;
        Assert.Equal((perBox, (Guid?)box, 1000m), (last.UnitPrice, last.UnitId, last.Quantity));
    }

    [Fact]
    public async Task A_thousand_boxes_corrected_to_another_price_come_to_that_price()
    {
        var (world, product, box, customer) = await BoxesAsync(12, 1000);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1000, box, UnitPrice: 90));

        await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 100, box));

        await AssertComesToAsync(100_000m, world, product, sale);
    }

    /// <summary>A correction of before prices had eight decimals: the window opens with the box price, and saving it repairs the sale.</summary>
    [Fact]
    public async Task A_thousand_boxes_kept_with_four_decimals_are_repaired_from_the_window()
    {
        var (world, product, box, customer) = await BoxesAsync(12, 1000);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1000, box, UnitPrice: 90));
        var old = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 8.3333m));
        Assert.Equal([new ReportAmount("TRY", 99_999.60m)], (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}")).Totals.Amounts);

        var (price, unit) = SalePriceScreen.Start(old);
        Assert.Equal((100m, box), (price, unit));
        Assert.True(SalePriceScreen.IsChanged(old, price, unit, "TRY", null));
        var repaired = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(1, price, unit));

        Assert.Equal(2, repaired.Sequence);
        Assert.False(SalePriceScreen.IsChanged(repaired, price, unit, "TRY", null));
        await AssertComesToAsync(100_000m, world, product, sale);
    }

    [Theory]
    [InlineData(12, "100", "100000")]
    [InlineData(7, "9.99", "9990")]
    public async Task A_thousand_boxes_delivered_from_a_document_come_to_its_price(int pieces, string price, string amount)
    {
        var (perBox, total) = (decimal.Parse(price, CultureInfo.InvariantCulture), decimal.Parse(amount, CultureInfo.InvariantCulture));
        var (world, product, box, customer) = await BoxesAsync(pieces, 1000);

        var delivery = await DeliverAsync(world, customer, new OperationLine(product.Id, 1000, box, UnitPrice: perBox));

        await AssertComesToAsync(total, world, product, delivery);
    }

    [Fact]
    public async Task A_delivery_by_the_box_sent_again_is_answered_from_its_movement()
    {
        var (world, product, box, customer) = await BoxesAsync(12, 2);
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer, new OperationLine(product.Id, 2, box, UnitPrice: 100)))).Order.Header.Id;
        var form = new DeliverOrderRequest(StockOperationTestData.NewKey());

        var first = (await world.Admin.ActedAsync(order, "deliver", form)).Operation!;
        var again = (await world.Admin.ActedAsync(order, "deliver", form)).Operation!;

        Assert.Equal((first.MovementId, true), (again.MovementId, again.AlreadyPosted));
    }

    /// <summary>
    /// The price that stands has more decimals than one may type, so a window sends it back as it read it, in any unit: that is
    /// the same price, and only what was changed beside it is written.
    /// </summary>
    [Fact]
    public async Task The_price_that_stands_is_not_changed_by_the_unit_it_is_sent_in()
    {
        var (world, product, box, customer) = await BoxesAsync(12, 1000);
        var delivery = await DeliverAsync(world, customer, new OperationLine(product.Id, 1000, box, UnitPrice: 100));
        var stands = (await world.Admin.GetFromJsonAsync<SalePriceDetail>(Url(delivery.MovementId, product.Id), Ct))!;
        var shown = SalePriceScreen.Start(stands);
        Assert.Equal((stands.UnitPrice, (Guid?)null), shown);

        var same = await WrittenAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(0, shown.UnitPrice));
        var sameBox = await WrittenAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(0, 100, box));
        Assert.Equal((0, 0), (same.Sequence, sameBox.Sequence));

        var currency = await WrittenAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(0, shown.UnitPrice, Currency: "USD", Rate: 41));
        Assert.Equal((1, stands.UnitPrice, "USD"), (currency.Sequence, currency.UnitPrice, currency.Currency));
        var row = Assert.Single((await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}")).Items);
        Assert.Equal([new ReportAmount("USD", 100_000)], row.Amounts);

        // What a person types keeps four decimals.
        Assert.Equal("unitPrice", await RefusedFieldAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(1, 8.33334m)));
        Assert.Equal("unitPrice", await RefusedFieldAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(1, 100.00001m, box)));
        var typed = await WrittenAsync(world, delivery.MovementId, product.Id, new SetSalePriceRequest(1, 8.3333m));
        Assert.Equal((2, 8.3333m, stands.UnitPrice), (typed.Sequence, typed.UnitPrice, typed.History[0].PreviousUnitPrice));
    }

    /// <summary>A unit whose price is no whole number of kuruş (five of twelve at 100: 41,6667): the window's reading is still the price that stands.</summary>
    [Fact]
    public async Task A_price_read_in_another_unit_and_sent_with_a_rate_keeps_its_value()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (box, five) = (await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli")), await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Paket")));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12), new ProductUnit(five.Id, 5)]);
        var customer = (await world.Admin.CreatePartyAsync(isSupplier: false)).Id;
        await world.ReceiveAsync(product.Id, "AA01", 120);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 10, box.Id, UnitPrice: 100, Currency: "USD", Rate: 40));
        var stands = (await world.Admin.GetFromJsonAsync<SalePriceDetail>(Url(sale.MovementId, product.Id), Ct))!;
        var shown = SalePriceScreen.InUnit(stands, five.Id);
        Assert.Equal(41.6667m, shown);

        var same = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, shown, five.Id, "USD", 40));
        var rate = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, shown, five.Id, "USD", 41));

        Assert.Equal((0, 1, stands.UnitPrice), (same.Sequence, rate.Sequence, rate.UnitPrice));
    }

    /// <summary>One sale by the box and by the piece at the same price: the piece was typed with four decimals, the box says it exactly.</summary>
    [Fact]
    public async Task Lines_at_the_same_price_in_two_units_have_one_price()
    {
        var (world, product, box, customer) = await BoxesAsync(12, 10);

        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, box, UnitPrice: 100), new OperationLine(product.Id, 6, UnitPrice: 8.3333m));

        var slip = Assert.Single((await world.Admin.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct))!.Lines);
        Assert.Equal((false, 100m), (slip.HasMixedPrices, Money(slip.UnitPrice!.Value * 12)));
        Assert.Equal(0, (await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 100, box))).Sequence);
    }

    /// <summary>
    /// One sale by a large unit and by many of a small one, whose price was rounded when it was typed: the two are not one price,
    /// because the large unit's would change what the small ones cost. Every reader counts the lines, and one price may be written.
    /// </summary>
    [Theory]
    [InlineData(12, "100", 100_000, "8.3333", "833430", "833433.33")]
    [InlineData(1000, "1.349", 100_000, "0.0013", "131.35", "136.25")]
    public async Task Many_pieces_beside_a_box_keep_their_own_price_until_one_is_written(
        int factor, string boxPrice, int pieces, string piecePrice, string asSold, string asWritten)
    {
        static decimal Number(string text) => decimal.Parse(text, CultureInfo.InvariantCulture);
        var (world, product, box, customer) = await BoxesAsync(factor, (pieces / factor) + 2);
        var sale = await SellAsync(world, customer,
            new OperationLine(product.Id, 1, box, UnitPrice: Number(boxPrice)), new OperationLine(product.Id, pieces, UnitPrice: Number(piecePrice)));

        await AssertCountedAsync(Number(asSold));
        var slip = await SlipAsync();
        Assert.Equal((true, (decimal?)null), (slip.HasMixedPrices, slip.UnitPrice));

        var written = await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, Number(boxPrice), box));

        Assert.Equal(1, written.Sequence);
        await AssertCountedAsync(Number(asWritten));
        slip = await SlipAsync();
        Assert.Equal((false, Number(asWritten)), (slip.HasMixedPrices, Money(slip.UnitPrice!.Value * slip.Quantity)));

        async Task<DeliveryNoteLine> SlipAsync() =>
            Assert.Single((await world.Admin.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct))!.Lines);

        // The reports and the history.
        async Task AssertCountedAsync(decimal amount)
        {
            var report = await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}");
            Assert.Equal([new ReportAmount("TRY", amount)], report.Totals.Amounts);
            var lines = (await world.Admin.MovementAsync(sale.MovementId)).Lines;
            Assert.Equal(amount, Money(lines.Sum(l => l.SalePrice!.Amount * (l.EnteredQuantity ?? l.Quantity))));
        }
    }

    /// <summary>10.000 mm of a belt at 1,25 a metre is 12,50: the price per base unit is a fraction of a kuruş.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task A_price_per_metre_of_a_card_kept_in_millimetres_loses_nothing(bool delivered)
    {
        var (world, product, metre, customer) = await BoxesAsync(1000, 10);
        StockOperationResult sale;
        if (delivered)
        {
            sale = await DeliverAsync(world, customer, new OperationLine(product.Id, 10, metre, UnitPrice: 1.25m));
        }
        else
        {
            sale = await SellAsync(world, customer, new OperationLine(product.Id, 10_000));
            await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 1.25m, metre));
        }

        await AssertComesToAsync(12.5m, world, product, sale);
        Assert.Equal(0.00125m, Assert.Single((await world.Admin.MovementAsync(sale.MovementId)).Lines).SalePrice!.Amount);
    }

    /// <summary>The largest price a person may type for a piece, on a sale by a unit of a million: every report still opens.</summary>
    [Theory]
    [InlineData("1000000", "1")]
    [InlineData("500000000000", "0.001")]
    public async Task An_absurd_price_stops_no_report(string factorText, string soldText)
    {
        var (large, sold) = (decimal.Parse(factorText, CultureInfo.InvariantCulture), decimal.Parse(soldText, CultureInfo.InvariantCulture));
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var unit = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Tır"));
        var product = await world.BearingAsync(units: [new ProductUnit(unit.Id, large)]);
        var customer = (await world.Admin.CreatePartyAsync(isSupplier: false)).Id;
        await world.ReceiveAsync(product.Id, "AA01", large * sold);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, sold, unit.Id));

        await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 999_999_999));

        var line = Assert.Single((await world.Admin.MovementAsync(sale.MovementId)).Lines);
        // Per half a trillion pieces it is no longer a number the program can carry; the line then shows none.
        Assert.Equal(large > 1_000_000 ? null : 999_999_999m * large, line.SalePrice?.Amount);
        Assert.Contains((await world.Admin.MovementLinesAsync($"?productId={product.Id}")).Items, l => l.MovementId == sale.MovementId);
        Assert.Equal([new ReportAmount("TRY", 999_999_999m * large * sold)],
            (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}")).Totals.Amounts);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        Assert.NotEmpty(await db.MovementLines.ToListAsync(Ct));
        Assert.NotEmpty(await db.SaleLines.ToListAsync(Ct));
    }

    /// <summary>A price for a millionth of the base unit is a quadrillion a piece: it is refused in words, not with an error.</summary>
    [Fact]
    public async Task A_price_too_large_per_base_unit_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var speck = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Zerre"));
        var product = await world.BearingAsync(units: [new ProductUnit(speck.Id, 0.000001m)]);
        var customer = (await world.Admin.CreatePartyAsync(isSupplier: false)).Id;
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1));

        Assert.Equal("unitPrice", await RefusedFieldAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 999_999_999, speck.Id)));
        Assert.Equal(1_000_000m, (await WrittenAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 1, speck.Id))).UnitPrice);
    }

    /// <summary>The purchase price of a batch is a price per base unit too, and its window sends it back as it read it.</summary>
    [Fact]
    public async Task A_cost_per_box_is_kept_exactly_and_survives_a_corrected_rate()
    {
        var (world, product, box, _) = await BoxesAsync(12, 1);
        var target = new StockTarget(world.Bin("AA01").Id);
        var bought = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 1000, box, To: target, Batch: world.Bought(), Price: new LinePrice(100, "USD", 40))]));
        var batch = await world.BatchAsync(bought.Lines[0].BatchId);
        Assert.Equal(100_000m, Money(batch.UnitCost!.Value * 12_000));

        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/batches/{batch.Id}/cost", new SetBatchCostRequest(batch.UnitCost, "USD", 41, 0), Ct);
        using var typed = await world.Admin.PostAsJsonAsync($"/api/stock/batches/{batch.Id}/cost", new SetBatchCostRequest(8.33334m, "USD", 41, 1), Ct);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(batch.UnitCost, (await response.Content.ReadFromJsonAsync<BatchCostDetail>(Ct))!.UnitCost);
        Assert.Equal("unitCost", (await StockOperationTestData.FieldErrorAsync(typed)).Field);
        var line = (await world.Admin.MovementAsync(bought.MovementId)).Lines.Single();
        Assert.Equal((new ReportPrice(100m, "USD", 41m), new ReportPrice(batch.UnitCost.Value, "USD", 41m)), (line.PurchasePrice, line.UnitCost));
    }
}
