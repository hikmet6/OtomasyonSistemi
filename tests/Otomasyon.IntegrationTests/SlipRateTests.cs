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

    /// <summary>The slip; that a rate is missing is read in SQL for its head and its list, and from the rates themselves for its lines.</summary>
    private static async Task<DeliveryNoteDetail> SlipAsync(HttpClient client, Guid id)
    {
        var slip = (await client.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{id}", Ct))!;
        Assert.Equal(slip.Lines.Any(l => l.LacksRate), slip.Header.LacksRate);
        return slip;
    }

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
        [.. slip.Lines.Where(l => products.Contains(l.ProductId)).OrderBy(l => Array.IndexOf(products, l.ProductId))
            .SelectMany(l => l.Rates.Select(r => new SlipRateLine(l.ProductId, r.Currency, l.PriceSequence)))];

    private static SetSlipRatesRequest Usd(decimal rate, SlipRateLine[] lines, bool replace = false) => new([new SlipRate("USD", rate)], lines, replace);

    private static Task<List<SalePriceCorrection>> CorrectionsAsync(StockWorld world, Guid movementId) =>
        world.InventoryAsync(db => db.SalePriceCorrections.AsNoTracking().Where(c => c.MovementId == movementId).OrderBy(c => c.Sequence).ToListAsync(Ct));

    private static async Task<IReadOnlyList<ReportAmount>> AmountsAsync(StockWorld world) =>
        (await world.Admin.ReportAsync<SaleList>($"/reports/sales/by-customer?branchId={world.Branch.Id}")).Totals.Amounts!;

    /// <summary>All the reports read of the sales of a card but the rate, to the last digit: each line, and the money of each currency.</summary>
    private static async Task<List<string>> ReportedAsync(StockWorld world, Guid[] products)
    {
        var ids = string.Join(',', products);
        return await world.InventoryAsync(db => db.Database.SqlQuery<string>($"""
            SELECT CONCAT('sale|', LineId, '|', Quantity, '|', Amount, '|', Currency) AS [Value] FROM reporting.SaleLines WHERE ProductId IN (SELECT value FROM STRING_SPLIT({ids}, ','))
            UNION ALL SELECT CONCAT('sales|', COUNT(*), '|', SUM(Amount), '|', Currency) FROM reporting.SaleLines WHERE ProductId IN (SELECT value FROM STRING_SPLIT({ids}, ',')) GROUP BY Currency
            UNION ALL SELECT CONCAT('line|', LineId, '|', Quantity, '|', EnteredQuantity, '|', EnteredUnitId, '|', UnitPrice, '|', PriceCurrency) FROM reporting.MovementLines WHERE ProductId IN (SELECT value FROM STRING_SPLIT({ids}, ','))
            UNION ALL SELECT CONCAT('lines|', SUM(UnitPrice * COALESCE(EnteredQuantity, Quantity)), '|', PriceCurrency) FROM reporting.MovementLines WHERE ProductId IN (SELECT value FROM STRING_SPLIT({ids}, ',')) GROUP BY PriceCurrency
            """).OrderBy(v => v).ToListAsync(Ct));
    }

    /// <summary>The currency and the rate of each line as the history of movements shows them, in the order of the lines.</summary>
    private static async Task<List<(string?, decimal?)>> RatesAsync(StockWorld world, Guid movementId) =>
        [.. (await world.Admin.MovementAsync(movementId)).Lines.OrderBy(l => l.LineNo).Select(l => (l.SalePrice?.Currency, l.SalePrice?.Rate))];

    private static async Task<SalePriceDetail> PricedAsync(StockWorld world, Guid movementId, Guid productId, SetSalePriceRequest request)
    {
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movementId}/sale-price/{productId}", request, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return (await response.Content.ReadFromJsonAsync<SalePriceDetail>(Ct))!;
    }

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
            Assert.Equal((true, (decimal?)null, (decimal?)null, (string?)c.Currency, (decimal?)null), (c.RateOnly, c.UnitPrice, c.PreviousUnitPrice, c.PreviousCurrency, c.PreviousRate)));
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

    /// <summary>
    /// No rate moves an amount by any digit, on no slip and in no report (design 13, review 09 I-1): not for rolls of 30.000 mm, whose
    /// price per mm times their length is not the price again, nor for a card at two prices or in two currencies.
    /// </summary>
    [Theory]
    [InlineData("two roll cards")]
    [InlineData("a box of 12")]
    [InlineData("two prices")]
    [InlineData("two currencies")]
    [InlineData("a price corrected before")]
    public async Task No_amount_of_any_report_moves_with_a_rate(string what)
    {
        var rolls = what == "two roll cards";
        var (world, unit, p, customer) = await StockedAsync(2, factor: rolls ? 30_000 : 12, stock: rolls ? 3_000_000 : 30_000);
        OperationLine[] lines = what switch
        {
            "two roll cards" => [new(p[0], 40, unit, UnitPrice: 100, Currency: "USD"), new(p[1], 40, unit, UnitPrice: 100, Currency: "USD")],
            "a box of 12" => [new(p[0], 1, unit, UnitPrice: 100, Currency: "USD"), new(p[1], 1000, unit, UnitPrice: 100, Currency: "USD")],
            "two prices" => [new(p[0], 7, unit, UnitPrice: 100, Currency: "USD"), new(p[0], 140, UnitPrice: 8.3333m, Currency: "USD"), new(p[1], 1, UnitPrice: 5, Currency: "USD")],
            "two currencies" => [new(p[0], 7, unit, UnitPrice: 100, Currency: "USD"), new(p[0], 5, UnitPrice: 9.99m, Currency: "EUR"), new(p[0], 2, UnitPrice: 300), new(p[1], 1, UnitPrice: 5, Currency: "EUR")],
            _ => [new(p[0], 7, unit, UnitPrice: 100, Currency: "USD", Rate: 39), new(p[1], 3, unit, UnitPrice: 100, Currency: "USD")],
        };
        var sale = await SellAsync(world, customer, lines);
        var id = sale.DeliveryNoteId!.Value;
        if (what == "a price corrected before")
        {
            await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(0, 101, unit, "USD"));
        }

        var (before, amounts) = (await ReportedAsync(world, p), await AmountsAsync(world));
        if (rolls)
        {
            Assert.Equal([new ReportAmount("USD", 8_000m)], amounts);
        }

        foreach (var (usd, eur) in new[] { (41.5m, 48.25m), (42.123456m, 49m) }) // the second replaces the first
        {
            var slip = await SlipAsync(world.Admin, id);
            Assert.All(slip.Lines, l => Assert.True(l.CanWriteRate));
            var asked = slip.Lines.SelectMany(l => l.Rates).Select(r => r.Currency).Distinct();
            var after = await WrittenAsync(world.Admin, id, new(
                [.. asked.Select(c => new SlipRate(c, c == "USD" ? usd : eur))], Lines(slip, p), Replace: true));

            Assert.Equal(before, await ReportedAsync(world, p));
            Assert.Equal(amounts, await AmountsAsync(world));
            Assert.False((await SlipAsync(world.Admin, id)).Header.LacksRate);
            Assert.Equal(slip.Lines.Select(l => (l.UnitPrice, l.Currency, l.HasMixedPrices)), after.Lines.Select(l => (l.UnitPrice, l.Currency, l.HasMixedPrices)));
            Assert.All(await RatesAsync(world, sale.MovementId), r => Assert.Equal(r.Item1 switch { "USD" => usd, "EUR" => eur, _ => null }, r.Item2));
        }
    }

    /// <summary>A new price ends the rate of before it, and a rate written after it goes to the new price.</summary>
    [Fact]
    public async Task A_price_written_after_a_rate_has_its_own_rate_and_takes_another_one()
    {
        var (world, roll, p, customer) = await StockedAsync(1, factor: 30_000, stock: 3_000_000);
        var sale = await SellAsync(world, customer, new OperationLine(p[0], 40, roll, UnitPrice: 100, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        await WrittenAsync(world.Admin, id, Usd(41, [new(p[0], "USD", 0)]));

        // The window opens with the price of the roll although a rate was written since, and the same price sent back is no new one.
        var same = await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(1, 100, roll, "USD", 42, " geç geldi "));
        Assert.Equal((100m, (Guid?)roll), Otomasyon.Web.Ui.Operations.SalePriceScreen.Start(same));
        Assert.Equal((0.00333333m, 42m, 2), (same.UnitPrice!.Value, same.Rate!.Value, same.Sequence));
        Assert.Equal([(true, null, 41m, 42m, "geç geldi"), (true, null, null, 41m, null)], same.History.Select(h => (h.RateOnly, h.UnitPrice, h.PreviousRate, h.Rate, h.Note)));
        Assert.Equal([new ReportAmount("USD", 4_000m)], await AmountsAsync(world));

        var priced = await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(2, 90, roll, "USD"));
        Assert.Equal((0.003m, null, 3), (priced.UnitPrice, priced.Rate, priced.Sequence));
        Assert.Equal((false, 0.00333333m, 42m), (priced.History[0].RateOnly, priced.History[0].PreviousUnitPrice!.Value, priced.History[0].PreviousRate!.Value));
        Assert.Equal([("USD", null)], await RatesAsync(world, sale.MovementId));
        var (before, slip) = (await ReportedAsync(world, p), await SlipAsync(world.Admin, id));
        Assert.True(slip.Header.LacksRate);

        await WrittenAsync(world.Admin, id, Usd(43, Lines(slip, p)));
        Assert.Equal(before, await ReportedAsync(world, p));
        Assert.Equal([("USD", 43m)], await RatesAsync(world, sale.MovementId));

        // The rate is taken away again, and the slip says so.
        await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(4, 90, roll, "USD"));
        Assert.True((await SlipAsync(world.Admin, id)).Header.LacksRate);
        Assert.Equal([("USD", null)], await RatesAsync(world, sale.MovementId));
        Assert.Equal(before, await ReportedAsync(world, p));

        // In liras now: the rates of before mean nothing.
        await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(5, 4000, roll));
        slip = await SlipAsync(world.Admin, id);
        Assert.Equal((false, false, null), (slip.Header.LacksRate, slip.Lines[0].CanWriteRate, slip.Lines[0].Rate));
        Assert.Equal([("TRY", null)], await RatesAsync(world, sale.MovementId));
    }

    /// <summary>One price at two rates is one price (review 09, M-3); the rate goes to all of its lines, over a written one only when asked.</summary>
    [Fact]
    public async Task Lines_that_differ_only_in_their_rate_have_one_price()
    {
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 10, Currency: "USD", Rate: 40), new OperationLine(p[0], 2, UnitPrice: 10, Currency: "USD"));
        var id = sale.DeliveryNoteId!.Value;
        var slip = await SlipAsync(world.Admin, id);

        var line = Assert.Single(slip.Lines);
        Assert.Equal((10m, "USD", null, false, true), (line.UnitPrice!.Value, line.Currency, line.Rate, line.HasMixedPrices, line.LacksRate));
        Assert.Equal([new DeliveryNoteRate("USD", null, true, true)], line.Rates);
        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, id, Usd(41, Lines(slip, p)), SalePriceRules.HasRateMessage);
        var after = await WrittenAsync(world.Admin, id, Usd(41, Lines(slip, p), replace: true));

        Assert.Equal([new DeliveryNoteRate("USD", 41, false, true)], after.Lines[0].Rates);
        Assert.Null(Assert.Single(await CorrectionsAsync(world, sale.MovementId)).PreviousCurrency); // there was no one rate before
    }

    /// <summary>A price holds one rate, so another price over lines with rates of their own is not written until somebody says which (review 09 fix, I-1).</summary>
    [Theory]
    [InlineData("40", "41", "10", "USD için yazılmış kurlar: 40, 41. Yeni fiyat hepsinin yerine geçer; kuru yazın.")]
    [InlineData("40", null, "10", "USD için yazılmış kurlar: 40, bir bölümünde yok. Yeni fiyat hepsinin yerine geçer; kuru yazın.")]
    [InlineData("40", "40", "9", "USD için yazılmış kurlar: 40. Yeni fiyat hepsinin yerine geçer; kuru yazın.")] // two prices: the window had none to show, nor their rate
    public async Task A_new_price_without_a_rate_never_empties_the_rates_of_the_lines(string first, string? second, string secondPrice, string message)
    {
        static decimal Number(string text) => decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 10, Currency: "USD", Rate: Number(first)),
            new OperationLine(p[0], 2, UnitPrice: Number(secondPrice), Currency: "USD", Rate: second is null ? null : Number(second)));
        var before = await RatesAsync(world, sale.MovementId);

        using (var refused = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{sale.MovementId}/sale-price/{p[0]}", new SetSalePriceRequest(0, 11, Currency: "USD"), Ct))
        {
            Assert.Equal((HttpStatusCode.BadRequest, ("rate", message)), (refused.StatusCode, await StockOperationTestData.FieldErrorAsync(refused)));
        }

        Assert.Empty(await CorrectionsAsync(world, sale.MovementId));
        Assert.Equal(before, await RatesAsync(world, sale.MovementId));
        var read = (await world.Admin.GetFromJsonAsync<SalePriceDetail>($"/api/stock/movements/{sale.MovementId}/sale-price/{p[0]}", Ct))!;
        Assert.Null(read.Rate);
        Assert.Equal(before.Select(r => r.Item2).Distinct().Order(), Assert.Single(read.Rates).Rates.Order());

        var written = await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(0, 11, Currency: "USD", Rate: 42));
        Assert.Equal((11m, 42m, secondPrice == "10" && first != second), (written.UnitPrice!.Value, written.Rate!.Value, Assert.Single(written.History).HadDifferentRates));

        // In another currency the rates of the dollar mean nothing, and a rate the window showed may be taken away.
        await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(1, 11, Currency: "USD"));
        await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(2, 10, Currency: "EUR"));
    }

    /// <summary>
    /// One rule in three texts (review 09 fix, M-3): the marks of the list and its filter are SQL, the slip counts in code, the history reads
    /// the view of the reports. After every write of a long series they say the same.
    /// </summary>
    [Fact]
    public async Task The_list_the_filter_the_slip_and_the_view_agree_after_every_write()
    {
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, UnitPrice: 10, Currency: "USD", Rate: 40), new OperationLine(p[0], 2, UnitPrice: 10, Currency: "USD"));
        var (id, sequence) = (sale.DeliveryNoteId!.Value, 0);
        await SaysAsync(lacks: true, ("USD", 40), ("USD", null));

        await RateAsync("USD", 41);
        await SaysAsync(lacks: false, ("USD", 41), ("USD", 41));
        await PriceAsync(11, "USD", null); // the window showed 41 and it was taken out
        await SaysAsync(lacks: true, ("USD", null), ("USD", null));
        await RateAsync("USD", 42);
        await SaysAsync(lacks: false, ("USD", 42), ("USD", 42));
        await PriceAsync(11, "USD", null); // the same price: a rate alone, and empty
        await SaysAsync(lacks: true, ("USD", null), ("USD", null));
        await PriceAsync(9, "EUR", null);
        await SaysAsync(lacks: true, ("EUR", null), ("EUR", null));
        await RateAsync("EUR", 48);
        await SaysAsync(lacks: false, ("EUR", 48), ("EUR", 48));
        await PriceAsync(11, "USD", null); // the 42 of before belongs to the price of before
        await SaysAsync(lacks: true, ("USD", null), ("USD", null));
        await PriceAsync(12, "USD", 43);
        await SaysAsync(lacks: false, ("USD", 43), ("USD", 43));
        await PriceAsync(500, null, null);
        await SaysAsync(lacks: false, ("TRY", null), ("TRY", null));

        Task RateAsync(string currency, decimal rate) => WrittenAsync(world.Admin, id, new([new(currency, rate)], [new(p[0], currency, sequence++)], Replace: true));

        Task PriceAsync(decimal price, string? currency, decimal? rate) =>
            PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(sequence++, price, Currency: currency, Rate: rate));

        async Task SaysAsync(bool lacks, params (string?, decimal?)[] rates)
        {
            Assert.Equal(rates, await RatesAsync(world, sale.MovementId));
            var slip = await SlipAsync(world.Admin, id); // its head is read in SQL and compared there
            Assert.Equal(lacks, slip.Header.LacksRate);
            Assert.Equal(sequence, slip.Lines[0].PriceSequence);
            var here = $"/api/delivery-notes?branchId={world.Branch.Id}";
            Assert.Equal(lacks, Assert.Single((await world.Admin.GetFromJsonAsync<DeliveryNoteList>(here, Ct))!.Items).LacksRate);
            Assert.Equal(lacks ? 1 : 0, (await world.Admin.GetFromJsonAsync<DeliveryNoteList>(here + "&missingRate=true", Ct))!.Total);
        }
    }

    /// <summary>A form of before the currency was asked for gets no answer about a lira price that is none.</summary>
    [Fact]
    public async Task A_line_without_its_currency_is_told_that_the_page_is_old()
    {
        var (world, _, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 10, Currency: "USD"));
        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, sale.DeliveryNoteId!.Value, Usd(41, [new(p[0], null, 0)]), SalePriceRules.CurrencyMissingMessage);
    }

    [Fact]
    public async Task The_last_sale_price_has_the_rate_that_stands()
    {
        var (world, box, p, customer) = await StockedAsync(1);
        var sale = await SellAsync(world, customer,
            new OperationLine(p[0], 1, box, UnitPrice: 100, Currency: "USD", Rate: 40), new OperationLine(p[0], 2, box, UnitPrice: 100, Currency: "USD"), new OperationLine(p[0], 1));

        async Task<(decimal, string, decimal?, decimal?)> LastAsync() =>
            (await world.Admin.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={customer}&productId={p[0]}", Ct))!.Price is { } last
                ? (last.UnitPrice, last.Currency, last.Rate, last.Quantity) : default;
        Assert.Equal((100m, "USD", null, 2m), await LastAsync());

        await WrittenAsync(world.Admin, sale.DeliveryNoteId!.Value, Usd(41, [new(p[0], "USD", 0)], replace: true));
        Assert.Equal((100m, "USD", 41m, 3m), await LastAsync()); // one rate for all of them, and the line without a price has none

        await PricedAsync(world, sale.MovementId, p[0], new SetSalePriceRequest(1, 110, box, "USD", 42));
        Assert.Equal((42m, 37m), ((await LastAsync()).Item3, (await LastAsync()).Item4));
        await WrittenAsync(world.Admin, sale.DeliveryNoteId!.Value, Usd(43, [new(p[0], "USD", 2)], replace: true));
        Assert.Equal((9.16666667m, "USD", 43m, 37m), await LastAsync());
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
        await WrittenAsync(world.Admin, slip.Header.Id, new([new("EUR", 49)], [new(p[0], "EUR", 1)], Replace: true));

        Assert.All((await world.Admin.MovementAsync(sale.MovementId)).Lines, l => Assert.Equal(new ReportPrice(1400, "EUR", 49), l.SalePrice));
        Assert.Equal(amounts, await AmountsAsync(world));
        Assert.Equal([new ReportAmount("EUR", 2800m)], amounts);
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
        var form = Usd(41, [new(p[0], "USD", 0)]);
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
        SlipRateLine[] line = [new(p[0], "USD", 0)];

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
            (Usd(41, [.. line, new(p[1], "TRY", 0)]), "lines[1].productId"),
            (Usd(41, [.. line, new(p[1], null, 0)]), "lines[1].productId"),
            (Usd(41, [.. line, new(p[1], "USD", 0)]), "lines[1].productId"), // sold in liras
            (Usd(41, [.. line, new(p[2], "USD", 0)]), "lines[1].productId"), // no price
            (Usd(41, [.. line, new(Guid.NewGuid(), "USD", 0)]), "lines[1].productId"),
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
        await RefusedAsync(HttpStatusCode.BadRequest, world.Admin, slip.Header.Id, Usd(41, [new(p[0], "USD", 0)]), SalePriceRules.ReversedMessage);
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
        await WrittenAsync(world.Admin, filled.DeliveryNoteId!.Value, new([new("EUR", 48)], [new(p[0], "EUR", 0)]));
        var turned = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5));
        using (var foreign = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{turned.MovementId}/sale-price/{p[0]}", new SetSalePriceRequest(0, 5, Currency: "EUR"), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, foreign.StatusCode);
        }

        var both = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"), new OperationLine(p[0], 1, UnitPrice: 6, Currency: "EUR"));
        await WrittenAsync(world.Admin, both.DeliveryNoteId!.Value, new([new("USD", 41.5m), new("EUR", 48)], [new(p[0], "USD", 0), new(p[0], "EUR", 0)]));
        var undone = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"));
        await world.ReverseAsync(undone.MovementId, "Yanlış");
        var partly = await SellAsync(world, customer, new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD", Rate: 40), new OperationLine(p[0], 1, UnitPrice: 5, Currency: "USD"));
        await world.ReverseAsync(partly.MovementId, "Yanlış");
        using var blind = await world.OperatorAsync([DeliveryNotePermissions.View, DeliveryNotePermissions.Export]);
        var here = $"branchId={world.Branch.Id}";

        var all = await ListAsync(world.Admin, here);
        var missing = await ListAsync(world.Admin, here + "&missingRate=true");
        Assert.Equal([turned.DeliveryNoteCode!, open.DeliveryNoteCode!], missing.Items.Select(n => n.Code));
        Assert.Equal(2, missing.Total);
        Assert.Equal(missing.Items.Select(n => n.Id), all.Items.Where(n => n.LacksRate).Select(n => n.Id));
        Assert.Equal((8, true), (all.Total, all.Items.Any(n => n.Id == rated.DeliveryNoteId || n.Id == lira.DeliveryNoteId)));

        var (rows, _) = await ReportExportTests.FileAsync(world.Admin, "teslim-fisleri", here + "&missingRate=true");
        Assert.Equal([turned.DeliveryNoteCode!, open.DeliveryNoteCode!, open.DeliveryNoteCode!], ReportExportTests.Column(rows, "Fiş no"));
        Assert.Equal([DeliveryNoteTexts.NoRate, DeliveryNoteTexts.NoRate, string.Empty], ReportExportTests.Column(rows, "Kur durumu"));
        (rows, _) = await ReportExportTests.FileAsync(world.Admin, "teslim-fisleri", here);
        Assert.Equal(
            new Dictionary<string, string>
            {
                [lira.DeliveryNoteCode!] = "", [rated.DeliveryNoteCode!] = "", [open.DeliveryNoteCode!] = DeliveryNoteTexts.NoRate + "|", [filled.DeliveryNoteCode!] = "",
                [turned.DeliveryNoteCode!] = DeliveryNoteTexts.NoRate, [both.DeliveryNoteCode!] = "USD 41,5 · EUR 48",
                [undone.DeliveryNoteCode!] = "", [partly.DeliveryNoteCode!] = "", // a cancelled slip lacks nothing
            },
            ReportExportTests.Column(rows, "Fiş no").Zip(ReportExportTests.Column(rows, "Kur durumu")).GroupBy(r => r.First)
                .ToDictionary(g => g.Key, g => string.Join('|', g.Select(r => r.Second).OrderDescending(StringComparer.Ordinal))));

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
