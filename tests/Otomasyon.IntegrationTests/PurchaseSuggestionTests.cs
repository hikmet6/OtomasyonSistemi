using System.Data.Common;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;
using Otomasyon.Modules.Reporting.Purchasing;
using Otomasyon.SharedKernel;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Alım Önerisi (T2-12). The first sale of a database decides how many days every average rests on, so a test that sells in the
/// past has a database of its own; the others sell today only and all divide by 30 days. The clock stands at noon, so no test
/// runs into the next day.
/// </summary>
public sealed class PurchaseSuggestionTests : IClassFixture<ClockApiFactory>
{
    private static readonly DateOnly Today = IstanbulTime.DayOf(DateTimeOffset.UtcNow);

    private static readonly string[] Headers =
    [
        "Eşdeğer grup", "Ana kategori", "Birim", "Hedef ay", "Veri günü (90)", "Aylık ort. (30 gün)", "Aylık ort. (90 gün)", "Aylık ort. (365 gün)",
        "Bekleyen sipariş", "Raf + Gelenler", "Tahsisli", "Yolda", "Gidecekler (transfer)", "Rafa geri alınacak", "Kontrolde", "Eldeki", "Önerilen alım",
        "İç kod", "Tam kod", "Marka", "Kart durumu", "Satış (30 gün)", "Satış (90 gün)", "Satış (365 gün)", "Kart bekleyen", "Kart eldeki",
    ];

    private readonly ClockApiFactory factory;

    public PurchaseSuggestionTests(ClockApiFactory factory)
    {
        this.factory = factory;
        StandAt(factory, 0);
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<PurchaseSuggestionList> ListAsync(HttpClient client, string query = "") =>
        client.ReportAsync<PurchaseSuggestionList>("/reports/purchase-suggestion?" + query);

    /// <summary>The API over a database nobody else sells in.</summary>
    private static ClockApiFactory Own()
    {
        var own = new ClockApiFactory();
        StandAt(own, 0);
        return own;
    }

    private static void StandAt(ClockApiFactory factory, int daysAgo, string time = "12:00") =>
        factory.Clock.Offset = IstanbulTime.StartOf(Today.AddDays(-daysAgo)) + TimeSpan.Parse(time, CultureInfo.InvariantCulture) - DateTimeOffset.UtcNow;

    private static async Task<T> DaysAgoAsync<T>(ClockApiFactory factory, int days, Func<Task<T>> work, string time = "12:00")
    {
        StandAt(factory, days, time);
        try
        {
            return await work();
        }
        finally
        {
            StandAt(factory, 0);
        }
    }

    /// <summary>A category whose cards are equivalents only by a group kept by hand.</summary>
    private static Task<CategorySummary> CategoryAsync(StockWorld world, int? target = null, Guid? parent = null, string name = "Rulman") =>
        world.Admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(
            CatalogTestData.NewName(name), CatalogTestData.NewPrefix(), parent, TargetMonths: target, EquivalenceMode: EquivalenceMode.Manual));

    private static Task<ProductSummary> CardAsync(StockWorld world, CategorySummary category, string? designation = null, UnitSummary? unit = null, BrandSummary? brand = null) =>
        world.Admin.CreateProductAsync(new SaveProductRequest(
            category.Id, null, (brand ?? world.Brand).Id, designation ?? "KART-" + Guid.NewGuid().ToString("N")[..8], null, (unit ?? world.Piece).Id));

    private static Task<EquivalenceGroupSummary> GroupedAsync(StockWorld world, params ProductSummary[] cards) =>
        SalesReportTests.GroupedAsync(world.Admin, CatalogTestData.NewName("Eşdeğerler"), cards);

    private static async Task PassiveAsync(StockWorld world, Guid productId)
    {
        var card = await world.Admin.CardAsync(productId);
        using var saved = await world.Admin.PutAsJsonAsync($"/api/products/{card.Id}", new SaveProductRequest(
            card.CategoryId, card.BaseCodeId, card.BrandId, card.Designation, card.Name, card.UnitId, IsActive: false, RowVersion: card.RowVersion), Ct);
        Assert.True(saved.IsSuccessStatusCode, await saved.Content.ReadAsStringAsync(Ct));
    }

    /// <summary>Sells a card today out of goods that came for it, and leaves <paramref name="left"/> on the shelf.</summary>
    private static async Task SoldAsync(StockWorld world, Guid productId, decimal sold, decimal left = 0, string shelf = "A-01")
    {
        if (sold + left > 0)
        {
            await world.ReceiveAsync(productId, shelf, sold + left);
        }

        if (sold > 0)
        {
            await world.SellAsync(productId, shelf, sold);
        }
    }

    // ---- The numbers ---------------------------------------------------------------------------------------------------

