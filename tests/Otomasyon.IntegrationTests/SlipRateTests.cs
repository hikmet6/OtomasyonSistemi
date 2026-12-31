using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Kur gir" of a slip: the rate of the invoice's day is written after the delivery, to all of its foreign prices or to none. It
/// changes no price, no currency and no amount.
/// </summary>
public sealed class SlipRateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] Writer = [DeliveryNotePermissions.View, InventoryPermissions.PriceView, InventoryPermissions.PriceChange];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task<DeliveryNoteDetail> SlipAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{id}", Ct))!;

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, Guid id, SetSlipRatesRequest request) =>
        client.PostAsJsonAsync($"/api/delivery-notes/{id}/rates", request, Ct);

    private static async Task<DeliveryNoteDetail> WrittenAsync(HttpClient client, Guid id, SetSlipRatesRequest request)
    {
        using var response = await SendAsync(client, id, request);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<DeliveryNoteDetail>(Ct))!;
    }

    private static async Task RefusedAsync(HttpStatusCode status, HttpClient client, Guid id, SetSlipRatesRequest request, string? message = null)
    {
        using var response = await SendAsync(client, id, request);
        var body = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(status == response.StatusCode, $"{response.StatusCode}: {body}");
        if (message is not null)
        {
            // The answer escapes quotation marks inside a text.
            Assert.Contains(message, System.Text.RegularExpressions.Regex.Unescape(body), StringComparison.Ordinal);
        }
    }

    /// <summary>The products of the slip as the window sends them.</summary>
    private static SlipRateLine[] Lines(DeliveryNoteDetail slip, params Guid[] products) =>
        [.. products.Select(p => new SlipRateLine(p, slip.Lines.Single(l => l.ProductId == p).PriceSequence))];

    private static SetSlipRatesRequest Usd(decimal rate, SlipRateLine[] lines, bool replace = false) => new([new SlipRate("USD", rate)], lines, replace);

    private static Task<List<SalePriceCorrection>> CorrectionsAsync(StockWorld world, Guid movementId) =>
        world.InventoryAsync(db => db.SalePriceCorrections.AsNoTracking().Where(c => c.MovementId == movementId).OrderBy(c => c.Sequence).ToListAsync(Ct));

    private static async Task<IReadOnlyList<ReportAmount>> AmountsAsync(StockWorld world) =>
        (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}")).Totals.Amounts!;

    private static Task<StockOperationResult> SellAsync(StockWorld world, Guid customer, params OperationLine[] lines) =>
        world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(StockOperationTestData.NewKey(), lines, world.Branch.Id, customer));

    /// <summary>A location with <paramref name="cards"/> cards that also have a box of <paramref name="factor"/>, and a customer.</summary>
    private async Task<(StockWorld World, Guid Box, Guid[] Products, Guid Customer)> StockedAsync(int cards, decimal factor = 12, decimal stock = 30_000)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var products = new List<Guid>();
        for (var i = 0; i < cards; i++)
        {
            products.Add((await world.BearingAsync(units: [new ProductUnit(box.Id, factor)])).Id);
            await world.ReceiveAsync(products[^1], "AA01", stock);
        }

        return (world, box.Id, [.. products], (await world.Admin.CreatePartyAsync(isSupplier: false)).Id);
    }

    [Fact]
    public async Task Two_currencies_get_their_rates_and_no_price_or_amount_changes()
    {
        var (world, box, p, customer) = await StockedAsync(4);
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer,
            new OperationLine(p[0], 1000, box, UnitPrice: 100, Currency: "USD"),
            new OperationLine(p[1], 7, UnitPrice: 0.0125m, Currency: "USD"),
            new OperationLine(p[2], 3, box, UnitPrice: 9.99m, Currency: "EUR"),
            new OperationLine(p[3], 2, UnitPrice: 50)))).Order.Header.Id;
        var delivered = (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!;
        var id = delivered.DeliveryNoteId!.Value;
        var before = await SlipAsync(world.Admin, id);
        var amounts = await AmountsAsync(world);
        Assert.Equal(8.33333333m, before.Lines.Single(l => l.ProductId == p[0]).UnitPrice);
        Assert.Equal([true, true, true, false], p.Select(x => before.Lines.Single(l => l.ProductId == x).LacksRate));
        Assert.Equal([true, true, true, false], p.Select(x => before.Lines.Single(l => l.ProductId == x).CanWriteRate));
        Assert.True(before.Header.LacksRate);

        var after = await WrittenAsync(world.Admin, id, new SetSlipRatesRequest([new("usd", 41.123456m), new("EUR", 48.5m)], Lines(before, p[..3])));

        Assert.Equal(before.Lines.Select(l => (l.ProductId, l.UnitPrice, l.Currency, l.Quantity)), after.Lines.Select(l => (l.ProductId, l.UnitPrice, l.Currency, l.Quantity)));
        Assert.Equal([41.123456m, 41.123456m, 48.5m, null], p.Select(x => after.Lines.Single(l => l.ProductId == x).Rate));
        Assert.Equal([1, 1, 1, 0], p.Select(x => after.Lines.Single(l => l.ProductId == x).PriceSequence));
        Assert.False(after.Header.LacksRate);
        Assert.Equal(amounts, await AmountsAsync(world));
        Assert.Equal([new("TRY", 100m), new("USD", 100_000.09m), new("EUR", 29.97m)], amounts);
        Assert.All(await CorrectionsAsync(world, delivered.MovementId), c =>
            Assert.Equal((c.PreviousUnitPrice, c.PreviousCurrency, (decimal?)null), ((decimal?)c.UnitPrice, (string?)c.Currency, c.PreviousRate)));
    }

    /// <summary>A counter sale keeps the price of the box, and one card can be on it in two units.</summary>
    [Fact]
    public async Task Lines_in_different_units_keep_their_money()
    {
        var (world, box, p, customer) = await StockedAsync(2);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1000, box, UnitPrice: 100, Currency: "USD"),
            new OperationLine(p[1], 1, box, UnitPrice: 100, Currency: "USD"), new OperationLine(p[1], 6, UnitPrice: 8.3333m, Currency: "USD"));
        var before = await SlipAsync(world.Admin, sale.DeliveryNoteId!.Value);
        var amounts = await AmountsAsync(world);

        var after = await WrittenAsync(world.Admin, sale.DeliveryNoteId!.Value, Usd(41, Lines(before, p)));

        Assert.Equal([new ReportAmount("USD", 100_150m)], amounts);
        Assert.Equal(amounts, await AmountsAsync(world));
        Assert.All(after.Lines, l => Assert.Equal((8.33333333m, 41m, false), (l.UnitPrice, l.Rate, l.LacksRate)));
        var boxes = (await world.Admin.MovementAsync(sale.MovementId)).Lines.Where(l => l.EnteredQuantity is 1000m or 1m);
        Assert.All(boxes, l => Assert.Equal(new ReportPrice(100m, "USD", 41m), l.SalePrice));
    }

    /// <summary>A box taken from two batches: the ledger keeps the unit of its parts but not how large it is, and the history still shows the price of the box.</summary>
    [Fact]
    public async Task A_box_split_over_two_batches_is_still_read_per_box()
    {
        var (world, box, p, customer) = await StockedAsync(1, stock: 10);
        await world.ReceiveAsync(p[0], "AA01", 14, OrderTestData.Today.AddDays(-10));
        var sale = await SellAsync(world, customer, new OperationLine(p[0], 2, box, UnitPrice: 1400, Currency: "EUR"));
        Assert.All((await world.Admin.MovementAsync(sale.MovementId)).Lines, l => Assert.Null(l.EnteredQuantity));
        var slip = await SlipAsync(world.Admin, sale.DeliveryNoteId!.Value);
        var amounts = await AmountsAsync(world);

        await WrittenAsync(world.Admin, slip.Header.Id, new([new("EUR", 48)], Lines(slip, p)));
        await WrittenAsync(world.Admin, slip.Header.Id, new([new("EUR", 49)], [new(p[0], 1)], Replace: true));

        Assert.All((await world.Admin.MovementAsync(sale.MovementId)).Lines, l => Assert.Equal(new ReportPrice(1400, "EUR", 49), l.SalePrice));
        Assert.Equal([12m, 12m], (await CorrectionsAsync(world, sale.MovementId)).Select(c => c.EnteredFactor));
        Assert.Equal(amounts, await AmountsAsync(world));
        Assert.Equal([new ReportAmount("EUR", 2800m)], amounts);
    }

    /// <summary>30.000 mm a roll at 100: eight decimals per mm do not give a thousand rolls back, so the rate alone is not written there.</summary>
    [Fact]
    public async Task What_a_rate_alone_would_move_by_a_kurus_is_refused_with_everything_else()
    {
        var (world, roll, p, customer) = await StockedAsync(2, factor: 30_000, stock: 30_000_000);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1000, roll, UnitPrice: 100, Currency: "USD"), new OperationLine(p[1], 1, UnitPrice: 5, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        var slip = await SlipAsync(world.Admin, id);

        Assert.Equal([(true, false), (true, true)], p.Select(x => slip.Lines.Single(l => l.ProductId == x)).Select(l => (l.LacksRate, l.CanWriteRate)));
        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, id, Usd(41, Lines(slip, p)), SalePriceRules.AmountMovesMessage);
        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        Assert.Equal([new ReportAmount("USD", 100_005m)], await AmountsAsync(world));
    }

    [Fact]
    public async Task A_product_at_two_prices_keeps_them_and_the_others_get_the_rate()
    {
        var (world, _, p, customer) = await StockedAsync(2);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 10, Currency: "USD"), new OperationLine(p[0], 1, UnitPrice: 12, Currency: "USD"),
            new OperationLine(p[1], 1, UnitPrice: 5, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        var slip = await SlipAsync(world.Admin, id);
        var mixed = slip.Lines.Single(l => l.ProductId == p[0]);
        Assert.Equal((true, true, false), (mixed.HasMixedPrices, mixed.LacksRate, mixed.CanWriteRate));

        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, id, Usd(41, Lines(slip, p)), SalePriceRules.NoSinglePriceMessage);
        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        var after = await WrittenAsync(world.Admin, id, Usd(41, Lines(slip, p[1])));

        Assert.Equal([true, false], p.Select(x => after.Lines.Single(l => l.ProductId == x).LacksRate));
        Assert.Equal([new ReportAmount("USD", 27m)], await AmountsAsync(world));
    }

    [Fact]
    public async Task A_stale_line_stops_all_of_them_and_the_same_form_again_writes_nothing_more()
    {
        var (world, _, p, customer) = await StockedAsync(2);
        var sale = await SellAsync(world, customer, [.. p.Select(x => new OperationLine(x, 1, UnitPrice: 5, Currency: "USD"))]);
        var id = sale.DeliveryNoteId!.Value;
        var slip = await SlipAsync(world.Admin, id);
        var form = Usd(41, Lines(slip, p));
        using (var other = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{sale.MovementId}/sale-price/{p[1]}", new SetSalePriceRequest(0, 6, Currency: "USD"), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, other.StatusCode);
        }

        await RefusedAsync(HttpStatusCode.Conflict, world.Admin, id, form, SalePriceRules.StaleMessage);
        Assert.Equal(p[1], Assert.Single(await CorrectionsAsync(world, sale.MovementId)).ProductId);

        slip = await SlipAsync(world.Admin, id);
        form = Usd(41, Lines(slip, p));
        await WrittenAsync(world.Admin, id, form);
        var again = await WrittenAsync(world.Admin, id, form);
        Assert.Equal([1, 2], p.Select(x => again.Lines.Single(l => l.ProductId == x).PriceSequence));
        Assert.Equal(3, (await CorrectionsAsync(world, sale.MovementId)).Count);

        // The same lines with another rate are another form, and what was read is old.
        await RefusedAsync(HttpStatusCode.Conflict, world.Admin, id, form with { Rates = [new("USD", 42)] }, SalePriceRules.StaleMessage);
        await RefusedAsync(HttpStatusCode.Conflict, world.Admin, id, Usd(42, Lines(slip, p), replace: true), SalePriceRules.StaleMessage);
        // Somebody else who typed the same did not write it.
        using var colleague = await world.OperatorAsync(Writer);
        await RefusedAsync(HttpStatusCode.Conflict, colleague, id, form, SalePriceRules.StaleMessage);
    }

    [Fact]
    public async Task The_same_form_twice_at_once_is_written_once_and_of_two_rates_one_wins()
    {
        var (world, _, p, customer) = await StockedAsync(2);
        for (var round = 0; round < 10; round++)
        {
            var same = round % 2 == 0;
            var sale = await SellAsync(world, customer, [.. p.Select(x => new OperationLine(x, 1, UnitPrice: 5, Currency: "USD"))]);
            var slip = await SlipAsync(world.Admin, sale.DeliveryNoteId!.Value);

            var responses = await StartLine.RunAsync(2, i => SendAsync(world.Admin, slip.Header.Id, Usd(same ? 41 : 41 + i, Lines(slip, i == 0 ? p : [p[1], p[0]]))));

            Assert.Equal([HttpStatusCode.OK, same ? HttpStatusCode.OK : HttpStatusCode.Conflict], responses.Select(r => r.StatusCode).Order());
            var written = await CorrectionsAsync(world, sale.MovementId);
            Assert.Equal((2, 1), (written.Count, written.Select(c => c.Rate).Distinct().Count()));
            foreach (var response in responses)
            {
                response.Dispose();
            }
        }
    }

    [Fact]
    public async Task A_rate_that_is_there_changes_only_when_asked()
    {
        var (world, _, p, customer) = await StockedAsync(2);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD", Rate: 40), new OperationLine(p[1], 1, UnitPrice: 5, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        var slip = await SlipAsync(world.Admin, id);

        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, id, Usd(41, Lines(slip, p)), SalePriceRules.HasRateMessage);
        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        // The rate it has already needs no row.
        var after = await WrittenAsync(world.Admin, id, Usd(40, Lines(slip, p)));
        Assert.Equal([0, 1], p.Select(x => after.Lines.Single(l => l.ProductId == x).PriceSequence));
        after = await WrittenAsync(world.Admin, id, Usd(41, Lines(after, p), replace: true));
        Assert.Equal([(41m, 5m), (41m, 5m)], after.Lines.Select(l => (l.Rate!.Value, l.UnitPrice!.Value)));
    }

    [Fact]
    public async Task Only_who_may_change_a_written_price_at_the_location_writes_a_rate()
    {
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        var form = Usd(41, [new(p[0], 0)]);
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        using var seller = await world.OperatorAsync([DeliveryNotePermissions.View, InventoryPermissions.PriceView]);
        using var blind = await world.OperatorAsync([DeliveryNotePermissions.View, InventoryPermissions.PriceChange]);
        using var onlooker = await world.OperatorAsync(Writer, BranchAccessLevel.View);
        using var stranger = await elsewhere.OperatorAsync(Writer);
        using var slipless = await world.OperatorAsync([InventoryPermissions.PriceView, InventoryPermissions.PriceChange]);
        using var manager = await world.OperatorAsync(Writer);

        foreach (var client in new[] { seller, blind, onlooker, stranger, slipless })
        {
            await RefusedAsync(HttpStatusCode.Forbidden, client, id, form);
        }

        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        Assert.Equal((true, false), await OfferAsync(seller));
        Assert.Equal((true, false), await OfferAsync(onlooker));
        Assert.Equal((false, false), await OfferAsync(blind));
        Assert.Equal((true, true), await OfferAsync(manager));
        await WrittenAsync(manager, id, form);

        async Task<(bool, bool)> OfferAsync(HttpClient client) => Assert.Single((await SlipAsync(client, id)).Lines) is var line ? (line.LacksRate, line.CanWriteRate) : default;
    }

    [Fact]
    public async Task What_is_no_rate_of_the_slip_is_refused()
    {
        var (world, _, p, customer) = await StockedAsync(3);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"), new OperationLine(p[1], 1, UnitPrice: 5), new OperationLine(p[2], 1));
        var id = sale.DeliveryNoteId!.Value;
        SlipRateLine[] line = [new(p[0], 0)];

        foreach (var (request, field) in new (SetSlipRatesRequest, string)[]
        {
            (new(null, line), "rates"),
            (new([new("USD", 41)], null), "lines"),
            (new([new("USD", null)], line), "rates[0].rate"),
            (Usd(0, line), "rates[0].rate"),
            (Usd(-1, line), "rates[0].rate"),
            (Usd(41.1234567m, line), "rates[0].rate"),
            (new([new("TRY", 1)], line), "rates[0].rate"),
            (new([new("GBP", 50)], line), "rates[0].currency"),
            (new([new("USD", 41), new("usd", 42)], line), "rates[1].currency"),
            (new([new("USD", 41), new("EUR", 48)], line), "rates[1].rate"),
            (new([new("EUR", 48)], line), "lines[0].productId"),
            (Usd(41, [.. line, .. line]), "lines[1].productId"),
            (Usd(41, [.. line, new(p[1], 0)]), "lines[1].productId"), // liras
            (Usd(41, [.. line, new(p[2], 0)]), "lines[1].productId"), // no price
            (Usd(41, [.. line, new(Guid.NewGuid(), 0)]), "lines[1].productId"),
        })
        {
            using var response = await SendAsync(world.Admin, id, request);
            Assert.Equal(field, (await StockOperationTestData.FieldErrorAsync(response)).Field);
        }

        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        await RefusedAsync(HttpStatusCode.NotFound, world.Admin, Guid.NewGuid(), Usd(41, line));
    }

    [Fact]
    public async Task A_cancelled_slip_takes_no_rate_and_lacks_none()
    {
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"));
        await world.ReverseAsync(sale.MovementId, "Yanlış");
        var slip = await SlipAsync(world.Admin, sale.DeliveryNoteId!.Value);

        Assert.Equal((false, false, false), (slip.Header.LacksRate, slip.Lines[0].LacksRate, slip.Lines[0].CanWriteRate));
        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, slip.Header.Id, Usd(41, Lines(slip, p)), SalePriceRules.ReversedMessage);
        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
    }

    [Fact]
    public async Task The_list_and_its_file_find_the_slips_without_a_rate_for_who_sees_prices()
    {
        var (world, _, p, customer) = await StockedAsync(2);
        var lira = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5));
        var rated = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD", Rate: 40));
        var open = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"), new OperationLine(p[1], 1, UnitPrice: 5));
        var filled = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "EUR"));
        await WrittenAsync(world.Admin, filled.DeliveryNoteId!.Value, new([new("EUR", 48)], [new(p[0], 0)]));
        var turned = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5));
        using (var foreign = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{turned.MovementId}/sale-price/{p[0]}", new SetSalePriceRequest(0, 5, Currency: "EUR"), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        }

        var undone = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"));
        await world.ReverseAsync(undone.MovementId, "Yanlış");
        using var blind = await world.OperatorAsync([DeliveryNotePermissions.View, DeliveryNotePermissions.Export]);
        var here = $"branchId={world.Branch.Id}";

        var all = await ListAsync(world.Admin, here);
        var missing = await ListAsync(world.Admin, here + "&missingRate=true");
        Assert.Equal([turned.DeliveryNoteCode!, open.DeliveryNoteCode!], missing.Items.Select(n => n.Code));
        Assert.Equal(2, missing.Total);
        Assert.Equal(missing.Items.Select(n => n.Id), all.Items.Where(n => n.LacksRate).Select(n => n.Id));
        Assert.Equal((6, true), (all.Total, all.Items.Any(n => n.Id == rated.DeliveryNoteId || n.Id == lira.DeliveryNoteId)));

        var (rows, _) = await ReportExportTests.FileAsync(world.Admin, "teslim-fisleri", here + "&missingRate=true");
        Assert.Equal([turned.DeliveryNoteCode!, open.DeliveryNoteCode!, open.DeliveryNoteCode!], ReportExportTests.Column(rows, "Fiş no"));
        Assert.Equal([DeliveryNoteTexts.NoRate, DeliveryNoteTexts.NoRate, string.Empty], ReportExportTests.Column(rows, "Kur durumu"));

        // Whether a price lacks a rate is said to nobody who may not see the price, not even by a filter.
        Assert.DoesNotContain((await ListAsync(blind, here)).Items, n => n.LacksRate);
        foreach (var address in new[] { $"/api/delivery-notes?{here}&missingRate=true", $"/api/excel/exports/teslim-fisleri?{here}&missingRate=true" })
        {
            using var refused = await blind.GetAsync(address, Ct);
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        }

        static async Task<DeliveryNoteList> ListAsync(HttpClient client, string query) =>
            (await client.GetFromJsonAsync<DeliveryNoteList>($"/api/delivery-notes?{query}", Ct))!;
    }
}
