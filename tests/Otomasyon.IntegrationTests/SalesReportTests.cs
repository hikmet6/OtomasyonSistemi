using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Parties.Contracts;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Sales;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The sales reports of T2-11: Müşteri × Ürün, Ürün × Müşteri and Eşdeğer Grup Satışı. What counts as a sale, when, for how
/// much money, and who sees which of it.
/// </summary>
public sealed class SalesReportTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    private static readonly string[] Endpoints = ["by-customer", "by-product", "groups"];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<SaleList> PairsAsync(HttpClient client, string query, string endpoint = "by-customer") =>
        client.ReportAsync<SaleList>($"/reports/sales/{endpoint}?{query}");

    private static Task<SaleGroupList> GroupsAsync(HttpClient client, string query) => client.ReportAsync<SaleGroupList>($"/reports/sales/groups?{query}");

    /// <summary>The quantity and the liras of a report's totals line; both 0 when nothing was sold.</summary>
    private static (decimal Quantity, decimal Lira) Sum(SaleTotals totals) =>
        (totals.Quantities.Sum(q => q.Quantity), totals.Amounts!.Where(a => a.Currency == "TRY").Sum(a => a.Amount));

    /// <summary>The totals line of all three reports, which must be the same one.</summary>
    private static async Task<(decimal Quantity, decimal Lira)> TotalsAsync(StockWorld world, string query = "")
    {
        var filter = $"branchId={world.Branch.Id}&{query}";
        var sums = new[]
        {
            Sum((await PairsAsync(world.Admin, filter)).Totals),
            Sum((await PairsAsync(world.Admin, filter, "by-product")).Totals),
            Sum((await GroupsAsync(world.Admin, filter)).Totals),
        };
        return Assert.Single(sums.Distinct());
    }

    private async Task<T> AtAsync<T>(string moment, Func<Task<T>> work)
    {
        factory.Clock.Offset = DateTimeOffset.Parse(moment, System.Globalization.CultureInfo.InvariantCulture) - DateTimeOffset.UtcNow;
        try
        {
            return await work();
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    private Task<StockWorld> WorldAsync(params string[] shelves) => StockWorld.CreateAsync(factory, true, shelves.Length == 0 ? ["AA01"] : shelves);

    private static Task<PostedMovement> SellAsync(
        StockWorld world, Guid productId, decimal quantity, Guid? customerId, LinePrice? price = null, Guid? unitId = null, string? bin = null) =>
        world.PostedAsync(new PostingRequest(
            MovementKind.Sale,
            [new PostingLine(productId, quantity, unitId, From: new StockSource(world.Branch.Id, bin is null ? null : world.Bin(bin).Id), Price: price)],
            PartyId: customerId));

    private static async Task<Guid> CustomerAsync(StockWorld world, string? title = null) =>
        (await world.Admin.PostAsync<PartySummary>(
            "/api/parties", new SavePartyRequest(title ?? CatalogTestData.NewName("Cari"), PartyKind.Company, IsCustomer: true))).Id;

    private static async Task ReversedAsync(StockWorld world, Guid movementId)
    {
        var reversal = await world.ReverseAsync(movementId, "Yanlış girildi");
        Assert.True(reversal.Succeeded, reversal.Failure?.ToString());
    }

    /// <summary>Reserves goods for the customer and hands them over: the movement of the delivery.</summary>
    private static async Task<Guid> DeliveredAsync(StockWorld world, Guid customerId, OperationLine line)
    {
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, line))).Order.Header.Id;
        return (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!.MovementId;
    }

    // ---- What counts as a sale -----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_reversed_sale_and_delivery_are_in_no_total()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        await SellAsync(world, product.Id, 2, customer, new LinePrice(50));
        var sale = await SellAsync(world, product.Id, 10, customer, new LinePrice(50));
        var delivery = await DeliveredAsync(world, customer, new OperationLine(product.Id, 3, UnitPrice: 40));
        var before = await TotalsAsync(world);

        await ReversedAsync(world, sale.MovementId);
        await ReversedAsync(world, delivery);

        Assert.Equal((15m, 720m), before);
        Assert.Equal((2m, 100m), await TotalsAsync(world));
        var row = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((2m, 1), (row.Quantity, row.SaleCount));
        var group = Assert.Single((await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((2m, 1), (group.Quantity, group.SaleCount));
    }

    [Fact]
    public async Task A_sale_undone_next_month_leaves_its_own_month_and_periods_still_add_up()
    {
        const string january = "from=2026-01-01&to=2026-01-31";
        const string february = "from=2026-02-01&to=2026-02-28";
        var world = await WorldAsync();
        var product = await world.BearingAsync("6004 2RS " + Guid.NewGuid().ToString("N")[..4]);
        var ayse = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        var wrong = await AtAsync("2026-01-28T09:00:00Z", () => SellAsync(world, product.Id, 10, ayse, new LinePrice(50)));
        var before = (await TotalsAsync(world, january), await TotalsAsync(world, february));

        await AtAsync("2026-02-03T09:00:00Z", async () =>
        {
            await ReversedAsync(world, wrong.MovementId);
            return await SellAsync(world, product.Id, 8, ayse, new LinePrice(50));
        });

        Assert.Equal(((10m, 500m), (0m, 0m)), before);
        var (first, second, all) = (await TotalsAsync(world, january), await TotalsAsync(world, february), await TotalsAsync(world));
        Assert.Equal(((0m, 0m), (8m, 400m)), (first, second));
        Assert.Equal((first.Quantity + second.Quantity, first.Lira + second.Lira), all);
    }

    [Fact]
    public async Task Only_sales_and_deliveries_count()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Source;
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "A-01", 60);
        await SellAsync(world, product.Id, 2, customer, new LinePrice(10), bin: "A-01");
        await DeliveredAsync(world, customer, new OperationLine(product.Id, 3, UnitPrice: 10));

        // Everything else that takes goods out, brings them back or moves them.
        await route.PickedAsync(product.Id, 8);
        await route.SentAsync(product.Id, 8);
        await route.ReceivedAsync(product.Id, 5);
        await world.PostedAsync(new PostingRequest(MovementKind.TransferLoss,
            [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id, Document: route.Document))], Reason: "Yolda düşmüş", Document: route.Document));
        await world.PostedAsync(new PostingRequest(MovementKind.Waste, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)], Reason: "Kırık"));
        await world.PostedAsync(new PostingRequest(MovementKind.InternalUse, [StockWorld.Out(product.Id, 1, world.Bin("A-01").Id)]));
        await world.MoveAsync(product.Id, "A-01", "A-02", 6);
        await world.ReserveAsync(product.Id, "A-01", 1);
        await world.DamageAsync(product.Id, "A-01", 1);
        await world.CountedAndApprovedAsync("A-02", CountTestData.Pile(product.Id, 4, world.Boxed));
        var receipt = ReceiptMovementTests.NewReceipt();
        await world.PostedAsync(new PostingRequest(MovementKind.GoodsReceipt,
            [new PostingLine(product.Id, 3, To: new StockTarget(world.Area(BinKind.Damaged).Id, Document: receipt), Batch: world.Bought())], Document: receipt));
        await world.PostedAsync(new PostingRequest(MovementKind.SupplierReturn,
            [new PostingLine(product.Id, 3, From: new StockSource(world.Branch.Id, Document: receipt))], PartyId: world.Supplier.Id, Document: receipt));

        await using var scope = factory.Services.CreateAsyncScope();
        var kinds = await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().MovementLines
            .Where(l => l.ProductId == product.Id).Select(l => l.Kind).Distinct().ToListAsync(Ct);
        Assert.Superset(
            new HashSet<MovementKind>
            {
                MovementKind.Sale, MovementKind.Deliver, MovementKind.TransferDispatch, MovementKind.TransferReceipt, MovementKind.TransferLoss, MovementKind.Waste,
                MovementKind.InternalUse, MovementKind.CountAdjustment, MovementKind.SupplierReturn, MovementKind.Move, MovementKind.Reserve, MovementKind.Pick,
            },
            kinds.ToHashSet());
        foreach (var endpoint in Endpoints[..2])
        {
            var row = Assert.Single((await PairsAsync(world.Admin, $"productId={product.Id}", endpoint)).Items);
            Assert.Equal((5m, 2, customer), (row.Quantity, row.SaleCount, row.PartyId));
        }

        Assert.Equal((5m, 50m), await TotalsAsync(world));
        Assert.Equal((0m, 0m), await TotalsAsync(route.Target));
    }

    // ---- Who sees what -------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Totals_keep_to_the_users_locations_and_another_location_is_403()
    {
        var depot = await WorldAsync();
        var shop = await StockWorld.CreateAsync(factory, depot.Admin, true, "AA01");
        var product = await depot.BearingAsync();
        var customer = await CustomerAsync(depot);
        await depot.ReceiveAsync(product.Id, "AA01", 20);
        await shop.ReceiveAsync(product.Id, "AA01", 20);
        await SellAsync(depot, product.Id, 5, customer, new LinePrice(10));
        await SellAsync(shop, product.Id, 7, customer, new LinePrice(20));
        using var seller = await shop.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.PriceView], BranchAccessLevel.View);

        foreach (var endpoint in Endpoints[..2])
        {
            var all = await PairsAsync(depot.Admin, $"productId={product.Id}", endpoint);
            Assert.Equal((12m, 190m, 1), (all.Totals.Quantities.Single().Quantity, all.Totals.Amounts!.Single().Amount, all.Total));
            foreach (var query in new[] { "", $"branchId={shop.Branch.Id}" })
            {
                var seen = await PairsAsync(seller, query, endpoint);
                var row = Assert.Single(seen.Items);
                Assert.Equal((7m, 1, 140m), (row.Quantity, row.SaleCount, row.Amounts!.Single().Amount));
                Assert.Equal((7m, 140m), Sum(seen.Totals));
            }
        }

        var groups = await GroupsAsync(seller, "");
        var group = Assert.Single(groups.Items);
        Assert.Equal((7m, 7m, 1), (group.Quantity, group.Members.Single().Quantity, group.SaleCount));
        Assert.Equal((7m, 140m), Sum(groups.Totals));
        foreach (var endpoint in Endpoints)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await seller.RefusedAsync($"/reports/sales/{endpoint}?branchId={depot.Branch.Id}")).Status);
        }
    }

    [Fact]
    public async Task A_user_without_access_gets_an_empty_report()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await SellAsync(world, product.Id, 1, await CustomerAsync(world), new LinePrice(10));
        var (_, nowhere) = await factory.SignedInWithAsync(
            world.Admin, "yersiz." + Guid.NewGuid().ToString("N")[..8], [InventoryPermissions.MovementsView, InventoryPermissions.PriceView]);
        using var unpermitted = await world.OperatorAsync([InventoryPermissions.StockView, InventoryPermissions.PriceView]);

        foreach (var endpoint in Endpoints[..2])
        {
            var pairs = await PairsAsync(nowhere, "", endpoint);
            Assert.Empty(pairs.Items);
            Assert.Equal((0, 0, 0, (int?)0), (pairs.Total, pairs.Totals.Quantities.Count, pairs.Totals.Amounts!.Count, pairs.Totals.UnpricedLines));
        }

        var groups = await GroupsAsync(nowhere, "");
        Assert.Empty(groups.Items);
        Assert.Equal((0, 0), (groups.Total, groups.Totals.Quantities.Count));
        foreach (var endpoint in Endpoints)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await unpermitted.RefusedAsync($"/reports/sales/{endpoint}")).Status);
        }
    }

    [Fact]
    public async Task Without_price_view_amounts_and_unpriced_counts_are_not_on_the_wire()
    {
        string[] money = ["\"amounts\"", "\"amount\"", "\"unpricedLines\"", "\"currency\"", "TRY", "137.25", "274.5"];
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await SellAsync(world, product.Id, 2, customer, new LinePrice(137.25m));
        await SellAsync(world, product.Id, 1, customer);
        using var plain = await world.OperatorAsync([InventoryPermissions.MovementsView], BranchAccessLevel.View);
        using var priced = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.PriceView], BranchAccessLevel.View);
        var (_, nowhere) = await factory.SignedInWithAsync(world.Admin, "yersiz." + Guid.NewGuid().ToString("N")[..8], [InventoryPermissions.MovementsView]);

        foreach (var endpoint in Endpoints)
        {
            var hidden = await plain.TextAsync($"/reports/sales/{endpoint}");
            var empty = await nowhere.TextAsync($"/reports/sales/{endpoint}");
            var shown = await priced.TextAsync($"/reports/sales/{endpoint}");
            Assert.Contains("\"quantity\":3", hidden, StringComparison.Ordinal);
            Assert.DoesNotContain(money, text => hidden.Contains(text, StringComparison.Ordinal));
            Assert.DoesNotContain(money, text => empty.Contains(text, StringComparison.Ordinal));
            Assert.All(["\"amounts\":[{\"currency\":\"TRY\",\"amount\":274.5", "\"unpricedLines\":1"], text => Assert.Contains(text, shown, StringComparison.Ordinal));
        }
    }

    // ---- Money ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Amounts_are_kept_per_currency_and_unpriced_lines_counted()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        await SellAsync(world, product.Id, 5, customer, new LinePrice(2, "USD", 41));
        await SellAsync(world, product.Id, 10, customer, new LinePrice(50));
        await SellAsync(world, product.Id, 3, customer);

        ReportAmount[] amounts = [new("TRY", 500), new("USD", 10)];
        foreach (var endpoint in Endpoints[..2])
        {
            var list = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}", endpoint);
            var row = Assert.Single(list.Items);
            Assert.Equal((18m, 3, (int?)1), (row.Quantity, row.SaleCount, row.UnpricedLines));
            Assert.Equal(amounts, row.Amounts);
            Assert.Equal(amounts, list.Totals.Amounts);
            Assert.Equal(1, list.Totals.UnpricedLines);
        }

        var groups = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");
        var group = Assert.Single(groups.Items);
        Assert.Equal((18m, 3, (int?)1), (group.Quantity, group.SaleCount, group.UnpricedLines));
        Assert.Equal(amounts, group.Amounts);
        Assert.Equal(amounts, groups.Totals.Amounts);
    }

    /// <summary>One sale is one sale, however many prices its lines have: the counts of the currencies are never added up.</summary>
    [Fact]
    public async Task A_sale_with_the_same_card_in_two_currencies_and_without_a_price_counts_once()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(
            StockOperationTestData.NewKey(),
            [new OperationLine(product.Id, 10, UnitPrice: 50), new OperationLine(product.Id, 5, UnitPrice: 2, Currency: "USD", Rate: 41), new OperationLine(product.Id, 3)],
            world.Branch.Id, customer));

        ReportAmount[] amounts = [new("TRY", 500), new("USD", 10)];
        foreach (var endpoint in Endpoints[..2])
        {
            var list = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}", endpoint);
            var row = Assert.Single(list.Items);
            Assert.Equal((18m, 1, (int?)1), (row.Quantity, row.SaleCount, row.UnpricedLines));
            Assert.Equal(amounts, row.Amounts);
            Assert.Equal(amounts, list.Totals.Amounts);
            Assert.Equal(1, list.Totals.UnpricedLines);
        }

        var groups = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");
        var group = Assert.Single(groups.Items);
        Assert.Equal((18m, 1, (int?)1), (group.Quantity, group.SaleCount, group.UnpricedLines));
        Assert.Equal(amounts, group.Amounts);
        Assert.Equal(18m, Assert.Single(group.Members).Quantity);
    }

    [Fact]
    public async Task A_price_of_zero_is_a_price()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await SellAsync(world, product.Id, 4, await CustomerAsync(world), new LinePrice(0));

        var list = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}");

        var row = Assert.Single(list.Items);
        Assert.Equal((new ReportAmount("TRY", 0), (int?)0), (Assert.Single(row.Amounts!), row.UnpricedLines));
        Assert.Equal((new ReportAmount("TRY", 0), (int?)0), (Assert.Single(list.Totals.Amounts!), list.Totals.UnpricedLines));
    }

    [Fact]
    public async Task A_corrected_price_is_the_one_summed()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 50);
        var sale = await AtAsync("2026-02-03T09:00:00Z", () => SellAsync(world, product.Id, 8, customer, new LinePrice(50)));
        await CorrectAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(0, 60));
        await CorrectAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(1, 55));

        Assert.Equal((8m, 440m), await TotalsAsync(world, "from=2026-02-01&to=2026-02-28"));
        Assert.Equal((8m, 440m), await TotalsAsync(world));

        await CorrectAsync(world, sale.MovementId, product.Id, new SetSalePriceRequest(2, 2, Currency: "EUR", Rate: 48));
        Assert.Equal([new ReportAmount("EUR", 16)], (await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Totals.Amounts);
    }

    /// <summary>A correction is kept per base unit, so its amount is that price times the base quantity, whatever unit the sale was entered in.</summary>
    [Fact]
    public async Task A_corrected_price_of_a_sale_in_a_small_unit_or_a_box_sums_the_exact_amount()
    {
        var world = await WorldAsync();
        var millimetre = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Milimetre"));
        var belt = await world.Admin.CreateProductAsync(new SaveProductRequest(
            world.Grease.Id, null, world.Brand.Id, "KAYIS-" + Guid.NewGuid().ToString("N")[..8], null, world.Metre.Id, Units: [new ProductUnit(millimetre.Id, 0.001m)]));
        await world.ReceiveAsync(belt.Id, "AA01", 100);
        var expected = new Dictionary<Guid, (decimal Quantity, decimal Amount)>();
        foreach (var (perMetre, amount) in new[] { (1.25m, 12.5m), (185.75m, 1857.5m), (0.04m, 0.4m) })
        {
            var customer = await CustomerAsync(world);
            var sale = await SellAsync(world, belt.Id, 10_000, customer, unitId: millimetre.Id);
            await CorrectAsync(world, sale.MovementId, belt.Id, new SetSalePriceRequest(0, perMetre));
            expected[customer] = (10, amount);
        }

        // Not corrected: the price written is per entered unit.
        var written = await CustomerAsync(world);
        await SellAsync(world, belt.Id, 10_000, written, new LinePrice(0.0125m), millimetre.Id);
        expected[written] = (10, 125);

        var (product, box) = await BoxedAsync(world);
        var boxes = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 24);
        await CorrectAsync(world, (await SellAsync(world, product.Id, 2, boxes, new LinePrice(100), box)).MovementId, product.Id, new SetSalePriceRequest(0, 120, box));
        expected[boxes] = (24, 240);

        Assert.Equal(expected, await AmountsAsync());

        // A price nobody meant, per millimetre, on the most metres the ledger takes: the report still opens.
        var absurd = await CustomerAsync(world);
        await world.ReceiveAsync(belt.Id, "AA01", 999_999_999);
        await CorrectAsync(
            world, (await SellAsync(world, belt.Id, 999_999_999, absurd)).MovementId, belt.Id, new SetSalePriceRequest(0, 999_999_999, millimetre.Id));
        expected[absurd] = (999_999_999, 999_999_998_000_000_001_000m);
        Assert.Equal(expected, await AmountsAsync());

        async Task<Dictionary<Guid, (decimal Quantity, decimal Amount)>> AmountsAsync() =>
            (await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items.ToDictionary(r => r.PartyId!.Value, r => (r.Quantity, r.Amounts!.Single().Amount));
    }

    /// <summary>
    /// <c>SaleLines</c> reads the ledger itself, past <c>MovementLines</c>: what a sale is, when and where it was, whose it
    /// is, whether it has a price and in which currency must still be the same in both.
    /// </summary>
    [Fact]
    public async Task The_sale_lines_are_the_movement_lines_of_the_sales_that_stand()
    {
        var world = await WorldAsync("AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 60);
        await world.ReceiveAsync(product.Id, "AA02", 5);
        await SellAsync(world, product.Id, 62, customer, new LinePrice(2, "USD", 41));
        await world.ReceiveAsync(product.Id, "AA01", 60);
        await SellAsync(world, product.Id, 1, null);
        await SellAsync(world, product.Id, 1, customer, new LinePrice(0));
        await DeliveredAsync(world, customer, new OperationLine(product.Id, 3, UnitPrice: 40));
        var corrected = await SellAsync(world, product.Id, 4, customer);
        await CorrectAsync(world, corrected.MovementId, product.Id, new SetSalePriceRequest(0, 7));
        await CorrectAsync(world, corrected.MovementId, product.Id, new SetSalePriceRequest(1, 3, Currency: "EUR", Rate: 48));
        var delivery = await DeliveredAsync(world, customer, new OperationLine(product.Id, 2, UnitPrice: 40));
        await CorrectAsync(world, delivery, product.Id, new SetSalePriceRequest(0, 5, Currency: "USD", Rate: 41));
        await ReversedAsync(world, (await SellAsync(world, product.Id, 5, customer, new LinePrice(1))).MovementId);
        await ReversedAsync(world, await DeliveredAsync(world, customer, new OperationLine(product.Id, 6, UnitPrice: 1)));

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var ledger = (await db.MovementLines
                .Where(l => l.ProductId == product.Id && (l.Kind == MovementKind.Sale || l.Kind == MovementKind.Deliver) && l.ReversedByMovementId == null)
                .ToListAsync(Ct))
            .Select(l => (l.LineId, l.MovementId, l.CreatedAt, l.BranchId, l.PartyId, l.Quantity, Currency: l.UnitPrice is null ? null : l.PriceCurrency ?? "TRY",
                Amount: l.UnitPrice * l.Quantity))
            .ToHashSet();
        var sold = (await db.SaleLines.Where(l => l.ProductId == product.Id).ToListAsync(Ct))
            .Select(l => (l.LineId, l.MovementId, l.CreatedAt, l.BranchId, l.PartyId, l.Quantity, l.Currency, l.Amount))
            .ToHashSet();

        Assert.Equal(7, sold.Count);
        Assert.Equal(["EUR 12", "TRY 0", "TRY 120", "USD 10", "USD 124", "none"], sold
            .GroupBy(l => (l.MovementId, l.Currency))
            .Select(m => m.Key.Currency is { } currency ? FormattableString.Invariant($"{currency} {m.Sum(l => l.Amount):0.##}") : "none")
            .Order(StringComparer.Ordinal));
        Assert.Equal(ledger, sold);
    }

    private static async Task CorrectAsync(StockWorld world, Guid movementId, Guid productId, SetSalePriceRequest request)
    {
        using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{movementId}/sale-price/{productId}", request, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
    }

    private static async Task<(ProductSummary Product, Guid Box)> BoxedAsync(StockWorld world, decimal factor = 12)
    {
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Kutu"));
        return (await world.BearingAsync(units: [new ProductUnit(box.Id, factor)]), box.Id);
    }

    [Fact]
    public async Task A_box_sale_split_over_two_shelves_sums_the_right_amount_and_counts_once()
    {
        var world = await WorldAsync("AA01", "AA02");
        var (product, box) = await BoxedAsync(world);
        var customer = await CustomerAsync(world);

        // Three boxes of 12 at 100: 20 pieces from one shelf and 16 from the other, neither a whole number of boxes.
        await world.ReceiveAsync(product.Id, "AA01", 20, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(product.Id, "AA02", 16, new DateOnly(2026, 1, 2));
        var split = await SellAsync(world, product.Id, 3, customer, new LinePrice(100), box);
        var written = (await world.MovementAsync(split.MovementId)).Lines;
        Assert.Equal([16m, 20m], written.Select(l => l.Quantity).Order());
        Assert.All(written, l => Assert.Equal((box, (decimal?)null), (l.EnteredUnitId, l.EnteredQuantity)));

        var row = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((36m, 1, new ReportAmount("TRY", 300), (int?)0), (row.Quantity, row.SaleCount, Assert.Single(row.Amounts!), row.UnpricedLines));
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var lines = scope.ServiceProvider.GetRequiredService<ReportingDbContext>().SaleLines.Where(l => l.MovementId == split.MovementId);
            Assert.Equal([133.3333m, 166.6667m], (await lines.Select(l => l.Amount!.Value).ToListAsync(Ct)).Order());
        }

        // Corrected to 120 a box, then the same split without a price: one sale without a price, not two.
        await CorrectAsync(world, split.MovementId, product.Id, new SetSalePriceRequest(0, 120, box));
        await world.ReceiveAsync(product.Id, "AA01", 20, new DateOnly(2026, 1, 1));
        await world.ReceiveAsync(product.Id, "AA02", 16, new DateOnly(2026, 1, 2));
        var unpriced = await SellAsync(world, product.Id, 3, customer, unitId: box);
        Assert.Equal(2, (await world.MovementAsync(unpriced.MovementId)).Lines.Count);

        var list = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}");
        row = Assert.Single(list.Items);
        Assert.Equal((72m, 2, new ReportAmount("TRY", 360), (int?)1), (row.Quantity, row.SaleCount, Assert.Single(row.Amounts!), row.UnpricedLines));
        Assert.Equal(1, list.Totals.UnpricedLines);
        var group = Assert.Single((await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((72m, 2, new ReportAmount("TRY", 360), (int?)1), (group.Quantity, group.SaleCount, Assert.Single(group.Amounts!), group.UnpricedLines));
    }

    /// <summary>The price is per entered unit and the quantity in base units, whichever way the sale was entered.</summary>
    [Fact]
    public async Task A_sale_by_the_box_by_the_piece_and_a_delivery_have_their_own_amounts()
    {
        var world = await WorldAsync();
        var (product, box) = await BoxedAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 200);
        var (whole, piece, delivered, huge) = (await CustomerAsync(world), await CustomerAsync(world), await CustomerAsync(world), await CustomerAsync(world));
        await SellAsync(world, product.Id, 2, whole, new LinePrice(100), box);
        await SellAsync(world, product.Id, 5, piece, new LinePrice(9.5m), world.Piece.Id);
        await DeliveredAsync(world, delivered, new OperationLine(product.Id, 2, box, UnitPrice: 100));

        // A quantity and a price nobody meant, as large as the ledger takes: the report still opens.
        var other = await world.BearingAsync();
        await world.ReceiveAsync(other.Id, "AA01", 999_999_999);
        await SellAsync(world, other.Id, 999_999_999, huge, new LinePrice(999_999_999));

        var rows = (await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items.ToDictionary(r => r.PartyId!.Value, r => (r.Quantity, r.Amounts!.Single().Amount));

        Assert.Equal((24m, 200m), rows[whole]);
        Assert.Equal((5m, 47.5m), rows[piece]);
        Assert.Equal((24m, 200m), rows[delivered]); // 24 × 8,3333 = 199,9992
        Assert.Equal((999_999_999m, 999_999_998_000_000_001m), rows[huge]);
    }

    [Fact]
    public async Task Totals_are_rounded_once_from_exact_sums()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var other = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await world.ReceiveAsync(other.Id, "AA01", 10);
        var regular = await CustomerAsync(world);
        for (var i = 0; i < 3; i++)
        {
            // One piece of a box of 12 at 100: 8,3333.
            await SellAsync(world, product.Id, 1, await CustomerAsync(world), new LinePrice(8.3333m));
            await SellAsync(world, other.Id, 1, regular, new LinePrice(8.3333m));
        }

        var spread = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}&productId={product.Id}");
        var one = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}&productId={other.Id}");
        var both = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}");

        Assert.Equal([8.33m, 8.33m, 8.33m], spread.Items.Select(r => r.Amounts!.Single().Amount));
        Assert.Equal(25m, spread.Totals.Amounts!.Single().Amount);
        Assert.Equal(25m, one.Items.Single().Amounts!.Single().Amount);
        Assert.Equal(50m, both.Totals.Amounts!.Single().Amount); // 49,9998
    }

    // ---- Dates ---------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_sale_after_Istanbul_midnight_belongs_to_the_new_day()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await AtAsync("2026-01-31T22:30:00Z", async () => await SellAsync(world, product.Id, 4, await CustomerAsync(world), new LinePrice(1)));

        Assert.Equal(0m, (await TotalsAsync(world, "from=2026-01-01&to=2026-01-31")).Quantity);
        Assert.Equal(4m, (await TotalsAsync(world, "from=2026-02-01&to=2026-02-01")).Quantity);
        Assert.Equal(4m, (await TotalsAsync(world, "from=2026-02-01")).Quantity);
        Assert.Equal(0m, (await TotalsAsync(world, "to=2026-01-31")).Quantity);
    }

    [Fact]
    public async Task Backwards_or_unreadable_dates_are_400()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        foreach (var endpoint in Endpoints)
        {
            Assert.Equal((HttpStatusCode.BadRequest, "to", "Bitiş tarihi başlangıçtan önce olamaz."),
                await admin.RefusedAsync($"/reports/sales/{endpoint}?from=2026-02-02&to=2026-02-01"));
            Assert.Equal((HttpStatusCode.BadRequest, "from"), Field(await admin.RefusedAsync($"/reports/sales/{endpoint}?from=01.02.2026")));
            Assert.Equal((HttpStatusCode.BadRequest, "to"), Field(await admin.RefusedAsync($"/reports/sales/{endpoint}?to=1999-12-31")));
            Assert.Equal((HttpStatusCode.BadRequest, "take"), Field(await admin.RefusedAsync($"/reports/sales/{endpoint}?take=201")));
        }

        static (HttpStatusCode, string?) Field((HttpStatusCode Status, string? Field, string? Message) refused) => (refused.Status, refused.Field);
    }

    // ---- Customers and cards -------------------------------------------------------------------------------------------

    [Fact]
    public async Task Passive_cards_and_customers_stay_with_their_flag()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        var title = CatalogTestData.NewName("Eski müşteri");
        var customer = await CustomerAsync(world, title);
        await world.ReceiveAsync(product.Id, "AA01", 1);
        await SellAsync(world, product.Id, 1, customer);
        var before = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);

        var card = await world.Admin.CardAsync(product.Id);
        using var closed = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", new SaveProductRequest(
            world.Bearings.Id, null, world.Brand.Id, card.Designation, card.Name, world.Piece.Id, IsActive: false), Ct);
        using var gone = await world.Admin.PutAsJsonAsync($"/api/parties/{customer}", new SavePartyRequest(title, PartyKind.Company, IsCustomer: true, IsActive: false), Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (closed.StatusCode, gone.StatusCode));
        Assert.Equal((true, true), (before.ProductIsActive, before.PartyIsActive));
        var after = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((title, 1m, false, false), (after.PartyName, after.Quantity, after.ProductIsActive, after.PartyIsActive));
        Assert.False(Assert.Single(Assert.Single((await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items).Members).IsActive);
    }

    [Fact]
    public async Task Retail_is_an_ordinary_customer_row()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var retail = await world.Admin.GetFromJsonAsync<PartySummary>("/api/parties/retail", Ct);
        await SellAsync(world, product.Id, 2, retail!.Id);

        var row = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}")).Items);
        Assert.Equal((retail.Id, retail.Code, "Perakende", 2m), (row.PartyId, row.PartyCode, row.PartyName, row.Quantity));

        using var renamed = await world.Admin.PutAsJsonAsync($"/api/parties/{retail.Id}", new SavePartyRequest("Tezgâh", retail.Kind, IsCustomer: true), Ct);
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        row = Assert.Single((await PairsAsync(world.Admin, $"branchId={world.Branch.Id}&partyId={retail.Id}")).Items);
        Assert.Equal((retail.Id, "Tezgâh"), (row.PartyId, row.PartyName));
    }

    [Fact]
    public async Task A_sale_without_a_party_is_named_Musterisiz()
    {
        var world = await WorldAsync();
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await SellAsync(world, product.Id, 2, null, new LinePrice(10));
        await SellAsync(world, product.Id, 1, await CustomerAsync(world), new LinePrice(10));

        foreach (var endpoint in Endpoints[..2])
        {
            var list = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}", endpoint);
            Assert.Equal((2, 3m), (list.Total, list.Totals.Quantities.Single().Quantity));
            var row = Assert.Single(list.Items, r => r.PartyId is null);
            Assert.Equal((null, "Müşterisiz", true, 2m, 20m), (row.PartyCode, row.PartyName, row.PartyIsActive, row.Quantity, row.Amounts!.Single().Amount));
        }
    }

    // ---- Order, pages and filters --------------------------------------------------------------------------------------

    [Fact]
    public async Task Pairs_are_sorted_by_name_and_paged_stably_with_exact_total()
    {
        var world = await WorldAsync();
        var (first, second) = (await world.BearingAsync(), await world.BearingAsync());
        await world.ReceiveAsync(first.Id, "AA01", 100);
        await world.ReceiveAsync(second.Id, "AA01", 100);
        string[] names = ["Çelik Ltd", "abc makine", "Işık", "İnci", "Zeki", "Demir"];
        foreach (var name in names)
        {
            var customer = await CustomerAsync(world, name);
            await SellAsync(world, first.Id, name == "Demir" ? 9 : 1, customer);
            await SellAsync(world, second.Id, name == "Demir" ? 1 : 2, customer);
        }

        // Two customers of the same name are two customers, one after the other.
        await SellAsync(world, first.Id, 3, await CustomerAsync(world, "Demir"));
        var query = $"branchId={world.Branch.Id}";

        var whole = await PairsAsync(world.Admin, query);
        var pages = new List<SaleRow>();
        for (var skip = 0; skip < 15; skip += 4)
        {
            var page = await PairsAsync(world.Admin, $"{query}&skip={skip}&take=4");
            Assert.Equal((13, whole.Totals.Quantities.Single()), (page.Total, page.Totals.Quantities.Single()));
            pages.AddRange(page.Items);
        }

        Assert.Equal(
            ["abc makine", "abc makine", "Çelik Ltd", "Çelik Ltd", "Demir", "Demir", "Demir", "Işık", "Işık", "İnci", "İnci", "Zeki", "Zeki"],
            whole.Items.Select(r => r.PartyName));
        Assert.Equal([second.Id, first.Id], whole.Items.Take(2).Select(r => r.ProductId)); // the most first
        Assert.Equal(2, whole.Items.Where(r => r.PartyName == "Demir").Select(r => r.PartyId).Aggregate(new List<Guid?>(), (runs, id) =>
        {
            if (runs.Count == 0 || runs[^1] != id)
            {
                runs.Add(id);
            }

            return runs;
        }).Count);
        Assert.Equal(whole.Items.Select(r => (r.PartyId, r.ProductId)), pages.Select(r => (r.PartyId, r.ProductId)));

        var byProduct = await PairsAsync(world.Admin, query, "by-product");
        Assert.Equal(13, byProduct.Total);
        Assert.Equal([.. Enumerable.Repeat(first.InternalCode, 7), .. Enumerable.Repeat(second.InternalCode, 6)], byProduct.Items.Select(r => r.InternalCode));
        Assert.Equal(["Demir", "Demir", "abc makine", "Çelik Ltd", "Işık", "İnci", "Zeki"], byProduct.Items.Take(7).Select(r => r.PartyName));
        Assert.Equal([9m, 3m, 1m, 1m, 1m, 1m, 1m], byProduct.Items.Take(7).Select(r => r.Quantity));
    }

    [Fact]
    public async Task Category_brand_customer_product_filters()
    {
        var world = await WorldAsync();
        var child = await world.Admin.CreateCategoryAsync(parentId: world.Bearings.Id);
        var brand = await world.Admin.CreateBrandAsync();
        var above = await world.BearingAsync();
        var below = await world.Admin.CreateProductAsync(new SaveProductRequest(child.Id, null, brand.Id, "6300 ZZ " + Guid.NewGuid().ToString("N")[..4], null, world.Piece.Id));
        var grease = await world.GreaseAsync();
        var (one, two) = (await CustomerAsync(world), await CustomerAsync(world));
        foreach (var product in new[] { above, below, grease })
        {
            await world.ReceiveAsync(product.Id, "AA01", 10);
        }

        await SellAsync(world, above.Id, 1, one);
        await SellAsync(world, below.Id, 2, one);
        await SellAsync(world, grease.Id, 4, two);

        async Task<decimal> SoldAsync(string filter)
        {
            var (byCustomer, byProduct) = (
                await PairsAsync(world.Admin, $"branchId={world.Branch.Id}&{filter}"), await PairsAsync(world.Admin, $"branchId={world.Branch.Id}&{filter}", "by-product"));
            Assert.Equal(byCustomer.Items.Select(r => (r.PartyId, r.ProductId)).ToHashSet(), byProduct.Items.Select(r => (r.PartyId, r.ProductId)).ToHashSet());
            var sold = byCustomer.Items.Sum(r => r.Quantity);
            Assert.Equal(sold, byCustomer.Totals.Quantities.Sum(q => q.Quantity));
            return sold;
        }

        Assert.Equal(7m, await SoldAsync(""));
        Assert.Equal(3m, await SoldAsync($"categoryId={world.Bearings.Id}"));
        Assert.Equal(2m, await SoldAsync($"categoryId={child.Id}"));
        Assert.Equal(2m, await SoldAsync($"brandId={brand.Id}"));
        Assert.Equal(4m, await SoldAsync($"partyId={two}"));
        Assert.Equal(1m, await SoldAsync($"productId={above.Id}"));
        Assert.Equal(0m, await SoldAsync($"productId={above.Id}&partyId={two}"));
        Assert.Equal(HttpStatusCode.BadRequest, (await world.Admin.RefusedAsync("/reports/sales/by-customer?brandId=abc")).Status);
    }

    // ---- Eşdeğer Grup Satışı -------------------------------------------------------------------------------------------

    private static async Task SoldAsync(StockWorld world, params (ProductSummary Product, decimal Quantity)[] sales)
    {
        foreach (var (product, quantity) in sales)
        {
            await world.ReceiveAsync(product.Id, "AA01", quantity);
            await SellAsync(world, product.Id, quantity, await CustomerAsync(world), new LinePrice(10));
        }
    }

    private static async Task<EquivalenceGroupSummary> GroupedAsync(HttpClient admin, string name, params ProductSummary[] members)
    {
        var group = await admin.PostAsync<EquivalenceGroupSummary>("/api/equivalence/groups", new SaveEquivalenceGroupRequest(name));
        using var set = await admin.PutAsJsonAsync(
            $"/api/equivalence/groups/{group.Id}/members", new SetEquivalenceGroupMembersRequest([.. members.Select(m => m.Id)]), Ct);
        Assert.True(set.IsSuccessStatusCode, await set.Content.ReadAsStringAsync(Ct));
        return group;
    }

    [Fact]
    public async Task Same_key_cards_are_one_row_with_members()
    {
        var world = await WorldAsync();
        var bearings = await world.Admin.BearingsAsync();
        var (skf, fag, nsk) = (await bearings.CardAsync("SKF", "6004 2RS"), await bearings.CardAsync("FAG", "6004-2RSR"), await bearings.CardAsync("NSK", "6004 DDU"));
        var shielded = await bearings.CardAsync("SKF", "6004 ZZ");
        var open = await bearings.CardAsync("SKF", "6004");
        await SoldAsync(world, (skf, 28), (fag, 10), (nsk, 8), (shielded, 3), (open, 2));

        // One customer takes two of the cards at once: one sale, not two.
        await world.ReceiveAsync(skf.Id, "AA01", 2);
        await world.ReceiveAsync(fag.Id, "AA01", 2);
        await world.PostedAsync(new PostingRequest(MovementKind.Sale,
            [StockWorld.Out(skf.Id, 2, branchId: world.Branch.Id), StockWorld.Out(fag.Id, 2, branchId: world.Branch.Id)], PartyId: await CustomerAsync(world)));

        var list = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");

        Assert.Equal(["6004 · MUHUR-2", "6004 · KAPAK-2", "6004"], list.Items.Select(g => g.Label));
        Assert.All(list.Items, g => Assert.Equal(SaleGroupKind.Key, g.Kind));
        var sealedRow = list.Items[0];
        Assert.Equal((50m, 4, (int?)2), (sealedRow.Quantity, sealedRow.SaleCount, sealedRow.UnpricedLines));
        Assert.Equal(new ReportAmount("TRY", 460), Assert.Single(sealedRow.Amounts!));
        Assert.Equal([(skf.Id, "SKF", 30m), (fag.Id, "FAG", 12m), (nsk.Id, "NSK", 8m)], sealedRow.Members.Select(m => (m.ProductId, m.BrandName!, m.Quantity)));
        Assert.Equal((3, 55m), (list.Total, list.Totals.Quantities.Single().Quantity));
    }

    [Fact]
    public async Task Manual_group_cards_are_one_row_split_by_unit()
    {
        var world = await WorldAsync();
        var category = await world.Admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        Task<ProductSummary> Card(string name, UnitSummary unit) =>
            world.Admin.CreateProductAsync(new SaveProductRequest(category.Id, null, world.Brand.Id, $"{name} {Guid.NewGuid():N}"[..20], null, unit.Id));
        var (byMetre, byPiece, alsoByPiece) = (await Card("EP2 A", world.Metre), await Card("EP2 B", world.Piece), await Card("EP2 C", world.Piece));
        var group = await GroupedAsync(world.Admin, CatalogTestData.NewName("Gres EP2"), byMetre, byPiece, alsoByPiece);
        await SoldAsync(world, (byMetre, 12.5m), (byPiece, 5), (alsoByPiece, 1));

        var list = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");

        Assert.Equal([(world.Metre.Name, 12.5m, 1), (world.Piece.Name, 6m, 2)], list.Items.Select(g => (g.BaseUnit, g.Quantity, g.Members.Count)));
        Assert.All(list.Items, g => Assert.Equal(($"G:{group.Id}", group.Name, SaleGroupKind.Group, (string?)null), (g.GroupKey, g.Label, g.Kind, g.RootCategoryName)));
        Assert.Equal([125m, 60m], list.Items.Select(g => g.Amounts!.Single().Amount));
        Assert.Equal([new(world.Metre.Name, 12.5m), new(world.Piece.Name, 6)], list.Totals.Quantities);
    }

    [Fact]
    public async Task A_card_with_group_and_key_is_counted_once()
    {
        var world = await WorldAsync();
        var bearings = await world.Admin.BearingsAsync();
        var category = bearings.Setup.Category;
        async Task ModeAsync(EquivalenceMode mode)
        {
            using var saved = await world.Admin.PutAsJsonAsync($"/api/categories/{category.Id}", new SaveCategoryRequest(
                category.Name, category.CodePrefix, category.ParentId, category.TracksStorageCondition, category.TargetMonths, mode,
                [.. category.Attributes.Select(a => new SaveAttributeRequest(a.Id, a.Name, a.Unit, a.ValueType, a.IncludedInBaseCode, a.IsSearchable, a.SizeRole))],
                category.CodeScheme, category.AllowsLotNumber), Ct);
            Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
        }

        // While the category is kept by hand two cards join a group; then it reads the codes again and all three get one key.
        await ModeAsync(EquivalenceMode.Manual);
        var (skf, fag, nsk) = (await bearings.CardAsync("SKF", "6005 2RS"), await bearings.CardAsync("FAG", "6005 2RSR"), await bearings.CardAsync("NSK", "6005 DDU"));
        var group = await GroupedAsync(world.Admin, CatalogTestData.NewName("Elle"), skf, fag);
        await ModeAsync(EquivalenceMode.Automatic);
        await factory.RecomputeAsync();
        await SoldAsync(world, (skf, 5), (fag, 4), (nsk, 3));

        await using var scope = factory.Services.CreateAsyncScope();
        var states = await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().SaleLines
            .Where(l => l.BranchId == world.Branch.Id).Select(l => new { l.ProductId, l.EquivalenceKey, l.EquivalenceGroupId }).Distinct().ToListAsync(Ct);
        Assert.Equal("6005|MUHUR-2", Assert.Single(states.Select(s => s.EquivalenceKey).Distinct()));
        Assert.Equal(2, states.Count(s => s.EquivalenceGroupId == group.Id));

        var list = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");
        Assert.Equal(
            [(group.Name, SaleGroupKind.Group, 9m, 2), ("6005 · MUHUR-2", SaleGroupKind.Key, 3m, 1)],
            list.Items.Select(g => (g.Label, g.Kind, g.Quantity, g.Members.Count)));
        Assert.Equal(12m, list.Totals.Quantities.Single().Quantity);
    }

    [Fact]
    public async Task Conditional_equivalents_and_other_roots_stay_apart()
    {
        var world = await WorldAsync();
        var here = await world.Admin.BearingsAsync();
        var there = await world.Admin.BearingsAsync();
        using var relation = await world.Admin.PostAsJsonAsync("/api/equivalence/class-relations", new SaveClassRelationRequest("KAPAK-2", "MUHUR-2"), Ct);
        Assert.True(relation.IsSuccessStatusCode, await relation.Content.ReadAsStringAsync(Ct));
        var (sealedHere, shieldedHere) = (await here.CardAsync("SKF", "6006 2RS"), await here.CardAsync("SKF", "6006 ZZ"));
        var sealedThere = await there.CardAsync("FAG", "6006 2RS");
        await SoldAsync(world, (sealedHere, 3), (shieldedHere, 2), (sealedThere, 1));

        var list = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");

        Assert.Equal([("6006 · MUHUR-2", 3m), ("6006 · KAPAK-2", 2m), ("6006 · MUHUR-2", 1m)], list.Items.Select(g => (g.Label, g.Quantity)));
        Assert.Equal(3, list.Items.Select(g => g.GroupKey).Distinct().Count());
        Assert.All(list.Items, g => Assert.Single(g.Members));

        // Two rows of one label are told apart by the root category of their key, on the screen and in the file.
        var categories = (await world.Admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.ToDictionary(c => c.Id);
        var (rootHere, rootThere) = (categories[here.Setup.Category.ParentId!.Value].Name, categories[there.Setup.Category.ParentId!.Value].Name);
        Assert.NotEqual(rootHere, rootThere);
        Assert.Equal([rootHere, rootHere, rootThere], list.Items.Select(g => g.RootCategoryName));
        var (file, _) = await ReportExportTests.FileAsync(world.Admin, "esdeger-satislari", $"branchId={world.Branch.Id}");
        Assert.Equal([rootHere, rootHere, rootThere], ReportExportTests.Column(file, "Ana kategori"));
    }

    [Fact]
    public async Task A_card_without_equivalents_is_its_own_row_and_totals_match_the_pairs()
    {
        var world = await WorldAsync();
        var bearings = await world.Admin.BearingsAsync();
        var keyed = await bearings.CardAsync("SKF", "6007 2RS");
        var mate = await bearings.CardAsync("FAG", "6007 2RSR");
        var manual = await world.Admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Yağ"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var alone = await world.Admin.CreateProductAsync(new SaveProductRequest(manual.Id, null, world.Brand.Id, "ISO VG 68", null, world.Metre.Id));
        await SoldAsync(world, (keyed, 2), (mate, 1), (alone, 7.5m));
        await world.ReceiveAsync(alone.Id, "AA01", 1);
        await SellAsync(world, alone.Id, 1, null);

        var groups = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}");
        var pairs = await PairsAsync(world.Admin, $"branchId={world.Branch.Id}");

        var single = Assert.Single(groups.Items, g => g.Kind == SaleGroupKind.Single);
        Assert.Null(single.RootCategoryName);
        Assert.Equal(($"P:{alone.Id}", "ISO VG 68", 8.5m, 2, alone.Id), (single.GroupKey, single.Label, single.Quantity, single.SaleCount, single.Members.Single().ProductId));
        Assert.Equal((2, 4), (groups.Total, pairs.Total));
        Assert.Equal(pairs.Totals.Quantities, groups.Totals.Quantities);
        Assert.Equal(pairs.Totals.Amounts, groups.Totals.Amounts);
        Assert.Equal((pairs.Totals.UnpricedLines, (int?)1), (groups.Totals.UnpricedLines, groups.Totals.UnpricedLines));
    }

    [Fact]
    public async Task A_text_or_category_filter_keeps_the_whole_group()
    {
        var world = await WorldAsync();
        var parent = await world.Admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Gres"), CatalogTestData.NewPrefix(), EquivalenceMode: EquivalenceMode.Manual));
        var child = await world.Admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), parent.Id, EquivalenceMode: EquivalenceMode.Manual));
        Task<ProductSummary> Card(Guid category, string designation, UnitSummary unit) =>
            world.Admin.CreateProductAsync(new SaveProductRequest(category, null, world.Brand.Id, designation, null, unit.Id));
        var (a, b, c) = (await Card(child.Id, "LGMT 2/1", world.Piece), await Card(parent.Id, "ALVANIA-EP2", world.Piece), await Card(parent.Id, "MOBILUX", world.Metre));
        var outside = await Card(parent.Id, "BAŞKA", world.Piece);
        var group = await GroupedAsync(world.Admin, CatalogTestData.NewName("EP2"), a, b, c);
        await SoldAsync(world, (a, 1), (b, 2), (c, 4), (outside, 8));

        async Task WholeAsync(string filter)
        {
            var list = await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}&{filter}");
            Assert.Equal([($"G:{group.Id}", 4m), ($"G:{group.Id}", 3m)], list.Items.Select(g => (g.GroupKey, g.Quantity)));
            Assert.Equal(7m, list.Totals.Quantities.Sum(q => q.Quantity));
        }

        await WholeAsync($"q={a.InternalCode}");
        await WholeAsync($"q={a.InternalCode.ToLowerInvariant()}");
        await WholeAsync("q=alvania ep");
        await WholeAsync($"categoryId={child.Id}");
        Assert.Equal(3, (await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}&categoryId={parent.Id}")).Total);
        Assert.Equal(0, (await GroupsAsync(world.Admin, $"branchId={world.Branch.Id}&q=YOKBOYLE")).Total);
        Assert.Equal((HttpStatusCode.BadRequest, "q"), ((await world.Admin.RefusedAsync("/reports/sales/groups?q=A")).Status, (await world.Admin.RefusedAsync("/reports/sales/groups?q=A")).Field));
    }

    // ---- What T2-12 reads ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_demand_of_a_period_is_read_for_the_locations_the_caller_names()
    {
        var world = await WorldAsync();
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await CustomerAsync(world);
        await world.ReceiveAsync(product.Id, "AA01", 50);
        await other.ReceiveAsync(product.Id, "AA01", 50);
        await AtAsync("2026-03-01T09:00:00Z", () => SellAsync(world, product.Id, 1, customer));
        await AtAsync("2026-04-01T09:00:00Z", () => SellAsync(world, product.Id, 2, customer));
        await AtAsync("2026-04-02T09:00:00Z", () => SellAsync(other, product.Id, 4, customer));
        await ReversedAsync(world, (await AtAsync("2026-02-01T09:00:00Z", () => SellAsync(world, product.Id, 9, customer))).MovementId);
        var (start, end) = (new DateTimeOffset(2026, 4, 1, 0, 0, 0, TimeSpan.Zero), new DateTimeOffset(2026, 5, 1, 0, 0, 0, TimeSpan.Zero));

        await using var scope = factory.Services.CreateAsyncScope();
        var queries = scope.ServiceProvider.GetRequiredService<SaleQueries>();
        var both = Assert.Single(await queries.DemandAsync(start, end, [world.Branch.Id, other.Branch.Id], Ct));
        var one = Assert.Single(await queries.DemandAsync(start, end, [world.Branch.Id], Ct));

        Assert.Equal((product.Id, world.Piece.Id, world.Piece.Name, 6m), (both.ProductId, both.BaseUnitId, both.BaseUnit, both.Quantity));
        Assert.Equal(2m, one.Quantity);
        Assert.Empty(await queries.DemandAsync(start, end, [], Ct));
        Assert.Equal(new DateOnly(2026, 3, 1), DateOnly.FromDateTime((await queries.FirstSaleAtAsync([world.Branch.Id, other.Branch.Id], Ct))!.Value.UtcDateTime));
        Assert.Null(await queries.FirstSaleAtAsync([], Ct));
    }
}