    /// <summary>The main example of the issue, worked out by hand: 60 a month x 2 months + 5 waiting - 68 on hand = 57.</summary>
    [Fact]
    public async Task The_suggestion_matches_the_hand_calculation()
    {
        await using var own = Own();
        var route = await TransferRoute.CreateAsync(own);
        var (depot, shop, admin) = (route.Source, route.Target, route.Source.Admin);
        var root = await CategoryAsync(depot, target: 2);
        var category = await CategoryAsync(depot, parent: root.Id, name: "Sabit bilyalı");
        var brands = new List<BrandSummary>();
        var cards = new List<ProductSummary>();
        foreach (var name in new[] { "SKF", "FAG", "ORS", "NSK" })
        {
            brands.Add(await admin.BrandAsync(name));
            cards.Add(await CardAsync(depot, category, "6004 " + name, brand: brands[^1]));
        }

        var group = await GroupedAsync(depot, [.. cards]);
        var (k1, k2, k3, k4) = (cards[0].Id, cards[1].Id, cards[2].Id, cards[3].Id);

        // What was sold, and what looks like a sale and is none.
        await depot.ReceiveAsync(k1, "A-01", 50);
        var wrong = await DaysAgoAsync(own, 3, () => depot.SellAsync(k1, "A-01", 50));
        Assert.True((await DaysAgoAsync(own, 3, () => depot.ReverseAsync(wrong.MovementId, "Yanlış girildi"))).Succeeded);
        await DaysAgoAsync(own, 40, () => depot.SellAsync(k1, "A-01", 30));
        await DaysAgoAsync(own, 3, () => depot.PostedAsync(new PostingRequest(MovementKind.InternalUse, [StockWorld.Out(k1, 7, depot.Bin("A-01").Id)])));
        await shop.ReceiveAsync(k2, "B-01", 24);
        await DaysAgoAsync(own, 20, () => shop.SellAsync(k2, "B-01", 24));
        await shop.ReceiveAsync(k1, "B-01", 23);
        await DaysAgoAsync(own, 5, () => shop.SellAsync(k1, "B-01", 16));
        await depot.ReceiveAsync(k4, "A-01", 16);
        await DaysAgoAsync(own, 5, () => depot.SellAsync(k4, "A-01", 12));

        // K1: 13 are left at the depot and 7 at the shop.
        await depot.ReceiveAsync(k1, "A-01", 21);
        await depot.DamageAsync(k1, "A-01", 3);
        await admin.ReservedAsync(StockOperationTestData.Reservation(depot, (await admin.CreatePartyAsync(isSupplier: false)).Id, new OperationLine(k1, 1)));
        var onTheWay = route.For(await route.OpenedAsync(new TransferProduct(k1, 10)));
        await onTheWay.PickedAsync(k1, 10);
        await admin.DispatchedAsync(onTheWay.Document.Id);
        var cancelled = await shop.OrderedAsync((k1, 2));
        await PickedAtShopAsync(route, cancelled, 2);
        await route.CancelledAsync(cancelled);
        await admin.ReceiptWithAsync(depot, ReceiptTestData.Line(k1, 6));

        // K2: an order for 15 with 3 allocated, 2 picked and 5 on the way, and a transfer for nobody that is half picked.
        await depot.ReceiveAsync(k2, "A-01", 17);
        await shop.ReceiveAsync(k2, "B-01", 5);
        var order = await shop.OrderedAsync((k2, 15));
        (order, var bound) = await route.FetchedAsync(order, (k2, 5));
        await PickedAtShopAsync(route, order, 2);
        await depot.PostedAsync(bound.Picking(k2, 5));
        await admin.DispatchedAsync(bound.Document.Id);
        await route.For(await route.OpenedAsync(new TransferProduct(k2, 6))).PickedAsync(k2, 4);

        await depot.ReceiveAsync(k3, "A-01", 9);
        await PassiveAsync(depot, k4);

        var (a, b) = (depot.Branch.Id, shop.Branch.Id);
        Assert.Equal([(a, BinKind.Shelf, 20m), (a, BinKind.Reserved, 1), (a, BinKind.Damaged, 3), (a, BinKind.InTransit, 10), (b, BinKind.Shelf, 5), (b, BinKind.Outgoing, 2)],
            await BalancesAsync(depot, shop, k1));
        Assert.Equal([(a, BinKind.Shelf, 8m), (a, BinKind.Outgoing, 4), (a, BinKind.InTransit, 5), (b, BinKind.Shelf, 3), (b, BinKind.Outgoing, 2)],
            await BalancesAsync(depot, shop, k2));
        Assert.Equal([(a, BinKind.Shelf, 9m)], await BalancesAsync(depot, shop, k3));
        Assert.Equal([(a, BinKind.Shelf, 4m)], await BalancesAsync(depot, shop, k4));
        Assert.Equal((3m, 5m), ((await route.OrderAsync(order)).State(k2).Allocated, (await route.OrderAsync(order)).State(k2).Waiting));

        var list = await ListAsync(admin);

        Assert.Equal(new PurchaseDataDays(30, 41, 41), list.DataDays);
        Assert.Equal(1, list.Total);
        var row = Assert.Single(list.Items);
        Assert.Equal(($"G:{group.Id}", SaleGroupKind.Group, group.Name, (string?)null, depot.Piece.Id, depot.Piece.Name),
            (row.BucketKey, row.Kind, row.Label, row.RootCategoryName, row.BaseUnitId, row.BaseUnit));
        Assert.Equal((52m, 60m, 60m, 2, 5m), (row.Monthly30, row.Monthly90, row.Monthly365, row.TargetMonths, row.Waiting));
        Assert.Equal(new PurchaseStockParts(49, 3, 10, 4, 2, 6), row.Stock);
        Assert.Equal(68m, row.Stock.OnHand);
        Assert.Equal(57m, row.Suggestion);
        PurchaseCard Card(int index, bool isActive, decimal month, decimal quarter, decimal waiting, PurchaseStockParts stock) => new(
            cards[index].Id, cards[index].InternalCode, cards[index].Designation, brands[index].Name, isActive, month, quarter, quarter, waiting, stock);
        Assert.Equal(
            [
                Card(0, true, 16, 46, 0, new(25, 0, 10, 0, 2, 6)),
                Card(1, true, 24, 24, 5, new(11, 3, 0, 4, 0, 0)),
                Card(3, false, 12, 12, 0, new(4, 0, 0, 0, 0, 0)),
                Card(2, true, 0, 0, 0, new(9, 0, 0, 0, 0, 0)),
            ],
            row.Cards);
        Assert.Equal([43m, 12m, 4m, 9m], row.Cards.Select(c => c.Stock.OnHand));
    }

