using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// İkmal Önerisi (T2-07, K3-K6): what a location is short of by its min, less what is already coming to it, up to its max and
/// no more than the sending location has free. The numbers are those of the brief's examples A, B and C.
/// </summary>
public sealed class ReplenishmentTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    /// <summary>Example A: 4 at the store, TR-1 with 6 on the way, TR-2 asking for 5 of which 2 are picked, and plenty left at the depot.</summary>
    private async Task<(TransferRoute Sent, TransferRoute Asked, Guid Product)> ExampleAAsync(decimal? min = 20, decimal? max = 30)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, min, max)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 100);
        await route.Target.ReceiveAsync(product, "B-01", 4);
        var sent = route.For(await route.OpenedAsync(new TransferProduct(product, 6)));
        await sent.PickedAsync(product, 6);
        await sent.Source.Admin.DispatchedAsync(sent.Document.Id);
        var asked = route.For(await route.OpenedAsync(new TransferProduct(product, 5)));
        await asked.PickedAsync(product, 2);
        return (sent, asked, product);
    }

    [Fact]
    public async Task Goods_on_the_way_and_asked_for_are_not_suggested_again()
    {
        var (sent, asked, product) = await ExampleAAsync();

        var row = (await sent.SuggestionAsync(product))!;
        Assert.Equal((4m, 6m, 5m, 20m, (decimal?)30m, 15m), (row.Available, row.OnTheWay, row.Requested, row.Min, row.Max, row.Suggested));

        // With a min of 10 the store has enough coming.
        await sent.Source.SavedAgainAsync(product, true, new LocationLevel(sent.Target.Branch.Id, 10, 30));
        Assert.Null(await sent.SuggestionAsync(product));
        await sent.Source.SavedAgainAsync(product, true, new LocationLevel(sent.Target.Branch.Id, 20, 30));

        // Goods taken over were counted already; those of a cancelled transfer are short again.
        await sent.Source.Admin.TakenOverAsync(sent.Document.Id);
        row = (await sent.SuggestionAsync(product))!;
        Assert.Equal((10m, 0m, 5m, 15m), (row.Available, row.OnTheWay, row.Requested, row.Suggested));
        await asked.Source.PostedAsync(asked.Return(product, 2));
        using (var cancelled = await asked.Source.Admin.CancelTransferAsync(asked.Document.Id, "Vazgeçildi"))
        {
            Assert.True(cancelled.IsSuccessStatusCode);
        }

        row = (await sent.SuggestionAsync(product))!;
        Assert.Equal((10m, 0m, 0m, 20m), (row.Available, row.OnTheWay, row.Requested, row.Suggested));
    }

    /// <summary>
    /// K8, examples F and D: what is fetched for a customer does not fill the shop, wherever it is on its way, and is off the
    /// sender's Satılabilir once; of what the customer no longer wants, the shop has as much coming. The report says the same.
    /// </summary>
    [Fact]
    public async Task Bound_goods_are_not_the_shops_except_what_nobody_wants()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 2, 5)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 20);
        (var order, route) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 3)), (product, 3));

        Assert.Equal((0m, 0m, 17m, 5m), await BothAsync());
        await route.Source.PostedAsync(route.Picking(product, 2));
        Assert.Equal((0m, 0m, 17m, 5m), await BothAsync());

        // Two are picked and the customer wants one: the other is the shop's, and what nobody picked is the depot's again.
        order = await route.ChangedAsync(order, product, 1);
        Assert.Equal((0m, 1m, 18m, 4m), await BothAsync());
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        Assert.Equal((1m, 0m, 18m, 4m), await BothAsync());

        // A cancelled order wants none of it, which covers the min.
        await route.CancelledAsync(order);
        Assert.Null(await route.SuggestionAsync(product));
        Assert.DoesNotContain((await route.Target.Admin.MinMaxAsync($"branchId={route.Target.Branch.Id}")).Items, r => r.ProductId == product);

        async Task<(decimal OnTheWay, decimal Requested, decimal Free, decimal Suggested)> BothAsync()
        {
            var suggested = Numbers(await route.SuggestionAsync(product));
            var row = (await route.Target.Admin.MinMaxAsync($"branchId={route.Target.Branch.Id}")).Items.Single(r => r.ProductId == product);
            Assert.Equal((suggested.OnTheWay, suggested.Requested, suggested.OnTheWay + suggested.Requested), (row.OnTheWay, row.Requested, row.OnHand));
            return suggested;
        }
    }

    /// <summary>
    /// R2-1: what is picked for a cancelled order goes back to a shelf there and never comes, "Araç çıktı" refuses it: the shop's
    /// shortage is asked for.
    /// </summary>
    [Fact]
    public async Task Picked_goods_of_a_cancelled_order_do_not_come()
    {
        var start = await TransferRoute.CreateAsync(factory);
        var product = (await start.Source.LeveledAsync(start.Target.Branch.Id, 2, 5)).Id;
        await start.Source.ReceiveAsync(product, "A-01", 20);
        var (order, route) = await start.FetchedAsync(await start.Target.OrderedAsync((product, 3)), (product, 3));
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.CancelledAsync(order);

        Assert.Equal((0m, 0m, 17m, 5m), Numbers(await route.SuggestionAsync(product)));
        var row = (await route.Target.Admin.MinMaxAsync($"branchId={route.Target.Branch.Id}")).Items.Single(r => r.ProductId == product);
        Assert.Equal((0m, 0m, 0m), (row.OnTheWay, row.Requested, row.OnHand));
    }

    /// <summary>
    /// What another location still prepares for an order that was delivered without it: the depot is told to cancel it, so the shop
    /// is short of it all the same. Once picked it comes, to Gelenler.
    /// </summary>
    [Fact]
    public async Task Of_a_delivered_orders_goods_only_what_was_picked_comes()
    {
        var (order, route, product, _) = await (await TransferRoute.CreateAsync(factory)).DeliveredWithAnotherAsync(picked: false, deliver: false);
        await route.Source.SavedAgainAsync(product, active: true, new LocationLevel(route.Target.Branch.Id, 2, 5));

        // The order holds all it wants and is open: the fourth still comes.
        Assert.Equal((0m, 1m, 4m), await BothAsync());
        await route.DeliveredAsync(order, product, 3);
        Assert.Equal((0m, 0m, 5m), await BothAsync());
        Assert.False((await route.OrderAsync(order)).Header.IsOpen);
        await route.Source.PostedAsync(route.Picking(product, 1));
        Assert.Equal((0m, 1m, 4m), await BothAsync());
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        Assert.Equal((1m, 0m, 4m), await BothAsync());

        async Task<(decimal OnTheWay, decimal Requested, decimal Short)> BothAsync()
        {
            var row = (await route.Target.Admin.MinMaxAsync($"branchId={route.Target.Branch.Id}")).Items.Single(r => r.ProductId == product);
            var suggested = (await route.SuggestionAsync(product))!;
            Assert.Equal((suggested.OnTheWay, suggested.Requested, suggested.OnTheWay + suggested.Requested), (row.OnTheWay, row.Requested, row.OnHand));
            return (row.OnTheWay, row.Requested, row.Max!.Value - row.OnHand);
        }
    }

    /// <summary>K8: what the order got or holds already is not wanted a second time, and its need is met first by what comes first.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task What_an_order_has_already_leaves_more_of_the_bound_goods_to_the_shop(bool delivered)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 10, 20)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 30);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        var order = await route.Target.OrderedAsync((product, 7));
        (order, var sent) = await route.FetchedAsync(order, (product, 3));
        (order, var asked) = await route.FetchedAsync(order, (product, 2));
        await sent.Source.PostedAsync(sent.Picking(product, 3));
        await sent.Source.Admin.DispatchedAsync(sent.Document.Id);
        await asked.Source.PostedAsync(asked.Picking(product, 2));
        if (delivered)
        {
            await route.Target.Admin.ActedAsync(order.Header.Id, "deliver", new DeliverOrderRequest(
                Key, [new DeliverLine(product, 2) { FromBinId = route.Target.Bin("B-01").Id }]));
        }
        else
        {
            var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
            await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, 2));
        }

        // Of 7 it has 2 and 5 come: nothing is over. Of 6, one is, and the three on the way are the customer's first.
        Assert.Equal((0m, 0m), Coming(await route.SuggestionAsync(product)));
        await route.ChangedAsync(order, product, 6);
        Assert.Equal((0m, 1m), Coming(await route.SuggestionAsync(product)));

        static (decimal, decimal) Coming(ReplenishmentItem? row) => (row!.OnTheWay, row.Requested);
    }

    /// <summary>K8: bound goods are off the sender's Satılabilir already, the requests of its other transfers are not.</summary>
    [Fact]
    public async Task Only_requests_that_hold_nothing_are_taken_off_what_is_free()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 10, 20)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 30);
        await route.FetchedAsync(await route.Target.OrderedAsync((product, 4)), (product, 4));
        await route.OpenedAsync(new TransferProduct(product, 5));

        var row = (await route.SuggestionAsync(product))!;
        Assert.Equal((5m, 30m - 4m - 5m, 15m), (row.Requested, row.Free, row.Suggested));
    }

    [Fact]
    public async Task Picked_goods_of_an_open_transfer_are_counted_once()
    {
        var (_, asked, product) = await ExampleAAsync();

        // 100 less the 6 that left and the 2 in Gidecekler; of the 5 asked for, 3 are still to be picked.
        var before = (await asked.SuggestionAsync(product))!;
        Assert.Equal((5m, 92m - 3m, 15m), (before.Requested, before.Free, before.Suggested));
        await asked.PickedAsync(product, 3);
        Assert.Equal(before, await asked.SuggestionAsync(product));
    }

    /// <summary>
    /// All that lies in Gidecekler leaves with the vehicle, so a transfer that left has nothing there: what it did not send
    /// falls, and what is added to it later comes once and is taken off the sender once.
    /// </summary>
    [Fact]
    public async Task A_transfer_that_left_brings_only_what_is_on_the_way()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 20, 30)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 50);
        var opened = await route.OpenedAsync(new TransferProduct(product, 10));
        route = route.For(opened);
        var list = await route.Source.Admin.TransferListOpenedAsync(opened.Header.Id);
        var pick = new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 4);
        await route.Source.Admin.PickedAsync(list.Header.Id, pick);
        Assert.Equal((0m, 10m, 40m, 20m), Numbers(await route.SuggestionAsync(product)));

        await route.Source.Admin.DispatchedAsync(opened.Header.Id);
        Assert.Equal((4m, 0m, 46m, 26m), Numbers(await route.SuggestionAsync(product)));
        Assert.Equal(0m, await route.AtSourceAsync(product, BinKind.Outgoing));
        using (var again = await route.Source.Admin.PickAsync(list.Header.Id, pick))
        using (var another = await route.Source.Admin.OpenTransferListAsync(opened.Header.Id))
        {
            Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.BadRequest), (again.StatusCode, another.StatusCode));
        }

        TransferSurplusInfo surplus;
        using (var reported = await route.Source.Admin.ReportSurplusAsync(opened.Header.Id, new ReportSurplusRequest(Key, product, 3)))
        {
            surplus = (await PickingTestData.ReadAsync<TransferDetail>(reported)).Surpluses[0];
        }

        Assert.Equal((4m, 0m, 46m, 26m), Numbers(await route.SuggestionAsync(product)));
        using (var added = await route.Source.Admin.AddSurplusAsync(opened.Header.Id, surplus.Id, new AddSurplusRequest(Key, route.Source.Bin("A-01").Id)))
        {
            Assert.True(added.IsSuccessStatusCode);
        }

        Assert.Equal(0m, await route.AtSourceAsync(product, BinKind.Outgoing));
        Assert.Equal((7m, 0m, 43m, 23m), Numbers(await route.SuggestionAsync(product)));
    }

    private static (decimal OnTheWay, decimal Requested, decimal Free, decimal Suggested) Numbers(ReplenishmentItem? row) =>
        (row!.OnTheWay, row.Requested, row.Free, row.Suggested);

    /// <summary>What the receiving location has promised to others is not its own to sell: orders, Ayrılanlar, and what it picked to send on.</summary>
    [Fact]
    public async Task Goods_the_store_owes_to_others_do_not_cover_its_min()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (depot, store) = (route.Source, route.Target);
        var product = (await depot.LeveledAsync(store.Branch.Id, 30, 50)).Id;
        await depot.ReceiveAsync(product, "A-01", 100);
        await store.ReceiveAsync(product, "B-01", 40);
        Assert.Null(await route.SuggestionAsync(product));

        await store.OrderedAsync((product, 5));
        var order = new DocumentRef(DocumentKind.CustomerOrder, Guid.NewGuid());
        await store.PostedAsync(new PostingRequest(
            MovementKind.Reserve,
            [new PostingLine(product, 4, From: new StockSource(BinId: store.Bin("B-01").Id), To: new StockTarget(store.Area(BinKind.Reserved).Id, Document: order))],
            Document: order));
        var back = await new TransferRoute(store, depot, route.Document).OpenedAsync(new TransferProduct(product, 6));
        var list = await store.Admin.TransferListOpenedAsync(back.Header.Id);
        await store.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, store.Bin("B-01").Id, 3));

        // 40 less 5 allocated, 4 in Ayrılanlar and 3 in Gidecekler.
        var row = (await route.SuggestionAsync(product))!;
        Assert.Equal((28m, 0m, 0m, 22m), (row.Available, row.OnTheWay, row.Requested, row.Suggested));
        var reported = Assert.Single((await store.Admin.MinMaxAsync($"branchId={store.Branch.Id}")).Items);
        Assert.Equal((28m, 28m, 2m), (reported.Available, reported.OnHand, reported.Difference));
    }

    [Fact]
    public async Task Missing_goods_count_until_the_sender_decides()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 10, null)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 50);
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 10)));
        await route.PickedAsync(product, 10);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        var condition = (await route.ReadAsync()).Goods[0].ConditionId;
        await route.Source.Admin.TakenOverAsync(route.Document.Id, new TransferGoodsLine(product, condition, 7));
        Assert.Null(await route.SuggestionAsync(product));

        using (var lost = await route.Source.Admin.LoseTransferAsync(route.Document.Id, new LoseTransferRequest(Key, [new(product, condition, 2)], "Düşmüş")))
        {
            Assert.True(lost.IsSuccessStatusCode);
        }

        Assert.Equal((1m, 2m), (await route.SuggestionAsync(product)) is { } row ? (row.OnTheWay, row.Suggested) : default);
        using (var kept = await route.Source.Admin.KeepTransferAsync(
            route.Document.Id, new KeepTransferRequest(Key, [new(product, condition, 1, route.Source.Bin("A-01").Id)], "Rafta kalmış")))
        {
            Assert.True(kept.IsSuccessStatusCode);
        }

        Assert.Equal((0m, 41m, 3m), (await route.SuggestionAsync(product)) is { } last ? (last.OnTheWay, last.Free, last.Suggested) : default);
    }

    /// <summary>Example B: 40 on the shelf (8 more are picked for TR-3), 5 in Gelenler, 12 allocated to orders.</summary>
    [Fact]
    public async Task The_suggestion_is_capped_by_what_is_free_at_the_source()
    {
        var (route, product, _) = await ExampleBAsync();

        var row = (await route.SuggestionAsync(product))!;
        Assert.Equal((2m, 21m, 21m), (row.Available, row.Free, row.Suggested));
        Assert.Equal(0, (await route.SuggestedAsync()).WithoutStock);

        // One transfer over all of it: the other store is short, and there is nothing free for it.
        await route.OpenedAsync(new TransferProduct(product, 21));
        var second = route with { Target = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "C-01") };
        await route.Source.SavedAgainAsync(product, true, new(route.Target.Branch.Id, 20, 30), new(second.Target.Branch.Id, 5, null));
        var list = await second.SuggestedAsync();
        Assert.Equal((0, 0, 1), (list.Items.Count, list.Total, list.WithoutStock));
    }

    [Fact]
    public async Task Unpicked_requests_of_other_transfers_are_taken_off()
    {
        var (route, product, third) = await ExampleBAsync();

        // Everything it asked for is picked: nothing more is taken off, however much lies in Gidecekler.
        await third.PickedAsync(product, 12);
        Assert.Equal(21m, (await route.SuggestionAsync(product))!.Free);

        // Picked goods that went back to the shelf are asked for again.
        await third.Source.PostedAsync(third.Return(product, 20));
        Assert.Equal(21m, (await route.SuggestionAsync(product))!.Free);

        // A transfer that brings goods to the source, or stands between two others, takes nothing off.
        await (route with { Source = route.Target, Target = route.Source }).OpenedAsync(new TransferProduct(product, 7));
        Assert.Equal(21m, (await route.SuggestionAsync(product))!.Free);
    }

    /// <summary>The store with 2 of the product and a max of 30, the depot of example B, and TR-3 to a third place asking for 20, 8 picked.</summary>
    private async Task<(TransferRoute Route, Guid Product, TransferRoute Third)> ExampleBAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, 20, 30)).Id;
        await route.Source.ReceiveAsync(product, "A-01", 48);
        await route.Source.ReceiveIntoIncomingAsync(product, 5);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        var other = route with { Target = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "D-01") };
        other = other.For(await other.OpenedAsync(new TransferProduct(product, 20)));
        await other.PickedAsync(product, 8);
        await route.Source.WriteOrderAsync(product, 12, 12);
        return (route, product, other);
    }

    /// <summary>Example C: the transfer asks for what was typed; nothing moves, and what is still short is suggested again.</summary>
    [Fact]
    public async Task Reading_and_opening_write_no_movement()
    {
        var (route, _, product) = await ExampleAAsync();
        var before = await StockAsync(route.Source);

        Assert.Equal(15m, (await route.SuggestionAsync(product))!.Suggested);
        var opened = await route.OpenedAsync(new TransferProduct(product, 3));
        Assert.Equal(3m, Assert.Single(opened.Lines).Quantity);
        Assert.Equal((8m, 12m), (await route.SuggestionAsync(product)) is { } row ? (row.Requested, row.Suggested) : default);

        // 10 in place of the 3 would have been enough.
        await route.OpenedAsync(new TransferProduct(product, 7));
        Assert.Null(await route.SuggestionAsync(product));
        Assert.Equal(before, await StockAsync(route.Source));
    }

    private static Task<(int Movements, int Balances, decimal Quantity, int Allocations)> StockAsync(StockWorld world) => world.InventoryAsync(async db => (
        await db.StockMovements.CountAsync(Ct), await db.StockQuants.CountAsync(q => q.Quantity > 0, Ct), await db.StockQuants.SumAsync(q => q.Quantity, Ct),
        await db.ProductAllocations.CountAsync(Ct)));

    [Fact]
    public async Task Fills_to_max_or_to_min()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var toMax = await StockedAsync(route, 10, 30, atTarget: 4);
        var toMin = await StockedAsync(route, 10, null, atTarget: 4);

        Assert.Equal(26m, (await route.SuggestionAsync(toMax))!.Suggested);
        var row = (await route.SuggestionAsync(toMin))!;
        Assert.Equal((6m, null), (row.Suggested, row.Max));
    }

    [Fact]
    public async Task Whole_units_are_rounded_up()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var pieces = await StockedAsync(route, 2.25m, 4.5m, atTarget: 1);
        var metres = await StockedAsync(route, 2, 4.5005m, atTarget: 1.25m, fractional: true);
        var scarce = await StockedAsync(route, 2, 4.5m, atTarget: 1.25m, fractional: true, atSource: 1.125m);

        Assert.Equal((false, 4m), (await route.SuggestionAsync(pieces)) is { } whole ? (whole.AllowsFraction, whole.Suggested) : default);
        Assert.Equal((true, 3.251m), (await route.SuggestionAsync(metres)) is { } cut ? (cut.AllowsFraction, cut.Suggested) : default);
        Assert.Equal(1.125m, (await route.SuggestionAsync(scarce))!.Suggested);
    }

    [Fact]
    public async Task Only_below_min_is_suggested()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var short1 = await StockedAsync(route, 10, 30, atTarget: 9);
        var equal = await StockedAsync(route, 10, 30, atTarget: 10);
        var above = await StockedAsync(route, 10, 30, atTarget: 11);
        var none = await StockedAsync(route, 1, null, atTarget: 0);

        var list = await route.SuggestedAsync();
        Assert.Equal(new[] { short1, none }.Order(), list.Items.Select(i => i.ProductId).Order());
        Assert.DoesNotContain(list.Items, i => i.ProductId == equal || i.ProductId == above);
        Assert.Equal((2, 0), (list.Total, list.WithoutStock));
    }

    [Fact]
    public async Task Passive_serial_and_minless_cards_are_left_out()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var passive = await StockedAsync(route, 10, 30, atTarget: 1);
        await route.Source.SavedAgainAsync(passive, false, new LocationLevel(route.Target.Branch.Id, 10, 30));
        await StockedAsync(route, null, 30, atTarget: 1);
        await route.Source.ReceiveAsync((await route.Source.LeveledAsync(route.Source.Branch.Id, 10, 30)).Id, "A-01", 5); // the sender's own min
        await route.Source.LeveledAsync(route.Target.Branch.Id, 10, 30, tracking: TrackingType.Serial);

        // Nor do they count as short of stock.
        var list = await route.SuggestedAsync();
        Assert.Equal((0, 0, 0), (list.Items.Count, list.Total, list.WithoutStock));
    }

    [Fact]
    public async Task A_code_narrows_the_suggestions_and_the_row_names_the_card()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var designation = "NJ 23" + Guid.NewGuid().ToString("N")[..6];
        var card = await route.Source.LeveledAsync(route.Target.Branch.Id, 5, null, designation: designation);
        await route.Source.ReceiveAsync(card.Id, "A-01", 9);
        await StockedAsync(route, 10, 30, atTarget: 1);

        var row = Assert.Single((await route.SuggestedAsync(designation.Replace(" ", "-").ToLowerInvariant())).Items);
        Assert.Equal(
            (card.Id, card.InternalCode, designation, route.Source.Brand.Name, route.Source.Piece.Name),
            (row.ProductId, row.InternalCode, row.Designation, row.BrandName, row.BaseUnitName));
        Assert.Equal(2, (await route.SuggestedAsync()).Items.Count);
    }

    [Fact]
    public async Task At_most_one_transfer_of_rows_comes_back()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var card = await route.Source.LeveledAsync(route.Target.Branch.Id, 10, null);
        var prefix = "Z" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var copies = await route.Source.CopiedAsync(card.Id, TransferLimits.MaxLines + 1, prefix);
        await route.Source.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [.. copies.Select(id => new PostingLine(id, 10, To: new StockTarget(route.Source.Bin("A-01").Id), Batch: route.Source.Bought()))]));

        var list = await route.SuggestedAsync();

        // The card itself has no stock at the sender.
        Assert.Equal((TransferLimits.MaxLines + 1, 1), (list.Total, list.WithoutStock));
        Assert.Equal(copies.Take(TransferLimits.MaxLines), list.Items.Select(i => i.ProductId));
    }

    /// <summary>A card with these levels at the receiver, what the receiver has of it, and plenty (or this much) at the sender.</summary>
    private static async Task<Guid> StockedAsync(
        TransferRoute route, decimal? min, decimal? max, decimal atTarget, bool fractional = false, decimal atSource = 100)
    {
        var product = (await route.Source.LeveledAsync(route.Target.Branch.Id, min, max, fractional)).Id;
        await route.Source.ReceiveAsync(product, "A-01", atSource);
        if (atTarget > 0)
        {
            await route.Target.ReceiveAsync(product, "B-01", atTarget);
        }

        return product;
    }
}
