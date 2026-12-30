using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// T2-04, K25 and K26 (owner answer S29): the price of a written sale is corrected by a record of its own, the ledger never
/// changes, and every reader shows the price that stands.
/// </summary>
public sealed class SalePriceCorrectionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Url(Guid movementId, Guid productId) => $"/api/stock/movements/{movementId}/sale-price/{productId}";

    private static async Task<SalePriceDetail> ReadAsync(HttpClient client, Guid movementId, Guid productId) =>
        (await client.GetFromJsonAsync<SalePriceDetail>(Url(movementId, productId), Ct))!;

    private static Task<HttpResponseMessage> WriteAsync(HttpClient client, Guid movementId, Guid productId, SetSalePriceRequest request) =>
        client.PostAsJsonAsync(Url(movementId, productId), request, Ct);

    private static async Task<SalePriceDetail> WrittenAsync(HttpClient client, Guid movementId, Guid productId, SetSalePriceRequest request)
    {
        using var response = await WriteAsync(client, movementId, productId, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SalePriceDetail>(Ct))!;
    }

    private static async Task<IReadOnlyList<SalePriceState>> StatesAsync(HttpClient client, Guid movementId) =>
        (await client.GetFromJsonAsync<IReadOnlyList<SalePriceState>>($"/api/stock/movements/{movementId}/sale-prices", Ct))!;

    private async Task<(StockWorld World, ProductSummary Product, Guid Box, Guid CustomerId)> StockedAsync()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        return (world, product, box.Id, customer.Id);
    }

    private static Task<StockOperationResult> SellAsync(StockWorld world, Guid customerId, params OperationLine[] lines) =>
        world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(), lines, world.Branch.Id, customerId));

    [Fact]
    public async Task A_written_price_is_corrected_with_its_history_and_the_ledger_stays()
    {
        var (world, product, _, customer) = await StockedAsync();
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 4, UnitPrice: 25));

        var before = await ReadAsync(world.Admin, sale.MovementId, product.Id);
        var first = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 30, Note: " Yanlış girilmiş "));
        var second = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(1, 2.5m, Currency: "EUR", Rate: 48));

        Assert.Equal((25m, "TRY", 0, true, 4m), (before.UnitPrice, before.Currency, before.Sequence, before.CanWrite, before.Quantity));
        Assert.Empty(before.History);
        Assert.Equal((30m, 1), (first.UnitPrice, first.Sequence));
        Assert.Equal((2.5m, "EUR", (decimal?)48m, 2), (second.UnitPrice, second.Currency, second.Rate, second.Sequence));
        Assert.Equal([2, 1], second.History.Select(h => h.Sequence));
        Assert.Equal((25m, "TRY", "Yanlış girilmiş"), (second.History[1].PreviousUnitPrice, second.History[1].PreviousCurrency, second.History[1].Note));
        Assert.Equal((30m, "TRY", (string?)null), (second.History[0].PreviousUnitPrice, second.History[0].PreviousCurrency, second.History[0].Note));
        Assert.False(string.IsNullOrEmpty(second.History[0].CreatedByName));
        var line = (await world.MovementAsync(sale.MovementId)).Lines.Single();
        Assert.Equal(((decimal?)25m, "TRY"), (line.UnitPrice, line.PriceCurrency));
        await world.InventoryAsync(async db =>
        {
            await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync("UPDATE inventory.SalePriceCorrections SET UnitPrice = 1", Ct));
            return 0;
        });
    }

    [Fact]
    public async Task An_empty_price_is_filled_with_the_view_permission_and_a_written_one_needs_the_change_permission()
    {
        var (world, product, _, customer) = await StockedAsync();
        var empty = await SellAsync(world, customer, new OperationLine(product.Id, 1));
        var priced = await SellAsync(world, customer, new OperationLine(product.Id, 1, UnitPrice: 0));
        using var seller = await world.OperatorAsync([InventoryPermissions.PriceView]);
        using var manager = await world.OperatorAsync([InventoryPermissions.PriceView, InventoryPermissions.PriceChange]);
        using var blind = await world.OperatorAsync([InventoryPermissions.PriceChange, InventoryPermissions.StockExitSell]);
        using var viewer = await world.OperatorAsync([InventoryPermissions.PriceView, InventoryPermissions.PriceChange], BranchAccessLevel.View);
        var stranger = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        using var elsewhere = await stranger.OperatorAsync([InventoryPermissions.PriceView, InventoryPermissions.PriceChange]);
        var form = new SetSalePriceRequest(0, 12);

        Assert.True((await ReadAsync(seller, empty.MovementId, product.Id)).CanWrite);
        Assert.False((await ReadAsync(seller, priced.MovementId, product.Id)).CanWrite);
        Assert.False((await ReadAsync(viewer, empty.MovementId, product.Id)).CanWrite);
        var offers = await Task.WhenAll(OfferAsync(seller, empty), OfferAsync(seller, priced), OfferAsync(viewer, empty), OfferAsync(manager, priced));
        Assert.Equal([true, false, false, true], offers);
        using var unlisted = await blind.GetAsync($"/api/stock/movements/{empty.MovementId}/sale-prices", Ct);
        using var farList = await elsewhere.GetAsync($"/api/stock/movements/{empty.MovementId}/sale-prices", Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (unlisted.StatusCode, farList.StatusCode));
        using var refused = await WriteAsync(seller, priced.MovementId, product.Id, form);
        using var unseen = await WriteAsync(blind, empty.MovementId, product.Id, form);
        using var unread = await blind.GetAsync(Url(empty.MovementId, product.Id), Ct);
        using var onlySees = await WriteAsync(viewer, empty.MovementId, product.Id, form);
        using var far = await elsewhere.GetAsync(Url(empty.MovementId, product.Id), Ct);
        await WrittenAsync(seller, empty.MovementId, product.Id, form);
        using var again = await WriteAsync(seller, empty.MovementId, product.Id, form with { Sequence = 1 });
        await WrittenAsync(manager, empty.MovementId, product.Id, form with { Sequence = 1, UnitPrice = 13 });
        await WrittenAsync(manager, priced.MovementId, product.Id, form);

        Assert.All([refused, unseen, unread, onlySees, far, again], r => Assert.Equal(HttpStatusCode.Forbidden, r.StatusCode));
        Assert.Contains(SalePriceRules.ChangeForbiddenMessage, await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);

        async Task<bool> OfferAsync(HttpClient client, StockOperationResult sale) => Assert.Single(await StatesAsync(client, sale.MovementId)).CanWrite;
    }

    /// <summary>What a slip and a movement offer beside a price (browser check B-7): the correction to who may write, the history only where there is one.</summary>
    [Fact]
    public async Task A_slip_and_a_movement_say_who_may_write_the_price_and_whether_it_was_corrected()
    {
        var (world, product, _, customer) = await StockedAsync();
        var other = await world.BearingAsync();
        await world.ReceiveAsync(other.Id, "AA01", 5);
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, UnitPrice: 5), new OperationLine(other.Id, 1, UnitPrice: 7));
        await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 6));
        using var onlooker = await world.OperatorAsync([DeliveryNotePermissions.View, InventoryPermissions.PriceView]);
        using var blind = await world.OperatorAsync([DeliveryNotePermissions.View]);

        Assert.Equal([(true, true), (true, false)], await SlipAsync(world.Admin));
        Assert.Equal([(false, true), (false, false)], await SlipAsync(onlooker));
        Assert.Equal([(false, false), (false, false)], await SlipAsync(blind));
        Assert.Equal(new HashSet<SalePriceState> { new(product.Id, false, true), new(other.Id, false, false) }, [.. await StatesAsync(onlooker, sale.MovementId)]);

        await world.ReverseAsync(sale.MovementId, "Yanlış");
        Assert.Equal([(false, true), (false, false)], await SlipAsync(world.Admin));

        async Task<IEnumerable<(bool, bool)>> SlipAsync(HttpClient client) =>
            (await client.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct))!.Lines.Select(l => (l.CanWritePrice, l.IsPriceCorrected));
    }

    /// <summary>The same price once more is answered as if it were written and leaves no row (screens review, P-12).</summary>
    [Fact]
    public async Task An_equal_price_writes_no_correction()
    {
        var (world, product, box, customer) = await StockedAsync();
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, box, UnitPrice: 1000));

        var same = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 1000, box, Note: "aynı"));
        var other = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 1000, box, "USD", 40));
        var again = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(1, 1000, box, "usd", 40));
        var rate = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(1, 1000, box, "USD", 41));

        Assert.Equal((0, 83.33333333m), (same.Sequence, same.UnitPrice));
        Assert.Empty(same.History);
        Assert.Equal((1, 1, 2), (other.Sequence, again.Sequence, rate.Sequence));
    }

    [Fact]
    public async Task What_cannot_be_a_price_or_is_no_sale_is_refused()
    {
        var (world, product, _, customer) = await StockedAsync();
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, UnitPrice: 5));
        var used = await world.Admin.OperatedAsync("/stock/internal-use",
            new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, UnitPrice: 5)], world.Branch.Id));

        async Task<string> Field(Guid movement, SetSalePriceRequest request)
        {
            using var response = await WriteAsync(world.Admin, movement, product.Id, request);
            return (await StockOperationTestData.FieldErrorAsync(response)).Field;
        }

        Assert.Equal("unitPrice", await Field(sale.MovementId, new SetSalePriceRequest(0, null)));
        Assert.Equal("unitPrice", await Field(sale.MovementId, new SetSalePriceRequest(0, -1)));
        Assert.Equal("currency", await Field(sale.MovementId, new SetSalePriceRequest(0, 1, Currency: "XXXX")));
        Assert.Equal("unitId", await Field(sale.MovementId, new SetSalePriceRequest(0, 1, Guid.NewGuid())));
        Assert.Equal("note", await Field(sale.MovementId, new SetSalePriceRequest(0, 1, Note: new string('a', 201))));
        Assert.Equal("movementId", await Field(used.MovementId, new SetSalePriceRequest(0, 1)));
        using var otherProduct = await WriteAsync(world.Admin, sale.MovementId, Guid.NewGuid(), new SetSalePriceRequest(0, 1));
        using var noMovement = await world.Admin.GetAsync(Url(Guid.NewGuid(), product.Id), Ct);
        Assert.Equal((HttpStatusCode.NotFound, HttpStatusCode.NotFound), (otherProduct.StatusCode, noMovement.StatusCode));
        Assert.Equal(0m, (await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 0))).UnitPrice);
    }

    [Fact]
    public async Task The_price_of_a_reversed_sale_and_of_its_reversal_does_not_change()
    {
        var (world, product, _, customer) = await StockedAsync();
        var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, UnitPrice: 5));
        await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 6));
        var reversal = (await world.ReverseAsync(sale.MovementId, "Yanlış")).Posted!;

        using var original = await WriteAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(1, 7));
        using var opposite = await WriteAsync(world.Admin, reversal.MovementId, product.Id, new SetSalePriceRequest(0, 7));

        Assert.Equal(("movementId", SalePriceRules.ReversedMessage), await StockOperationTestData.FieldErrorAsync(original));
        Assert.Equal("movementId", (await StockOperationTestData.FieldErrorAsync(opposite)).Field);
        var after = await ReadAsync(world.Admin, sale.MovementId, product.Id);
        Assert.Equal((6m, 1, false), (after.UnitPrice, after.Sequence, after.CanWrite));
    }

    [Fact]
    public async Task A_stale_sequence_is_a_conflict_and_of_two_writes_at_once_one_wins()
    {
        var (world, product, _, customer) = await StockedAsync();
        for (var round = 0; round < 20; round++)
        {
            var sale = await SellAsync(world, customer, new OperationLine(product.Id, 1, UnitPrice: 5));

            var responses = await StartLine.RunAsync(2, i => WriteAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 6 + i)));

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
            Assert.Equal(1, (await ReadAsync(world.Admin, sale.MovementId, product.Id)).Sequence);
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_sale_in_boxes_split_over_two_batches_is_corrected_per_base_unit_and_read_per_box()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10, OrderTestData.Today.AddDays(-20));
        await world.ReceiveAsync(product.Id, "AA01", 14, OrderTestData.Today.AddDays(-10));
        var sale = await SellAsync(world, customer.Id, new OperationLine(product.Id, 2, box.Id, UnitPrice: 1400));
        // The trap of K25: the parts keep the unit but not the entered quantity.
        Assert.All((await world.MovementAsync(sale.MovementId)).Lines, l => Assert.Equal((box.Id, (decimal?)null), (l.EnteredUnitId!.Value, l.EnteredQuantity)));

        var before = await ReadAsync(world.Admin, sale.MovementId, product.Id);
        var after = await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 1200, box.Id));

        Assert.Equal((116.66666667m, 24m), (before.UnitPrice, before.Quantity));
        Assert.Equal((1400m, box.Name, 24m), (Assert.Single(before.Written).UnitPrice, before.Written[0].UnitName, before.Written[0].Quantity));
        Assert.Equal([1m, 12m], before.Units.Select(u => u.Factor));
        Assert.Equal((100m, 116.66666667m), (after.UnitPrice, after.History[0].PreviousUnitPrice));
        var lines = (await world.Admin.MovementLinesAsync($"?productId={product.Id}")).Items.Where(l => l.MovementId == sale.MovementId).ToList();
        Assert.Equal(2, lines.Count);
        Assert.All(lines, l => Assert.Equal(new ReportPrice(1200m, "TRY", null), l.SalePrice));
        var last = (await world.Admin.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={customer.Id}&productId={product.Id}", Ct))!.Price!;
        Assert.Equal((1200m, (Guid?)box.Id, 2m), (last.UnitPrice, last.UnitId, last.Quantity));
    }

    /// <summary>
    /// Lines in two units, both split, say neither of them how large their unit is (engine review, E-6): the price is then shown
    /// per base unit and the line names no other unit; a line that says its quantity keeps its own.
    /// </summary>
    [Fact]
    public async Task A_price_corrected_over_two_split_units_is_read_with_the_unit_it_is_for()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (box, pallet) = (await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli")), await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Palet")));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12), new ProductUnit(pallet.Id, 48)]);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        foreach (var (bin, first, second) in new[] { ("AA01", 5m, 7m), ("AA02", 20m, 40m) })
        {
            await world.ReceiveAsync(product.Id, bin, first, OrderTestData.Today.AddDays(-20));
            await world.ReceiveAsync(product.Id, bin, second, OrderTestData.Today.AddDays(-10));
        }

        var sale = await SellAsync(world, customer.Id,
            new OperationLine(product.Id, 1, box.Id, FromBinId: world.Bin("AA01").Id, UnitPrice: 120),
            new OperationLine(product.Id, 1, pallet.Id, FromBinId: world.Bin("AA02").Id, UnitPrice: 480),
            new OperationLine(product.Id, 1, box.Id, FromBinId: world.Bin("AA02").Id, UnitPrice: 120));
        async Task<List<MovementLineRow>> LinesAsync() => [.. (await world.Admin.MovementAsync(sale.MovementId)).Lines.OrderBy(l => l.LineNo)];
        Assert.Equal([120m, 120m, 480m, 480m, 120m], (await LinesAsync()).Select(l => l.SalePrice!.Amount));

        await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 9));

        var lines = await LinesAsync();
        Assert.Equal([null, null, null, null, box.Name], lines.Select(l => l.EnteredUnit));
        Assert.Equal([9m, 9m, 9m, 9m, 108m], lines.Select(l => l.SalePrice!.Amount));
        Assert.All(lines[..4], l => Assert.EndsWith(world.Piece.Name, l.QuantityText, StringComparison.Ordinal));
    }

    [Fact]
    public async Task Every_reader_shows_the_price_that_stands()
    {
        var (world, product, box, customer) = await StockedAsync();
        var sale = await SellAsync(world, customer,
            new OperationLine(product.Id, 1, box, UnitPrice: 240), new OperationLine(product.Id, 3, UnitPrice: 25));
        var older = await SellAsync(world, customer, new OperationLine(product.Id, 2));
        var note = await world.Admin.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct);
        Assert.True(note!.Lines.Single().HasMixedPrices);
        Assert.Equal(2, (await ReadAsync(world.Admin, sale.MovementId, product.Id)).Written.Count);

        await WrittenAsync(world.Admin, sale.MovementId, product.Id, new SetSalePriceRequest(0, 22, Currency: "USD", Rate: 41));

        var lines = (await world.Admin.MovementLinesAsync($"?productId={product.Id}")).Items.Where(l => l.MovementId == sale.MovementId).OrderBy(l => l.Quantity).ToList();
        Assert.Equal([new ReportPrice(22m, "USD", 41m), new ReportPrice(264m, "USD", 41m)], lines.Select(l => l.SalePrice));
        var detail = await world.Admin.MovementAsync(sale.MovementId);
        Assert.Contains(detail.Lines, l => l.SalePrice == new ReportPrice(264m, "USD", 41m));
        note = await world.Admin.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{sale.DeliveryNoteId}", Ct);
        Assert.Equal((22m, "USD", (decimal?)41m, false),
            (note!.Lines.Single().UnitPrice, note.Lines[0].Currency, note.Lines[0].Rate, note.Lines[0].HasMixedPrices));
        var (rows, _) = await ReportExportTests.FileAsync(world.Admin, "hareket-satirlari", $"productId={product.Id}&kind=Sale");
        Assert.Contains("264", ReportExportTests.Column(rows, "Satış fiyatı").Select(v => v.Split(',', '.')[0]));

        // The older question "what did they pay last time": the corrected sale of 15 pieces in all, in base units.
        async Task<LastSalePrice?> LastAsync() =>
            (await world.Admin.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={customer}&productId={product.Id}", Ct))!.Price;
        var last = await LastAsync();
        Assert.Equal((22m, "USD", (Guid?)world.Piece.Id, 15m), (last!.UnitPrice, last.Currency, last.UnitId, last.Quantity));

        // A sale written without a price counts from the moment its price is written.
        await WrittenAsync(world.Admin, older.MovementId, product.Id, new SetSalePriceRequest(0, 19));
        Assert.Equal((19m, 2m), ((await LastAsync())!.UnitPrice, (await LastAsync())!.Quantity));
    }

    [Fact]
    public async Task The_price_of_a_delivery_and_of_a_sale_without_a_slip_is_corrected_too()
    {
        var (world, product, _, customer) = await StockedAsync();
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer, new OperationLine(product.Id, 2)))).Order.Header.Id;
        var delivered = (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!;
        var old = await world.SellAsync(product.Id, "AA01", 1, customer, 8m);

        Assert.Equal(40m, (await WrittenAsync(world.Admin, delivered.MovementId, product.Id, new SetSalePriceRequest(0, 40))).UnitPrice);
        Assert.Equal(9m, (await WrittenAsync(world.Admin, old.MovementId, product.Id, new SetSalePriceRequest(0, 9))).UnitPrice);
        Assert.False(await world.InventoryAsync(db => db.DeliveryNotes.AnyAsync(n => n.MovementId == old.MovementId, Ct)));
    }
}