    [Fact]
    public async Task A_full_history_divides_by_ninety()
    {
        await using var own = Own();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var category = await CategoryAsync(world, target: 4);
        var card = await CardAsync(world, category, unit: world.Metre);
        // Most cards have no figure, as in a new shop: the names are then read of the listed ones alone.
        for (var i = 0; i < 4; i++)
        {
            await CardAsync(world, category);
        }

        await world.ReceiveAsync(card.Id, "A-01", 1585.35m);
        foreach (var (days, quantity) in new[] { (100, 500m), (90, 1000m), (89, 40.1m), (10, 35m) })
        {
            await DaysAgoAsync(own, days, () => world.SellAsync(card.Id, "A-01", quantity));
        }

        var list = await ListAsync(world.Admin);

        Assert.Equal(new PurchaseDataDays(30, 90, 101), list.DataDays);
        var row = Assert.Single(list.Items);
        Assert.Equal((SaleGroupKind.Single, card.Designation, 4), (row.Kind, row.Label, row.TargetMonths));
        Assert.Equal((35m, 25.033m, 467.851m), (row.Monthly30, row.Monthly90, row.Monthly365));
        Assert.Equal((10.25m, 89.884m), (row.Stock.OnHand, row.Suggestion));
        Assert.Equal((world.Metre.Name, card.InternalCode, card.Designation, world.Brand.Name),
            (row.BaseUnit, row.Cards.Single().InternalCode, row.Cards.Single().Designation, row.Cards.Single().BrandName));
    }

    /// <summary>A period is whole Istanbul days, today included: a sale after 21:00 UTC belongs to the next one.</summary>
    [Fact]
    public async Task The_periods_begin_and_end_at_Istanbuls_midnight()
    {
        await using var own = Own();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var card = await CardAsync(world, await CategoryAsync(world));
        await world.ReceiveAsync(card.Id, "A-01", 1000);
        foreach (var (days, time, quantity) in new[]
        {
            (365, "23:30", 512m), (364, "00:30", 256), (90, "23:30", 128), (89, "00:30", 64), (30, "23:30", 32), (29, "00:30", 4), (0, "00:30", 2), (0, "23:30", 1),
        })
        {
            await DaysAgoAsync(own, days, () => world.SellAsync(card.Id, "A-01", quantity), time);
        }

        var list = await ListAsync(world.Admin, "all=true");

        Assert.Equal(new PurchaseDataDays(30, 90, 365), list.DataDays);
        var sold = Assert.Single(Assert.Single(list.Items).Cards);
        Assert.Equal((7m, 7m + 32 + 64, 7m + 32 + 64 + 128 + 256), (sold.Sales30, sold.Sales90, sold.Sales365));
    }

