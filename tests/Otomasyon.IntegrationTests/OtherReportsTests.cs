using System.Net;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Reporting.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock reports beside the sales reports of T2-11: Hareketsiz Stok, Açık / Eski Muhafazalı and Süresi Dolan Ayırmalar. Days
/// are counted back from today; only the clock of the postings is moved, never a movement in the table.
/// </summary>
public sealed class OtherReportsTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    private const string Idle = "/reports/idle-stock";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly DateOnly today = OrderTestData.Today;

    private DateOnly Ago(int days) => today.AddDays(-days);

    private static Task<IdleStockList> IdleAsync(HttpClient client, string query) => client.ReportAsync<IdleStockList>($"{Idle}?{query}");

    private async Task<T> AtAsync<T>(DateTimeOffset moment, Func<Task<T>> work)
    {
        factory.Clock.Offset = moment - DateTimeOffset.UtcNow;
        try
        {
            return await work();
        }
        finally
        {
            factory.Clock.Offset = TimeSpan.Zero;
        }
    }

    /// <summary>Does the work at noon in Istanbul, so many days ago.</summary>
    private Task<T> DaysAgoAsync<T>(int days, Func<Task<T>> work) => AtAsync(ReportRules.StartOf(Ago(days)).AddHours(12), work);

    /// <summary>Goods that came to the shelf so many days ago.</summary>
    private Task<PostedMovement> ReceivedAsync(StockWorld world, Guid productId, string bin, decimal quantity, int days, Guid? condition = null, string? lot = null) =>
        DaysAgoAsync(days, () => world.ReceiveAsync(productId, bin, quantity, Ago(days), condition, lot: lot));

    private static async Task UndoneAsync(StockWorld world, Guid movementId)
    {
        var reversal = await world.ReverseAsync(movementId, "Yanlış girildi");
        Assert.True(reversal.Succeeded, reversal.Failure?.ToString());
    }

    private Task<HttpClient> ReaderAsync(StockWorld world, params string[] permissions) => world.OperatorAsync(permissions, BranchAccessLevel.View);

    private async Task<HttpClient> NowhereAsync(StockWorld world, params string[] permissions) =>
        (await factory.SignedInWithAsync(world.Admin, "yersiz." + Guid.NewGuid().ToString("N")[..8], permissions)).Client;

    // ---- Hareketsiz Stok -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Idle_stock_follows_the_five_example_cards()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        var (x, y, z, w, v) = (await depot.BearingAsync(), await depot.BearingAsync(), await depot.BearingAsync(), await depot.BearingAsync(), await depot.BearingAsync());
        await ReceivedAsync(depot, x.Id, "A-01", 10, 332);
        await ReceivedAsync(depot, y.Id, "A-01", 10, 29);
        await ReceivedAsync(depot, z.Id, "A-01", 10, 354);
        await ReceivedAsync(depot, w.Id, "A-01", 10, 354);
        await ReceivedAsync(depot, v.Id, "A-01", 10, 354);
        var lastSale = await DaysAgoAsync(229, () => depot.SellAsync(x.Id, "A-01", 4));
        await DaysAgoAsync(10, async () =>
        {
            await route.PickedAsync(z.Id, 10);
            await route.SentAsync(z.Id, 10);
            return await route.ReceivedAsync(z.Id, 10);
        });
        var wrong = await DaysAgoAsync(20, () => depot.SellAsync(w.Id, "A-01", 3));
        await DaysAgoAsync(120, () => depot.PostedAsync(new PostingRequest(MovementKind.InternalUse, [StockWorld.Out(v.Id, 1, depot.Bin("A-01").Id)])));
        var category = $"categoryId={depot.Bearings.Id}";
        var before = await IdleAsync(depot.Admin, category);

        await UndoneAsync(depot, wrong.MovementId);

        Assert.Equal(new[] { z.Id, x.Id }, before.Items.Select(i => i.ProductId));
        var list = await IdleAsync(depot.Admin, category);
        Assert.Equal((3, true), (list.Total, list.AllLocations));
        Assert.Equal([.. new[] { z, w }.OrderBy(p => p.InternalCode, StringComparer.Ordinal).Select(p => p.Id), x.Id], list.Items.Select(i => i.ProductId));
        var sold = list.Items[2];
        Assert.Equal(
            (x.InternalCode, x.Designation, depot.Brand.Name, true, depot.Piece.Name, 6m, Ago(332), 229),
            (sold.InternalCode, sold.Designation, sold.BrandName, sold.ProductIsActive, sold.BaseUnit, sold.Quantity, sold.OldestReceipt, sold.IdleDays));
        Assert.Equal((await depot.MovementAsync(lastSale.MovementId)).CreatedAt, sold.LastDemandAt);
        Assert.Equal(new IdleStockBranch(depot.Branch.Code, 6), Assert.Single(sold.ByBranch));
        var moved = list.Items.Single(i => i.ProductId == z.Id);
        Assert.Equal((10m, Ago(354), null, 354), (moved.Quantity, moved.OldestReceipt, moved.LastDemandAt, moved.IdleDays));
        Assert.Equal(new IdleStockBranch(shop.Branch.Code, 10), Assert.Single(moved.ByBranch));
        var undone = list.Items.Single(i => i.ProductId == w.Id);
        Assert.Equal((10m, null, 354), (undone.Quantity, undone.LastDemandAt, undone.IdleDays));
    }

    [Fact]
    public async Task The_idle_period_starts_at_midnight_in_Istanbul()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (before, after, onTheDay, dayLater) = (await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync());
        await ReceivedAsync(world, before.Id, "AA01", 10, 200);
        await ReceivedAsync(world, after.Id, "AA01", 10, 200);
        await ReceivedAsync(world, onTheDay.Id, "AA01", 10, 100);
        await ReceivedAsync(world, dayLater.Id, "AA01", 10, 99);
        var midnight = ReportRules.StartOf(Ago(100));
        await AtAsync(midnight.AddSeconds(-30), () => world.SellAsync(before.Id, "AA01", 1));
        await AtAsync(midnight, () => world.SellAsync(after.Id, "AA01", 1));

        var list = await IdleAsync(world.Admin, $"branchId={world.Branch.Id}&days=100");

        Assert.Equal(new[] { (before.Id, 101), (onTheDay.Id, 100) }, list.Items.Select(i => (i.ProductId, i.IdleDays)));
        Assert.Equal(2, list.Total);
    }

    [Fact]
    public async Task A_delivery_ends_the_idle_time_and_its_undoing_brings_it_back()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await ReceivedAsync(world, product.Id, "AA01", 10, 300);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var filter = $"branchId={world.Branch.Id}";
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)))).Order.Header.Id;
        var reserved = Assert.Single((await IdleAsync(world.Admin, filter)).Items);
        var delivery = (await world.Admin.ActedAsync(order, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!.MovementId;
        var delivered = await IdleAsync(world.Admin, filter);

        await UndoneAsync(world, delivery);

        Assert.Equal((7m, 300), (reserved.Quantity, reserved.IdleDays));
        Assert.Equal((0, 0), (delivered.Items.Count, delivered.Total));
        Assert.Equal((7m, null), (Assert.Single((await IdleAsync(world.Admin, filter)).Items).Quantity, (await IdleAsync(world.Admin, filter)).Items[0].LastDemandAt));
    }

    [Fact]
    public async Task A_sale_at_another_visible_location_keeps_a_depot_card_off_the_idle_list()
    {
        var depot = await StockWorld.CreateAsync(factory, true, "AA01");
        var shop = await StockWorld.CreateAsync(factory, depot.Admin, true, "AA01");
        var (sells, quiet) = (await depot.BearingAsync(), await depot.BearingAsync());
        foreach (var product in new[] { sells, quiet })
        {
            await ReceivedAsync(depot, product.Id, "AA01", 20, 300);
            await ReceivedAsync(shop, product.Id, "AA01", 5, 250);
        }

        await DaysAgoAsync(10, () => shop.SellAsync(sells.Id, "AA01", 1));
        var category = $"categoryId={depot.Bearings.Id}";

        var here = Assert.Single((await IdleAsync(depot.Admin, $"{category}&branchId={depot.Branch.Id}")).Items);
        var there = Assert.Single((await IdleAsync(depot.Admin, $"{category}&branchId={shop.Branch.Id}")).Items);
        var everywhere = Assert.Single((await IdleAsync(depot.Admin, category)).Items);

        Assert.Equal((quiet.Id, 20m, Ago(300)), (here.ProductId, here.Quantity, here.OldestReceipt));
        Assert.Equal(new IdleStockBranch(depot.Branch.Code, 20), Assert.Single(here.ByBranch));
        Assert.Equal((quiet.Id, 5m, Ago(250)), (there.ProductId, there.Quantity, there.OldestReceipt));
        Assert.Equal((quiet.Id, 25m, Ago(300)), (everywhere.ProductId, everywhere.Quantity, everywhere.OldestReceipt));
        IdleStockBranch[] both = [new(depot.Branch.Code, 20), new(shop.Branch.Code, 5)];
        Assert.Equal(both.OrderBy(b => b.BranchCode, StringComparer.Ordinal), everywhere.ByBranch);
    }

    [Fact]
    public async Task Idle_demand_does_not_read_unseen_locations()
    {
        var depot = await StockWorld.CreateAsync(factory, true, "AA01");
        var shop = await StockWorld.CreateAsync(factory, depot.Admin, true, "AA01");
        var product = await depot.BearingAsync();
        await ReceivedAsync(depot, product.Id, "AA01", 20, 300);
        await ReceivedAsync(shop, product.Id, "AA01", 7777, 380);
        await DaysAgoAsync(10, () => shop.SellAsync(product.Id, "AA01", 1));
        using var keeper = await ReaderAsync(depot, InventoryPermissions.StockView);

        var list = await IdleAsync(keeper, "");
        var text = await keeper.TextAsync(Idle);

        var row = Assert.Single(list.Items);
        Assert.Equal((product.Id, 20m, Ago(300), null, 300), (row.ProductId, row.Quantity, row.OldestReceipt, row.LastDemandAt, row.IdleDays));
        Assert.Equal((1, false, Ago(300)), (list.Total, list.AllLocations, list.RecordedSince));
        Assert.DoesNotContain(shop.Branch.Code, text, StringComparison.Ordinal);
        Assert.DoesNotContain("777", text, StringComparison.Ordinal);
        Assert.Empty((await IdleAsync(depot.Admin, $"q={product.InternalCode}")).Items);
        Assert.Equal((HttpStatusCode.Forbidden, null, ReportRules.NoStockAccessMessage), await keeper.RefusedAsync($"{Idle}?branchId={shop.Branch.Id}"));
    }

    [Fact]
    public async Task Idle_days_default_180_and_refuse_bad_values()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var (old, newer) = (await world.BearingAsync(), await world.BearingAsync());
        await ReceivedAsync(world, old.Id, "AA01", 1, 180);
        await ReceivedAsync(world, newer.Id, "AA01", 1, 179);
        async Task<IEnumerable<Guid>> Listed(string query) => (await IdleAsync(world.Admin, $"branchId={world.Branch.Id}{query}")).Items.Select(i => i.ProductId);

        Assert.Equal([old.Id], await Listed(""));
        Assert.Equal([old.Id], await Listed("&days=180"));
        Assert.Equal([old.Id, newer.Id], await Listed("&days=179"));
        Assert.Equal([old.Id, newer.Id], await Listed("&days=1"));
        Assert.Empty(await Listed("&days=3650"));
        foreach (var days in new[] { "0", "-1", "3651", "1.5", "abc", "99999999999" })
        {
            var refused = await world.Admin.RefusedAsync($"{Idle}?days={days}");
            Assert.Equal((HttpStatusCode.BadRequest, "days"), (refused.Status, refused.Field));
        }

        Assert.Equal((HttpStatusCode.BadRequest, "q"), ((await world.Admin.RefusedAsync($"{Idle}?q=A")).Status, (await world.Admin.RefusedAsync($"{Idle}?q=A")).Field));
        Assert.Equal((HttpStatusCode.BadRequest, "take"), ((await world.Admin.RefusedAsync($"{Idle}?take=201")).Status, (await world.Admin.RefusedAsync($"{Idle}?take=201")).Field));
    }

    [Fact]
    public async Task Damaged_and_document_areas_are_not_idle_stock()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var world = route.Source;
        var (damaged, reserved, outgoing, onTheWay, mixed) =
            (await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync(), await world.BearingAsync());
        foreach (var product in new[] { damaged, reserved, outgoing, onTheWay, mixed })
        {
            await ReceivedAsync(world, product.Id, "A-01", 10, 300);
        }

        await world.DamageAsync(damaged.Id, "A-01", 10);
        await world.ReserveAsync(reserved.Id, "A-01", 10);
        await route.PickedAsync(outgoing.Id, 10);
        await route.PickedAsync(onTheWay.Id, 10);
        await route.SentAsync(onTheWay.Id, 10);
        await world.DamageAsync(mixed.Id, "A-01", 1);
        await world.ReserveAsync(mixed.Id, "A-01", 2);
        await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(mixed.Id, 5, To: new StockTarget(world.Area(BinKind.Incoming).Id), Batch: world.Bought(Ago(310)))]));
        // Set aside for an order, but still on the shelf: idle like the rest.
        await world.OrderedAsync((mixed.Id, 4));
        Assert.Equal(4m, (await world.Admin.StockStatusAsync($"?productId={mixed.Id}")).Items.Single().Allocated);

        var row = Assert.Single((await IdleAsync(world.Admin, $"categoryId={world.Bearings.Id}")).Items);

        Assert.Equal((mixed.Id, 12m, Ago(310)), (row.ProductId, row.Quantity, row.OldestReceipt));
        Assert.Equal(12m, Assert.Single(row.ByBranch).Quantity);
    }

    [Fact]
    public async Task Recorded_since_is_the_first_movement()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, shop) = (route.Source, route.Target);
        var product = await depot.BearingAsync();
        // Received from a batch older than the records: the day it was typed in counts, not the day on the batch.
        await AtAsync(ReportRules.StartOf(Ago(90)).AddHours(1), () => depot.ReceiveAsync(product.Id, "A-01", 10, Ago(400)));
        await ReceivedAsync(depot, product.Id, "A-01", 1, 30);
        await DaysAgoAsync(41, () => route.PickedAsync(product.Id, 5));
        await DaysAgoAsync(41, () => route.SentAsync(product.Id, 5));
        await DaysAgoAsync(40, () => route.ReceivedAsync(product.Id, 5));
        using var keeper = await ReaderAsync(depot, InventoryPermissions.StockView);
        using var seller = await ReaderAsync(shop, InventoryPermissions.StockView);
        using var nowhere = await NowhereAsync(depot, InventoryPermissions.StockView);
        var empty = await StockWorld.CreateAsync(factory, depot.Admin, true, "AA01");
        using var newcomer = await ReaderAsync(empty, InventoryPermissions.StockView);

        Assert.Equal(Ago(90), (await IdleAsync(keeper, "")).RecordedSince);
        Assert.Equal(Ago(90), (await IdleAsync(keeper, $"branchId={depot.Branch.Id}&days=10&q=YOKBOYLE")).RecordedSince);
        // A location begins with the goods it takes over.
        Assert.Equal(Ago(40), (await IdleAsync(seller, "")).RecordedSince);
        Assert.Null((await IdleAsync(newcomer, "")).RecordedSince);
        var none = await IdleAsync(nowhere, "");
        Assert.Equal((0, 0, null, false), (none.Items.Count, none.Total, none.RecordedSince, none.AllLocations));
    }

    [Fact]
    public async Task Idle_stock_is_paged_stably_with_exact_total_and_its_filters()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var grease = await world.GreaseAsync();
        var cards = new List<ProductSummary> { grease };
        for (var i = 0; i < 4; i++)
        {
            cards.Add(await world.BearingAsync());
        }

        // The same receipt day for all, two shelves for each: one row per card, in code order.
        foreach (var card in Enumerable.Reverse(cards))
        {
            await ReceivedAsync(world, card.Id, "AA01", 2, 200);
            await ReceivedAsync(world, card.Id, "AA02", 3, 190);
        }

        var filter = $"branchId={world.Branch.Id}";
        var pages = new List<IdleStockRow>();
        for (var skip = 0; skip < 6; skip += 2)
        {
            var page = await IdleAsync(world.Admin, $"{filter}&skip={skip}&take=2");
            Assert.Equal(5, page.Total);
            pages.AddRange(page.Items);
        }

        Assert.Equal(cards.OrderBy(c => c.InternalCode, StringComparer.OrdinalIgnoreCase).Select(c => c.Id), pages.Select(p => p.ProductId));
        Assert.All(pages, p => Assert.Equal((5m, Ago(200)), (p.Quantity, p.OldestReceipt)));
        Assert.Equal(grease.Id, Assert.Single((await IdleAsync(world.Admin, $"{filter}&categoryId={world.Grease.Id}")).Items).ProductId);
        Assert.Equal(5, (await IdleAsync(world.Admin, $"{filter}&brandId={world.Brand.Id}")).Total);
        Assert.Equal(0, (await IdleAsync(world.Admin, $"{filter}&brandId={Guid.NewGuid()}")).Total);
        Assert.Equal(cards[2].Id, Assert.Single((await IdleAsync(world.Admin, $"{filter}&q={cards[2].InternalCode.ToLowerInvariant()}")).Items).ProductId);
        Assert.Equal(grease.Id, Assert.Single((await IdleAsync(world.Admin, $"{filter}&q={grease.Designation.Replace("-", " ", StringComparison.Ordinal)}")).Items).ProductId);
    }

    [Fact]
    public async Task The_idle_list_carries_no_price_or_cost_at_all()
    {
        string[] money = ["price", "cost", "amount", "currency", "unpriced", "TRY", "137.25", "411.75", "93.5"];
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await DaysAgoAsync(300, () => world.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(product.Id, 10, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(Ago(300)), Price: new LinePrice(93.5m))])));
        await DaysAgoAsync(290, () => world.SellAsync(product.Id, "AA01", 3, price: 137.25m));
        Assert.Equal(93.5m, (await world.Admin.StockBalancesAsync($"?productId={product.Id}")).Items.Single().UnitCost!.Amount);
        using var plain = await ReaderAsync(world, InventoryPermissions.StockView);

        foreach (var client in new[] { world.Admin, plain })
        {
            var text = await client.TextAsync($"{Idle}?branchId={world.Branch.Id}");
            Assert.Contains("\"quantity\":7", text, StringComparison.Ordinal);
            Assert.DoesNotContain(money, word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
        }
    }
}
