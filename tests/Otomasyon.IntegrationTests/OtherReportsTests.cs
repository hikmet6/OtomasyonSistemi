using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Infrastructure.Excel;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Reservations;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock reports beside the sales reports of T2-11: Hareketsiz Stok, Açık / Eski Muhafazalı and Süresi Dolan Ayırmalar. Days
/// are counted back from today; only the clock of the postings is moved, never a movement in the table.
/// </summary>
public sealed class OtherReportsTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    private const string Idle = "/reports/idle-stock";

    private const string Packaging = "/reports/open-packaging";

    private const string Expired = "/reports/expired-reservations";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly DateOnly today = OrderTestData.Today;

    private DateOnly Ago(int days) => today.AddDays(-days);

    private static Task<IdleStockList> IdleAsync(HttpClient client, string query) => client.ReportAsync<IdleStockList>($"{Idle}?{query}");

    private static Task<OpenPackagingList> PackagingAsync(HttpClient client, string query) => client.ReportAsync<OpenPackagingList>($"{Packaging}?{query}");

    private static Task<ExpiredReservationList> ExpiredAsync(HttpClient client, string query) => client.ReportAsync<ExpiredReservationList>($"{Expired}?{query}");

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
    private Task<T> DaysAgoAsync<T>(int days, Func<Task<T>> work) => AtAsync(IstanbulTime.StartOf(Ago(days)).AddHours(12), work);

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
        var midnight = IstanbulTime.StartOf(Ago(100));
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
        await AtAsync(IstanbulTime.StartOf(Ago(90)).AddHours(1), () => depot.ReceiveAsync(product.Id, "A-01", 10, Ago(400)));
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

    // ---- Açık / Eski Muhafazalı ----------------------------------------------------------------------------------------

    [Fact]
    public async Task Open_packaging_leaves_out_default_and_unspecified_and_filters_by_age()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA03");
        var (product, grease) = (await world.BearingAsync(), await world.GreaseAsync());
        var retired = await world.Admin.PostAsync<StorageConditionInfo>("/api/stock/conditions", new SaveStorageConditionRequest(CatalogTestData.NewName("Ezik"), 40));
        await ReceivedAsync(world, product.Id, "AA03", 5, 320, world.Boxed);
        await ReceivedAsync(world, product.Id, "AA03", 6, 320, world.Unspecified);
        await ReceivedAsync(world, grease.Id, "AA03", 7, 320);
        await ReceivedAsync(world, product.Id, "AA03", 2, 304, world.Open, lot: "L-7");
        await ReceivedAsync(world, product.Id, "AA03", 3, 100, retired.Id);
        await world.ReceiveIncomingAsync(product.Id, 4, world.Open);
        using (var inactive = await world.Admin.PutAsJsonAsync($"/api/stock/conditions/{retired.Id}", new SaveStorageConditionRequest(retired.Name, 40, IsActive: false), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, inactive.StatusCode);
        }

        // Out of reach of a sale: damaged goods are not on the list, whatever their packaging.
        await ReceivedAsync(world, product.Id, "AA03", 9, 310, world.Condition("Açık"), lot: "HASAR");
        await world.PostedAsync(new PostingRequest(MovementKind.MarkDamaged,
            [new PostingLine(product.Id, 9, From: new StockSource(BinId: world.Bin("AA03").Id, BatchId: await BatchAsync(world, product.Id, "HASAR")), To: new StockTarget(world.Area(BinKind.Damaged).Id))]));
        var filter = $"branchId={world.Branch.Id}";

        var list = await PackagingAsync(world.Admin, filter);

        Assert.Equal(3, list.Total);
        Assert.Equal(
            new OpenPackagingRow(
                product.Id, product.InternalCode, product.Designation, world.Brand.Name, true, world.Branch.Code, "AA03", "Açık", Ago(304), 304, "L-7", 2, world.Piece.Name),
            list.Items[0]);
        Assert.Equal(
            [("AA03", retired.Name, 100, 3m), ("Gelenler", "Açık", 0, 4m)],
            list.Items.Skip(1).Select(r => (r.Place, r.Condition, r.AgeDays, r.Quantity)));

        async Task<IEnumerable<decimal>> Listed(string query) => (await PackagingAsync(world.Admin, $"{filter}&{query}")).Items.Select(r => r.Quantity);
        Assert.Equal([2m, 3m, 4m], await Listed("minDays=0"));
        Assert.Equal([2m, 3m], await Listed("minDays=100"));
        Assert.Equal([2m], await Listed("minDays=304"));
        Assert.Empty(await Listed("minDays=305"));
        Assert.Equal([2m, 4m], await Listed($"conditionId={world.Open}"));
        Assert.Equal([3m], await Listed($"conditionId={retired.Id}"));
        Assert.Empty(await Listed($"conditionId={world.Boxed}"));
        Assert.Empty(await Listed($"conditionId={world.Unspecified}"));
        Assert.Equal([2m, 3m, 4m], await Listed($"categoryId={world.Bearings.Id}&brandId={world.Brand.Id}&q={product.InternalCode}"));
        Assert.Empty(await Listed($"categoryId={world.Grease.Id}"));
        foreach (var days in new[] { "-1", "3651", "abc" })
        {
            var refused = await world.Admin.RefusedAsync($"{Packaging}?minDays={days}");
            Assert.Equal((HttpStatusCode.BadRequest, "minDays"), (refused.Status, refused.Field));
        }
    }

    private static async Task<Guid> BatchAsync(StockWorld world, Guid productId, string lot) =>
        await world.InventoryAsync(db => db.Batches.Where(b => b.ProductId == productId && b.LotNo == lot).Select(b => b.Id).SingleAsync(Ct));

    [Fact]
    public async Task Open_packaging_is_paged_stably_the_oldest_first()
    {
        var first = await StockWorld.CreateAsync(factory, true, "A2", "A10");
        var second = await StockWorld.CreateAsync(factory, first.Admin, true, "A1");
        var (one, two) = (await first.BearingAsync(), await first.BearingAsync());
        // All of one day, but the last: code, location, shelf order (A2 before A10), then the balance.
        await ReceivedAsync(first, two.Id, "A2", 1, 50, first.Open);
        await ReceivedAsync(first, one.Id, "A10", 2, 50, first.Open);
        await ReceivedAsync(first, one.Id, "A2", 3, 50, first.Open, lot: "A");
        await ReceivedAsync(first, one.Id, "A2", 3, 50, first.Open, lot: "B");
        await ReceivedAsync(second, one.Id, "A1", 4, 50, first.Open);
        await ReceivedAsync(first, two.Id, "A10", 5, 60, first.Open);
        var filter = $"categoryId={first.Bearings.Id}";

        var pages = new List<OpenPackagingRow>();
        for (var skip = 0; skip < 6; skip++)
        {
            var page = await PackagingAsync(first.Admin, $"{filter}&skip={skip}&take=1");
            Assert.Equal(6, page.Total);
            pages.Add(Assert.Single(page.Items));
        }

        var whole = (await PackagingAsync(first.Admin, filter)).Items;
        Assert.Equal(whole, pages);
        Assert.Equal(["A", "B"], pages.Where(p => p.LotNo is not null).Select(p => p.LotNo).Order());
        (string Code, string Place)[] here = [(first.Branch.Code, "A2"), (first.Branch.Code, "A2"), (first.Branch.Code, "A10")];
        (string Code, string Place)[] there = [(second.Branch.Code, "A1")];
        Assert.Equal(string.CompareOrdinal(first.Branch.Code, second.Branch.Code) < 0 ? [.. here, .. there] : [.. there, .. here],
            pages.Where(p => p.ProductId == one.Id).Select(p => (p.BranchCode, p.Place)));
        Assert.Equal((two.Id, "A10", 60), (pages[0].ProductId, pages[0].Place, pages[0].AgeDays));
        var last = pages[string.CompareOrdinal(one.InternalCode, two.InternalCode) < 0 ? 5 : 1];
        Assert.Equal((two.Id, "A2", 50), (last.ProductId, last.Place, last.AgeDays));
    }

    // ---- Süresi Dolan Ayırmalar ----------------------------------------------------------------------------------------

    /// <summary>Holds goods for the customer until a day; the API takes no day that is gone, so it is written in the table.</summary>
    private static async Task<OrderListItem> HeldAsync(StockWorld world, Guid customerId, DateOnly lastDay, params (Guid ProductId, decimal Quantity)[] goods)
    {
        var order = (await world.Admin.ReservedAsync(
            StockOperationTestData.Reservation(world, customerId, [.. goods.Select(g => new OperationLine(g.ProductId, g.Quantity))]))).Order.Header;
        await ExpiresAsync(world, order.Id, lastDay);
        return order;
    }

    private static Task<int> ExpiresAsync(StockWorld world, Guid id, DateOnly lastDay) =>
        world.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == id).ExecuteUpdateAsync(set => set.SetProperty(o => o.ExpiresAt, lastDay), Ct));

    [Fact]
    public async Task Expired_reservations_list_their_held_goods_and_not_the_last_day_itself()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var (one, two) = (await world.BearingAsync(), await world.BearingAsync());
        var (ayse, veli) = (await world.Admin.CreatePartyAsync(isSupplier: false), await world.Admin.CreatePartyAsync(isSupplier: false));
        // Two batches of the first card: one row all the same.
        await world.ReceiveAsync(one.Id, "AA01", 2, Ago(40));
        await world.ReceiveAsync(one.Id, "AA02", 50, Ago(30));
        await world.ReceiveAsync(two.Id, "AA01", 50);
        var expired = await HeldAsync(world, ayse.Id, Ago(10), (one.Id, 3), (two.Id, 1));
        var yesterday = await HeldAsync(world, veli.Id, Ago(1), (two.Id, 2));
        await HeldAsync(world, veli.Id, today, (one.Id, 4));
        await HeldAsync(world, veli.Id, Ago(-5), (one.Id, 5));
        var old = await world.OldReservationAsync(
            StockOperationTestData.Reservation(world, veli.Id, new OperationLine(one.Id, 6)), "AYR-" + Random.Shared.Next(100_000, 999_999));
        await ExpiresAsync(world, old, Ago(20));
        Assert.True((await world.QuantsAsync(one.Id)).Count(q => q.DocumentId == expired.Id && q.Quantity > 0) > 1);
        var filter = $"branchId={world.Branch.Id}";

        var list = await ExpiredAsync(world.Admin, filter);

        ProductSummary[] cards = [.. new[] { one, two }.OrderBy(p => p.InternalCode, StringComparer.Ordinal)];
        Assert.Equal(4, list.Total);
        Assert.Equal(
            [(old, one.Id, 6m, 20), (expired.Id, cards[0].Id, cards[0] == one ? 3m : 1m, 10), (expired.Id, cards[1].Id, cards[1] == one ? 3m : 1m, 10), (yesterday.Id, two.Id, 2m, 1)],
            list.Items.Select(r => (r.OrderId, r.ProductId, r.Quantity, r.DaysOverdue)));
        Assert.Equal(
            new ExpiredReservationRow(
                expired.Id, expired.Code, world.Branch.Code, ayse.Title, Ago(10), 10, one.Id, one.InternalCode, one.Designation, world.Brand.Name, true, 3, world.Piece.Name),
            list.Items.Single(r => r.OrderId == expired.Id && r.ProductId == one.Id));
        Assert.Equal([expired.Id, expired.Id], (await ExpiredAsync(world.Admin, $"{filter}&partyId={ayse.Id}")).Items.Select(r => r.OrderId));
        var pages = new List<ExpiredReservationRow>();
        for (var skip = 0; skip < 4; skip++)
        {
            var page = await ExpiredAsync(world.Admin, $"{filter}&skip={skip}&take=1");
            Assert.Equal(4, page.Total);
            pages.Add(Assert.Single(page.Items));
        }

        Assert.Equal(list.Items, pages);
    }

    [Fact]
    public async Task A_reservation_expires_at_midnight_in_Istanbul()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var lastDay = Ago(-3);
        await HeldAsync(world, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id, lastDay, (product.Id, 2));
        var midnight = IstanbulTime.StartOf(lastDay.AddDays(1));
        // Asked below the endpoint: a session does not outlive the days the clock is moved by.
        Task<ExpiredReservationList> Read() => AsUser.RunAsync(factory, world.AdminId, services => services.GetRequiredService<ExpiredReservationQueries>()
            .ListAsync(new ReportQuery(new Dictionary<string, string> { ["branchId"] = world.Branch.Id.ToString() }), Ct));

        var before = await AtAsync(midnight.AddSeconds(-30), Read);
        var after = await AtAsync(midnight, Read);

        Assert.Empty(before.Items);
        Assert.Equal((lastDay, 1), (Assert.Single(after.Items).ExpiresAt, after.Items[0].DaysOverdue));
    }

    [Fact]
    public async Task A_converted_or_emptied_reservation_is_not_listed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 50);
        var filter = $"branchId={world.Branch.Id}";
        var (converted, delivered, returned, partly) = (
            await HeldAsync(world, customer.Id, Ago(5), (product.Id, 1)), await HeldAsync(world, customer.Id, Ago(5), (product.Id, 2)),
            await HeldAsync(world, customer.Id, Ago(5), (product.Id, 3)), await HeldAsync(world, customer.Id, Ago(5), (product.Id, 4)));
        Assert.Equal([1m, 2m, 3m, 4m], (await ExpiredAsync(world.Admin, filter)).Items.Select(r => r.Quantity));
        var version = (await world.Admin.ReservationAsync(converted.Id)).Header.Version;

        await world.Admin.ActedAsync(converted.Id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), version));
        var delivery = (await world.Admin.ActedAsync(delivered.Id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!.MovementId;
        await world.Admin.ActedAsync(returned.Id, "return", new ReturnOrderRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 3)]));
        await world.Admin.ActedAsync(partly.Id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)]));

        var left = Assert.Single((await ExpiredAsync(world.Admin, filter)).Items);
        Assert.Equal((partly.Id, 3m), (left.OrderId, left.Quantity));

        // The goods of an undone delivery are held again, under a document that is still closed; the report repairs nothing.
        await UndoneAsync(world, delivery);
        var closed = await world.OrderRowAsync(delivered.Id);
        Assert.NotNull(closed.ClosedAt);
        var again = await ExpiredAsync(world.Admin, filter);
        Assert.Equal(new[] { (delivered.Id, 2m), (partly.Id, 3m) }, again.Items.Select(r => (r.OrderId, r.Quantity)));
        var untouched = await world.OrderRowAsync(delivered.Id);
        Assert.Equal((closed.ClosedAt, Convert.ToHexString(closed.RowVersion)), (untouched.ClosedAt, Convert.ToHexString(untouched.RowVersion)));
    }

    // ---- All three -----------------------------------------------------------------------------------------------------

    [Fact]
    public async Task The_three_keep_to_locations_and_permissions()
    {
        var mine = await StockWorld.CreateAsync(factory, true, "AA01");
        var other = await StockWorld.CreateAsync(factory, mine.Admin, true, "AA01");
        var product = await mine.BearingAsync();
        var customer = await mine.Admin.CreatePartyAsync(isSupplier: false);
        foreach (var (world, quantity) in new[] { (mine, 10m), (other, 8888m) })
        {
            await ReceivedAsync(world, product.Id, "AA01", quantity, 300, world.Open);
            await HeldAsync(world, customer.Id, Ago(3), (product.Id, quantity / 2));
        }

        using var stock = await ReaderAsync(mine, InventoryPermissions.StockView);
        using var orders = await ReaderAsync(mine, InventoryPermissions.ReservationsView);
        using var neither = await ReaderAsync(mine, InventoryPermissions.MovementsView, InventoryPermissions.StockExport, InventoryPermissions.BinsExport);
        using var nowhere = await NowhereAsync(mine, InventoryPermissions.StockView, InventoryPermissions.ReservationsView);

        Assert.Equal((1, 5m), ((await IdleAsync(stock, "")).Total, (await IdleAsync(stock, "")).Items.Single().Quantity));
        Assert.Equal((1, 5m), ((await PackagingAsync(stock, "")).Total, (await PackagingAsync(stock, "")).Items.Single().Quantity));
        Assert.Equal((1, 5m), ((await ExpiredAsync(orders, "")).Total, (await ExpiredAsync(orders, "")).Items.Single().Quantity));
        foreach (var (url, allowed, refused) in new[] { (Idle, stock, orders), (Packaging, stock, orders), (Expired, orders, stock) })
        {
            var text = await allowed.TextAsync(url);
            Assert.DoesNotContain(other.Branch.Code, text, StringComparison.Ordinal);
            Assert.DoesNotContain("4444", text, StringComparison.Ordinal);
            Assert.Contains("\"items\":[],\"total\":0", await nowhere.TextAsync(url), StringComparison.Ordinal);
            Assert.Equal((HttpStatusCode.Forbidden, null, ReportRules.NoStockAccessMessage), await allowed.RefusedAsync($"{url}?branchId={other.Branch.Id}"));
            Assert.Equal(HttpStatusCode.Forbidden, (await refused.RefusedAsync(url)).Status);
            Assert.Equal(HttpStatusCode.Forbidden, (await neither.RefusedAsync(url)).Status);
            Assert.Equal((HttpStatusCode.BadRequest, "branchId"), ((await allowed.RefusedAsync($"{url}?branchId=abc")).Status, (await allowed.RefusedAsync($"{url}?branchId=abc")).Field));
            Assert.Equal(HttpStatusCode.BadRequest, (await allowed.RefusedAsync($"{url}?skip=-1")).Status);
        }

        Assert.Equal((HttpStatusCode.BadRequest, "partyId"), ((await orders.RefusedAsync($"{Expired}?partyId=abc")).Status, (await orders.RefusedAsync($"{Expired}?partyId=abc")).Field));
    }

    [Fact]
    public async Task The_three_files_are_the_screens_lists()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var other = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var (one, two) = (await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await ReceivedAsync(world, one.Id, "AA01", 10, 300, world.Open, lot: "L-1");
        await ReceivedAsync(world, two.Id, "AA02", 20, 290, world.Open);
        await ReceivedAsync(other, two.Id, "AA01", 7, 280, world.Boxed);
        await DaysAgoAsync(250, () => world.SellAsync(one.Id, "AA01", 1));
        await HeldAsync(world, customer.Id, Ago(4), (one.Id, 2), (two.Id, 3));
        await HeldAsync(other, customer.Id, Ago(6), (two.Id, 1));
        var category = $"categoryId={world.Bearings.Id}";
        static string Day(DateOnly day) => day.ToString("dd.MM.yyyy", System.Globalization.CultureInfo.InvariantCulture);
        static string Number(decimal number) => number.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        var idle = (await IdleAsync(world.Admin, category)).Items;
        var (idleFile, idleName) = await ReportExportTests.FileAsync(world.Admin, "hareketsiz-stok", category);
        Assert.Equal(2, idle.Count);
        Assert.Matches(@"^Hareketsiz Stok \d{4}-\d{2}-\d{2}\.xlsx$", idleName);
        Assert.Equal(["İç kod", "Tam kod", "Marka", "Miktar", "Birim", "Lokasyonlar", "En eski giriş", "Son satış / kullanım", "Gün"], idleFile[0]);
        Assert.Equal(
            idle.Select(r => (string[])[
                r.InternalCode, r.Designation, r.BrandName!, Number(r.Quantity), r.BaseUnit, string.Join(" · ", r.ByBranch.Select(b => $"{b.BranchCode} {Number(b.Quantity)}")),
                Day(r.OldestReceipt), r.LastDemandAt is null ? "" : Day(Ago(250)), Number(r.IdleDays)]),
            idleFile.Skip(1));

        var packaging = (await PackagingAsync(world.Admin, category)).Items;
        var (packagingFile, packagingName) = await ReportExportTests.FileAsync(world.Admin, "acik-muhafaza", category);
        Assert.Equal(2, packaging.Count);
        Assert.Matches(@"^Açık - Eski Muhafazalı \d{4}-\d{2}-\d{2}\.xlsx$", packagingName);
        Assert.Equal(["İç kod", "Tam kod", "Marka", "Lokasyon", "Yer", "Muhafaza", "Giriş tarihi", "Gün", "Lot", "Miktar", "Birim"], packagingFile[0]);
        Assert.Equal(
            packaging.Select(r => (string[])[
                r.InternalCode, r.Designation, r.BrandName!, r.BranchCode, r.Place, r.Condition, Day(r.ReceiptDate), Number(r.AgeDays), r.LotNo ?? "", Number(r.Quantity), r.BaseUnit]),
            packagingFile.Skip(1));

        var expired = (await ExpiredAsync(world.Admin, $"partyId={customer.Id}")).Items;
        var (expiredFile, expiredName) = await ReportExportTests.FileAsync(world.Admin, "suresi-dolan-ayirmalar", $"partyId={customer.Id}");
        Assert.Equal(3, expired.Count);
        Assert.Matches(@"^Süresi Dolan Ayırmalar \d{4}-\d{2}-\d{2}\.xlsx$", expiredName);
        Assert.Equal(["Belge", "Lokasyon", "Müşteri", "Son gün", "Gecikme (gün)", "İç kod", "Tam kod", "Marka", "Miktar", "Birim"], expiredFile[0]);
        Assert.Equal(
            expired.Select(r => (string[])[
                r.Code, r.BranchCode, r.PartyName, Day(r.ExpiresAt), Number(r.DaysOverdue), r.InternalCode, r.Designation, r.BrandName!, Number(r.Quantity), r.BaseUnit]),
            expiredFile.Skip(1));

        // The screen's filters and its locations are the file's.
        using var stock = await ReaderAsync(world, InventoryPermissions.StockView, InventoryPermissions.StockExport);
        using var orders = await ReaderAsync(world, InventoryPermissions.ReservationsView, InventoryPermissions.BinsExport);
        Assert.Equal([$"{world.Branch.Code} 7", $"{world.Branch.Code} 17"], ReportExportTests.Column((await ReportExportTests.FileAsync(stock, "hareketsiz-stok", "")).Rows, "Lokasyonlar"));
        Assert.Equal(["2", "3"], ReportExportTests.Column((await ReportExportTests.FileAsync(orders, "suresi-dolan-ayirmalar", "")).Rows, "Miktar").Order());
        Assert.Equal(["L-1"], ReportExportTests.Column((await ReportExportTests.FileAsync(stock, "acik-muhafaza", "minDays=300")).Rows, "Lot"));
        Assert.Equal([two.InternalCode], ReportExportTests.Column((await ReportExportTests.FileAsync(stock, "hareketsiz-stok", "days=260")).Rows, "İç kod"));
        foreach (var (client, key, bad) in new[]
        {
            (stock, "hareketsiz-stok", "days=0"), (stock, "acik-muhafaza", "minDays=-1"), (orders, "suresi-dolan-ayirmalar", "partyId=abc"),
        })
        {
            foreach (var (query, status) in new[] { (bad, HttpStatusCode.BadRequest), ($"branchId={other.Branch.Id}", HttpStatusCode.Forbidden) })
            {
                using var refused = await client.GetAsync($"/api/excel/exports/{key}?{query}", Ct);
                Assert.True(refused.StatusCode == status, $"{key}?{query}: {refused.StatusCode}");
            }
        }
    }

    [Fact]
    public async Task The_idle_file_read_in_pages_is_the_whole_list()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        for (var i = 0; i < 5; i++)
        {
            await ReceivedAsync(world, (await world.BearingAsync()).Id, "AA01", i + 1, 200);
        }

        var query = new Dictionary<string, string> { ["branchId"] = world.Branch.Id.ToString() };
        var pages = await AsUser.RunAsync(factory, world.AdminId, async services =>
        {
            var source = services.GetServices<IExportSource>().Single(s => s.Key == "hareketsiz-stok");
            var context = new ExportContext(services.GetRequiredService<IImportPermissions>(), query);
            var read = new List<IReadOnlyList<IReadOnlyList<object?>>>();
            for (var skip = 0; skip <= 4; skip += 2)
            {
                read.Add(await source.ReadPageAsync(context, skip, 2, Ct));
                // Goods that come while the file is made are not in it.
                await ReceivedAsync(world, (await world.BearingAsync()).Id, "AA01", 9, 250);
            }

            return read;
        });

        Assert.Equal([2, 2, 1], pages.Select(p => p.Count));
        Assert.Equal([1m, 2m, 3m, 4m, 5m], pages.SelectMany(p => p).Select(r => (decimal)r[3]!).Order());
        Assert.Equal(8, (await IdleAsync(world.Admin, $"branchId={world.Branch.Id}")).Total);
    }
}