    [Fact]
    public async Task Without_any_sale_only_waiting_orders_are_suggested()
    {
        await using var own = Own();
        var route = await TransferRoute.CreateAsync(own);
        var category = await CategoryAsync(route.Source);
        var (wanted, elsewhere, idle) = (await CardAsync(route.Source, category), await CardAsync(route.Source, category), await CardAsync(route.Source, category));
        await route.Source.ReceiveAsync(wanted.Id, "A-01", 3);
        await route.Source.OrderedAsync((wanted.Id, 8));
        await route.Source.ReceiveAsync(elsewhere.Id, "A-01", 4);
        await route.Target.OrderedAsync((elsewhere.Id, 5));
        await route.Source.ReceiveAsync(idle.Id, "A-01", 2);

        var suggested = await ListAsync(route.Source.Admin);
        var all = await ListAsync(route.Source.Admin, "all=true");

        Assert.Equal(new PurchaseDataDays(0, 0, 0), suggested.DataDays);
        Assert.Equal([(wanted.Designation, 0m, 5m, 0m, 5m), (elsewhere.Designation, 0m, 5m, 4m, 1m)],
            suggested.Items.Select(r => (r.Label, r.Monthly90, r.Waiting, r.Stock.OnHand, r.Suggestion)));
        Assert.Equal((3, 0m), (all.Total, all.Items.Single(r => r.Label == idle.Designation).Suggestion));
    }

    [Fact]
    public async Task A_reversed_first_sale_does_not_start_the_history()
    {
        await using var own = Own();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var card = await CardAsync(world, await CategoryAsync(world));
        await world.ReceiveAsync(card.Id, "A-01", 100);
        var wrong = await DaysAgoAsync(own, 50, () => world.SellAsync(card.Id, "A-01", 80));
        Assert.True((await world.ReverseAsync(wrong.MovementId, "Yanlış girildi")).Succeeded);
        await world.SellAsync(card.Id, "A-01", 6);

        var first = await ListAsync(world.Admin, "all=true");
        await DaysAgoAsync(own, 2, () => world.SellAsync(card.Id, "A-01", 54));
        var second = await ListAsync(world.Admin);

        Assert.Equal((new PurchaseDataDays(1, 1, 1), 6m, 0m), (first.DataDays, first.Items.Single().Monthly90, first.Items.Single().Suggestion));
        // Three days of history, and still a month's sales are not taken for more than were sold.
        Assert.Equal((new PurchaseDataDays(3, 3, 3), 60m), (second.DataDays, second.Items.Single().Monthly90));
        Assert.Equal((60m * 3) - 40, second.Items.Single().Suggestion);
    }

    // ---- What is one row -----------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_group_in_two_units_is_two_rows()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var category = await CategoryAsync(world, target: 1);
        var (byPiece, byMetre) = (await CardAsync(world, category), await CardAsync(world, category, unit: world.Metre));
        var group = await GroupedAsync(world, byPiece, byMetre);
        await SoldAsync(world, byPiece.Id, 10, left: 4);
        await SoldAsync(world, byMetre.Id, 7.5m, left: 0.25m);

        var list = await ListAsync(world.Admin, $"categoryId={category.Id}");

        Assert.Equal([(world.Metre.Id, world.Metre.Name, 7.5m, 0.25m, 7.25m), (world.Piece.Id, world.Piece.Name, 10m, 4m, 6m)],
            list.Items.Select(r => (r.BaseUnitId, r.BaseUnit, r.Monthly90, r.Stock.OnHand, r.Suggestion)));
        Assert.All(list.Items, r => Assert.Equal(($"G:{group.Id}", group.Name, 1), (r.BucketKey, r.Label, r.Cards.Count)));
    }

    [Fact]
    public async Task Cards_of_one_key_are_one_row_and_a_card_whose_code_is_not_clear_is_alone()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var bearings = await world.Admin.BearingsAsync();
        var (sold, held) = (await bearings.CardAsync("SKF", "6004 2RS"), await bearings.CardAsync("FAG", "6004-2RSR"));
        var unclear = await bearings.CardAsync("SKF", "6004 2RS QQ7");
        await SoldAsync(world, sold.Id, 10);
        await SoldAsync(world, held.Id, 0, left: 4);
        await SoldAsync(world, unclear.Id, 1);
        var root = (await world.Admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == bearings.Setup.Category.ParentId).Name;

        var list = await ListAsync(world.Admin, $"categoryId={bearings.Setup.Category.Id}");

        Assert.Equal(
            [("6004 · MUHUR-2", SaleGroupKind.Key, (string?)root, 26m, 2), (unclear.Designation, SaleGroupKind.Single, null, 3m, 1)],
            list.Items.Select(r => (r.Label, r.Kind, r.RootCategoryName, r.Suggestion, r.Cards.Count)));
    }

    [Fact]
    public async Task A_bucket_without_an_active_card_is_not_listed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var category = await CategoryAsync(world);
        var (alone, passive, active) = (await CardAsync(world, category), await CardAsync(world, category), await CardAsync(world, category, unit: world.Metre));
        await GroupedAsync(world, passive, active);
        await SoldAsync(world, alone.Id, 5);
        await SoldAsync(world, passive.Id, 5);
        await SoldAsync(world, active.Id, 5);
        await PassiveAsync(world, alone.Id);
        await PassiveAsync(world, passive.Id);

        // An active card in metres keeps no row in pieces alive.
        Assert.Equal([world.Metre.Id], (await ListAsync(world.Admin, $"categoryId={category.Id}&all=true")).Items.Select(r => r.BaseUnitId));
    }

    [Fact]
    public async Task Passive_cards_sales_and_stock_count_beside_an_active_card_with_nothing()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (much, little) = (await CategoryAsync(world, target: 9), await CategoryAsync(world, target: 2));
        // The new card is made before the passive one of its category, so its internal code is the lower one.
        var (active, held, sold) = (await CardAsync(world, little), await CardAsync(world, little), await CardAsync(world, much));
        var (otherUnit, idle) = (await CardAsync(world, much, unit: world.Metre), await CardAsync(world, much));
        var group = await GroupedAsync(world, sold, held, active, otherUnit, idle);
        await SoldAsync(world, sold.Id, 10);
        await SoldAsync(world, held.Id, 0, left: 3);
        foreach (var passive in new[] { sold, held, idle })
        {
            await PassiveAsync(world, passive.Id);
        }

        // The card to buy is named after those with figures, and its code and its category find the row, on the screen and in the file.
        foreach (var filter in new[]
        {
            $"categoryId={much.Id}", $"categoryId={little.Id}", $"text={active.InternalCode}", $"text={active.Designation}", $"categoryId={little.Id}&text={active.InternalCode}",
        })
        {
            var list = await ListAsync(world.Admin, filter);
            Assert.True(list.Total == 1, $"{filter}: {list.Total}");
            var row = list.Items.Single();

            // The months to keep are those of the card that is still bought.
            Assert.Equal((2, 10m, 3m, 17m), (row.TargetMonths, row.Monthly90, row.Stock.OnHand, row.Suggestion));
            Assert.Equal([(sold.Id, false), (held.Id, false), (active.Id, true)], row.Cards.Select(c => (c.ProductId, c.IsActive)));
            Assert.Equal(new PurchaseCard(active.Id, active.InternalCode, active.Designation, world.Brand.Name, true, 0, 0, 0, 0, new(0, 0, 0, 0, 0, 0)), row.Cards[^1]);

            var (file, _) = await ReportExportTests.FileAsync(world.Admin, "alim-onerisi", filter);
            Assert.Equal([group.Name, group.Name, group.Name, group.Name], ReportExportTests.Column(file, "Eşdeğer grup"));
            Assert.Equal(["", sold.InternalCode, held.InternalCode, active.InternalCode], ReportExportTests.Column(file, "İç kod"));
            Assert.Equal(["", "Pasif", "Pasif", "Aktif"], ReportExportTests.Column(file, "Kart durumu"));
            Assert.Equal(["", "10", "0", "0"], ReportExportTests.Column(file, "Satış (90 gün)"));
            Assert.Equal(["", "0", "3", "0"], ReportExportTests.Column(file, "Kart eldeki"));
        }

        // A card in another unit is not bought for this row, and a passive one with nothing not at all.
        Assert.Equal(0, (await ListAsync(world.Admin, $"text={otherUnit.InternalCode}&all=true")).Total);
        Assert.Equal(0, (await ListAsync(world.Admin, $"text={idle.InternalCode}&all=true")).Total);
    }

    // ---- Filters, order and pages --------------------------------------------------------------------------------------

    [Fact]
    public async Task Only_suggested_rows_are_listed_unless_all_is_asked()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var category = await CategoryAsync(world);
        var (needed, enough, idle) = (await CardAsync(world, category), await CardAsync(world, category), await CardAsync(world, category));
        await CardAsync(world, category);
        await SoldAsync(world, needed.Id, 10);
        await SoldAsync(world, enough.Id, 1, left: 50);
        await SoldAsync(world, idle.Id, 0, left: 5);

        foreach (var query in new[] { "", "&all=false" })
        {
            var suggested = await ListAsync(world.Admin, $"categoryId={category.Id}{query}");
            Assert.Equal((1, needed.Designation, 30m), (suggested.Total, suggested.Items.Single().Label, suggested.Items.Single().Suggestion));
        }

        // A card nobody asked for and nobody has is no row.
        var all = await ListAsync(world.Admin, $"categoryId={category.Id}&all=true&take=2");
        Assert.Equal((3, 2), (all.Total, all.Items.Count));
    }

    [Fact]
    public async Task Text_and_category_choose_whole_buckets_and_change_no_number()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var parent = await CategoryAsync(world, name: "Gres");
        var child = await CategoryAsync(world, parent: parent.Id, name: "Alt");
        var brand = await world.Admin.CreateBrandAsync(CatalogTestData.NewName("Işıl"));
        var (a, b, c) = (await CardAsync(world, child, "LGMT 2/1", brand: brand), await CardAsync(world, parent, "ALVANIA-EP2"), await CardAsync(world, parent, "MOBILUX", world.Metre));
        var (unlisted, outside) = (await CardAsync(world, parent, "ADI-YOK"), await CardAsync(world, parent, "BAŞKA"));
        var group = await GroupedAsync(world, a, b, c, unlisted);
        await SoldAsync(world, a.Id, 1);
        await SoldAsync(world, b.Id, 0, left: 1);
        await SoldAsync(world, c.Id, 4);
        await SoldAsync(world, outside.Id, 8);
        var whole = (await ListAsync(world.Admin, $"categoryId={parent.Id}")).Items.Where(r => r.Kind == SaleGroupKind.Group).ToList();
        Assert.Equal([12m, 2m], whole.Select(r => r.Suggestion));

        foreach (var filter in new[]
        {
            $"text={a.InternalCode}", $"text={a.InternalCode.ToLowerInvariant()}", "text=alvania ep", $"text={brand.Name.ToLowerInvariant()}", $"text={group.Name}",
            $"text={group.Name.ToLowerInvariant()}", $"categoryId={child.Id}", $"categoryId={child.Id}&text={a.InternalCode}", $"categoryId={child.Id}&text={group.Name}",
        })
        {
            var list = await ListAsync(world.Admin, filter);
            Assert.True(list.Total == 2, $"{filter}: {list.Total}");
            Assert.Equal(JsonSerializer.Serialize(whole), JsonSerializer.Serialize(list.Items));
        }

        // The card in the category must be the one the text means, unless the text means the group.
        Assert.Equal(0, (await ListAsync(world.Admin, $"categoryId={child.Id}&text={b.InternalCode}")).Total);
        Assert.Equal(0, (await ListAsync(world.Admin, $"text={unlisted.InternalCode}&all=true")).Total);
        Assert.Equal(3, (await ListAsync(world.Admin, $"categoryId={parent.Id}")).Total);
    }

    [Fact]
    public async Task The_three_sorts_are_stable_across_pages()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var category = await CategoryAsync(world);
        var other = await world.Admin.CreateBrandAsync();
        var twins = new List<Guid>();
        foreach (var (name, sold, left, brand) in new[]
        {
            ("Çam", 5m, 0m, world.Brand), ("Cam", 5, 0, world.Brand), ("İnce", 9, 20, world.Brand), ("Ilık", 1, 0, world.Brand), ("Zar", 9, 0, world.Brand),
            ("ada", 1, 0, world.Brand), ("Zar", 9, 0, other),
        })
        {
            var card = await CardAsync(world, category, name, brand: brand);
            await SoldAsync(world, card.Id, sold, left);
            if (name == "Zar")
            {
                twins.Add(card.Id);
            }
        }

        foreach (var (query, order) in new (string, string[])[]
        {
            ("", ["Zar", "Zar", "Cam", "Çam", "İnce", "ada", "Ilık"]),
            ("&sort=suggestion", ["Zar", "Zar", "Cam", "Çam", "İnce", "ada", "Ilık"]),
            ("&sort=speed", ["İnce", "Zar", "Zar", "Cam", "Çam", "ada", "Ilık"]),
            ("&sort=code", ["ada", "Cam", "Çam", "Ilık", "İnce", "Zar", "Zar"]),
        })
        {
            var whole = await ListAsync(world.Admin, $"categoryId={category.Id}{query}");
            var pages = new List<PurchaseSuggestionRow>();
            for (var skip = 0; skip < 7; skip += 2)
            {
                var page = await ListAsync(world.Admin, $"categoryId={category.Id}{query}&skip={skip}&take=2");
                Assert.Equal(7, page.Total);
                pages.AddRange(page.Items);
            }

            Assert.Equal(order, whole.Items.Select(r => r.Label));
            Assert.Equal(whole.Items.Select(r => r.BucketKey), pages.Select(r => r.BucketKey));
            Assert.Equal(twins.Select(id => $"P:{id}").Order(StringComparer.Ordinal), whole.Items.Where(r => r.Label == "Zar").Select(r => r.BucketKey));
        }
    }

    [Fact]
    public async Task A_filter_that_cannot_be_read_is_refused()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var (query, field) in new[] { ("sort=hepsi", "sort"), ("all=evet", "all"), ("categoryId=rulman", "categoryId") })
        {
            Assert.Equal((HttpStatusCode.BadRequest, field, ReportRules.BadFilterMessage), await admin.RefusedAsync("/reports/purchase-suggestion?" + query));
        }

        foreach (var (query, field) in new[] { ("take=0", "take"), ("take=201", "take"), ("skip=-1", "skip"), ("text=6", "text") })
        {
            var refused = await admin.RefusedAsync("/reports/purchase-suggestion?" + query);
            Assert.Equal((HttpStatusCode.BadRequest, field), (refused.Status, refused.Field));
        }
    }

    // ---- Who sees it ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_user_with_one_location_sees_every_locations_figures()
    {
        var depot = await StockWorld.CreateAsync(factory, true, "A-01");
        var shop = await StockWorld.CreateAsync(factory, depot.Admin, true, "A-01");
        var category = await CategoryAsync(depot);
        var card = await CardAsync(depot, category);
        await SoldAsync(depot, card.Id, 10, left: 2);
        await SoldAsync(shop, card.Id, 5, left: 1);
        string[] buyer = [InventoryPermissions.PurchaseSuggestionView, InventoryPermissions.PurchaseSuggestionExport];
        using var manager = await shop.OperatorAsync(buyer, BranchAccessLevel.View);
        var (_, nowhere) = await factory.SignedInWithAsync(depot.Admin, "yersiz." + Guid.NewGuid().ToString("N")[..8], buyer);

        foreach (var client in new[] { depot.Admin, manager, nowhere })
        {
            var row = Assert.Single((await ListAsync(client, $"categoryId={category.Id}")).Items);
            Assert.Equal((15m, 3m, 42m), (row.Monthly90, row.Stock.OnHand, row.Suggestion));

            var (file, _) = await ReportExportTests.FileAsync(client, "alim-onerisi", $"categoryId={category.Id}");
            foreach (var (header, group, own) in new[] { ("Aylık ort. (90 gün)", "15", ""), ("Eldeki", "3", ""), ("Önerilen alım", "42", ""), ("Satış (90 gün)", "", "15"), ("Kart eldeki", "", "3") })
            {
                Assert.Equal([group, own], ReportExportTests.Column(file, header));
            }
        }
    }

    [Fact]
    public async Task Without_the_permission_the_report_and_its_file_are_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        using var stock = await world.OperatorAsync(
            [InventoryPermissions.MovementsView, InventoryPermissions.MovementsExport, InventoryPermissions.StockView, InventoryPermissions.StockExport, InventoryPermissions.PriceView]);
        using var reader = await world.OperatorAsync([InventoryPermissions.PurchaseSuggestionView]);
        using var exporter = await world.OperatorAsync([InventoryPermissions.PurchaseSuggestionExport]);
        using var both = await world.OperatorAsync([InventoryPermissions.PurchaseSuggestionView, InventoryPermissions.PurchaseSuggestionExport]);

        foreach (var (client, report, file) in new[]
        {
            (stock, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (reader, HttpStatusCode.OK, HttpStatusCode.Forbidden),
            (exporter, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (both, HttpStatusCode.OK, HttpStatusCode.OK),
        })
        {
            using var read = await client.GetAsync("/api/reports/purchase-suggestion", Ct);
            using var exported = await client.GetAsync("/api/excel/exports/alim-onerisi", Ct);
            Assert.Equal((report, file), (read.StatusCode, exported.StatusCode));
        }
    }

    // ---- The file and the moment ---------------------------------------------------------------------------------------

    [Fact]
    public async Task The_file_has_one_group_row_and_its_card_rows_and_sums_count_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var bearings = await world.Admin.BearingsAsync();
        var (sold, held, idle) = (await bearings.CardAsync("SKF", "6004 2RS"), await bearings.CardAsync("FAG", "6004-2RSR"), await bearings.CardAsync("SKF", "6005 ZZ"));
        await SoldAsync(world, sold.Id, 10);
        await world.OrderedAsync((sold.Id, 3));
        await SoldAsync(world, held.Id, 2, left: 4);
        await SoldAsync(world, idle.Id, 0, left: 7);
        await PassiveAsync(world, held.Id);
        var root = (await world.Admin.GetFromJsonAsync<List<CategorySummary>>("/api/categories", Ct))!.Single(c => c.Id == bearings.Setup.Category.ParentId).Name;
        var (query, unit) = ($"categoryId={bearings.Setup.Category.Id}", bearings.Setup.Unit.Name);
        var days = (await ListAsync(world.Admin, query)).DataDays.Last90.ToString(CultureInfo.InvariantCulture);

        var (rows, name) = await ReportExportTests.FileAsync(world.Admin, "alim-onerisi", query);
        var (all, _) = await ReportExportTests.FileAsync(world.Admin, "alim-onerisi", query + "&all=true&sort=code");

        Assert.Matches(@"^Alım Önerisi \d{4}-\d{2}-\d{2}\.xlsx$", name);
        string[] none = ["", "", "", "", "", "", "", "", "", "", "", "", "", ""];
        Assert.Equal(
            [
                Headers,
                ["6004 · MUHUR-2", root, unit, "3", days, "12", "12", "12", "3", "4", "0", "0", "0", "0", "0", "4", "35", "", "", "", "", "", "", "", "", ""],
                ["6004 · MUHUR-2", root, unit, .. none, sold.InternalCode, "6004 2RS", "SKF", "Aktif", "10", "10", "10", "3", "0"],
                ["6004 · MUHUR-2", root, unit, .. none, held.InternalCode, "6004-2RSR", "FAG", "Pasif", "2", "2", "2", "0", "4"],
            ],
            rows);
        Assert.Equal(["6004 · MUHUR-2", "6004 · MUHUR-2", "6004 · MUHUR-2", "6005 · KAPAK-2", "6005 · KAPAK-2"], ReportExportTests.Column(all, "Eşdeğer grup"));
        decimal Sum(string header) => ReportExportTests.Column(all, header).Where(v => v.Length > 0).Sum(v => decimal.Parse(v, CultureInfo.InvariantCulture));
        Assert.Equal((11m, 11m, 3m, 3m), (Sum("Eldeki"), Sum("Kart eldeki"), Sum("Bekleyen sipariş"), Sum("Kart bekleyen")));
        Assert.Equal((12m, 12m, 35m), (Sum("Aylık ort. (90 gün)"), Sum("Satış (90 gün)"), Sum("Önerilen alım")));
    }

    /// <summary>
    /// The sales are read by this module, then the stock by another, then the receipts in control by this one: goods sold or brought
    /// between two of the reads are in none of them.
    /// </summary>
    [Fact]
    public async Task The_sales_and_the_stock_are_of_one_moment()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var category = await CategoryAsync(world);
        var card = await CardAsync(world, category);
        await SoldAsync(world, card.Id, 10, left: 6);
        await using var scope = factory.Services.CreateAsyncScope();
        var stock = new BusyStock(scope.ServiceProvider.GetRequiredService<IPurchaseStock>(), async () =>
        {
            await world.SellAsync(card.Id, "A-01", 4);
            await world.Admin.ReceiptWithAsync(world, ReceiptTestData.Line(card.Id, 5));
        });
        var queries = ActivatorUtilities.CreateInstance<PurchaseQueries>(scope.ServiceProvider, stock);

        var before = Assert.Single((await queries.ListAsync(new ReportQuery(new Dictionary<string, string> { ["categoryId"] = $"{category.Id}" }), Ct)).Items);
        var after = Assert.Single((await ListAsync(world.Admin, $"categoryId={category.Id}")).Items);

        Assert.Equal((10m, 6m, 0m, 24m), (before.Monthly90, before.Stock.Shelf, before.Stock.InControl, before.Suggestion));
        Assert.Equal((14m, 2m, 5m, 35m), (after.Monthly90, after.Stock.Shelf, after.Stock.InControl, after.Suggestion));
    }

    /// <summary>The stock figures of a business that goes on working between the reading of its sales and that of its stock.</summary>
    private sealed class BusyStock(IPurchaseStock stock, Func<Task> work) : IPurchaseStock
    {
        public async Task<IReadOnlyList<ProductPurchaseStock>> ReadAsync(DbTransaction transaction, CancellationToken cancellationToken = default)
        {
            await work();
            return await stock.ReadAsync(transaction, cancellationToken);
        }
    }

    /// <summary>All balances of the card, the first location first; the kinds in their own order.</summary>
    private static async Task<List<(Guid Branch, BinKind Kind, decimal Quantity)>> BalancesAsync(StockWorld first, StockWorld second, Guid productId) =>
        [.. (await first.QuantsAsync(productId)).Where(q => q.Quantity > 0)
            .GroupBy(q => (q.BranchId, q.BinKind)).Select(g => (g.Key.BranchId, g.Key.BinKind, g.Sum(q => q.Quantity)))
            .OrderBy(b => b.BranchId == second.Branch.Id).ThenBy(b => b.BinKind)];

    /// <summary>Picks goods of the shop's shelf B-01 into the order's Gidecekler.</summary>
    private static async Task PickedAtShopAsync(TransferRoute route, OrderDetail order, decimal quantity)
    {
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, quantity));
    }
}
