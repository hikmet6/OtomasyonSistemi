using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the reads behind the screens say of goods fetched for an order (T2-08, K9, K10): how far each request is, which orders
/// have one, and that the depot finds the urgent work first, by the order's number and without the customer's name.
/// </summary>
public sealed class OrderFetchListTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] DepotKeys =
        [TransferPermissions.View, PickListPermissions.View, InventoryPermissions.ReservationsView, InventoryPermissions.StockView];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<HttpClient> UserAsync(TransferRoute route, string[] permissions, params Guid[] sees) => (await InventoryTestData.UserAsync(
        factory, route.Source.Admin, "liste." + Guid.NewGuid().ToString("N")[..8], permissions,
        [.. sees.Select(b => new UserBranchAccessEntry(b, BranchAccessLevel.View))])).Client;

    [Fact]
    public async Task The_order_says_how_far_its_request_is()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 5, quantity: 3);
        async Task<(TransferStatus, bool, bool, decimal, decimal)> StandsAsync()
        {
            var fetch = Assert.Single((await route.OrderAsync(order)).Fetches);
            return (fetch.Status, fetch.AnyPicked, fetch.AllPicked, fetch.Lines.Single().Coming, fetch.Lines.Single().Arrived);
        }

        Assert.Equal((TransferStatus.Preparing, false, false, 3m, 0m), await StandsAsync());
        await route.Source.PostedAsync(route.Picking(product, 1));
        Assert.Equal((TransferStatus.Preparing, true, false, 3m, 0m), await StandsAsync());
        await route.Source.PostedAsync(route.Picking(product, 2));
        Assert.Equal((TransferStatus.Preparing, true, true, 3m, 0m), await StandsAsync());
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        Assert.Equal((TransferStatus.OnTheWay, false, false, 3m, 0m), await StandsAsync());
        await route.Source.Admin.TakenOverAsync(route.Document.Id, new TransferGoodsLine(product, (await route.ReadAsync()).Goods[0].ConditionId, 2));
        Assert.Equal((TransferStatus.OnTheWay, false, false, 1m, 2m), await StandsAsync());
        await route.AssertAllocationsAsync(product);
    }

    [Fact]
    public async Task The_list_marks_an_order_while_its_goods_are_to_come()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var order = await route.Target.OrderedAsync((product, 2));
        async Task<bool> MarkedAsync() =>
            Assert.Single((await route.Target.Admin.GetFromJsonAsync<OrderList>($"/api/orders?state=all&branchId={route.Target.Branch.Id}", Ct))!.Items).IsFetching;

        Assert.False(await MarkedAsync());
        (order, var bound) = await route.FetchedAsync(order, (product, 2));
        Assert.True(await MarkedAsync());
        await bound.WithdrawnAsync(order.Header.Id, bound.Document.Id);
        Assert.False(await MarkedAsync());

        (_, bound) = await route.FetchedAsync(await route.OrderAsync(order), (product, 2));
        await bound.Source.PostedAsync(bound.Picking(product, 2));
        await bound.Source.Admin.DispatchedAsync(bound.Document.Id);
        Assert.True(await MarkedAsync());
        await bound.Source.Admin.TakenOverAsync(bound.Document.Id, new TransferGoodsLine(product, (await bound.ReadAsync()).Goods[0].ConditionId, 2));
        Assert.False(await MarkedAsync());
        await bound.AssertAllocationsAsync(product);
    }

    /// <summary>K10: an order's urgency goes to the depot's lists; what is done by now does not stand in their way.</summary>
    [Fact]
    public async Task Urgent_lists_stand_first_while_they_are_open()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (source, product) = (route.Source, (await route.Source.BearingAsync()).Id);
        await source.ReceiveAsync(product, "A-01", 50);
        var done = await source.Admin.PickListOpenedAsync((await (route with { Target = source }).UrgentAsync(product, 1)).Header.Id);
        using (await source.Admin.ClosePickListAsync(done.Header.Id, "Vazgeçildi"))
        {
        }

        var own = await source.Admin.PickListOpenedAsync((await (route with { Target = source }).UrgentAsync(product, 1)).Header.Id);
        var (_, bound) = await route.FetchedAsync(await route.UrgentAsync(product, 3), (product, 3));
        var fetched = await source.Admin.TransferListOpenedAsync(bound.Document.Id);
        var calm = await source.Admin.PickListOpenedAsync((await source.OrderedAsync((product, 1))).Header.Id);
        var (_, slow) = await route.FetchedAsync(await route.Target.OrderedAsync((product, 2)), (product, 2));
        var last = await source.Admin.TransferListOpenedAsync(slow.Document.Id);
        string[] first = [fetched.Header.Code, own.Header.Code, last.Header.Code, calm.Header.Code];

        var query = $"branchId={source.Branch.Id}";
        Assert.Equal(first, (await source.Admin.PickListsAsync(query)).Items.Select(l => l.Code));
        Assert.Equal(first[1], Assert.Single((await source.Admin.PickListsAsync(query + "&skip=1&take=1")).Items).Code);
        var rows = (await source.Admin.GetFromJsonAsync<PickListLinePage>("/api/picking/lines?" + query, Ct))!.Items;
        Assert.Equal(first, rows.Select(l => l.Code));
        Assert.Equal([OrderPriority.Urgent, OrderPriority.Urgent, OrderPriority.Normal, OrderPriority.Normal], rows.Select(l => l.Priority));
        Assert.Equal([.. first, done.Header.Code], (await source.Admin.PickListsAsync(query + "&state=all")).Items.Select(l => l.Code));
    }

    /// <summary>K10: the same of the transfers themselves, in their list and in Gidecekler; below them each list keeps its order.</summary>
    [Fact]
    public async Task Urgent_transfers_stand_first_while_they_are_open()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (source, product) = (route.Source, (await route.Source.BearingAsync()).Id);
        await source.ReceiveAsync(product, "A-01", 50);
        List<TransferDetail> urgent = [];
        async Task<TransferRoute> UrgentAsync()
        {
            var (_, bound) = await route.FetchedAsync(await route.UrgentAsync(product, 1), (product, 1));
            urgent.Add(await bound.ReadAsync());
            return bound;
        }

        async Task<string> PickedAsync(TransferRoute bound)
        {
            await source.PostedAsync(bound.Picking(product, 1));
            return (await bound.ReadAsync()).Header.Code;
        }

        var oldest = await PickedAsync(route.For(await route.OpenedAsync(new TransferProduct(product, 1))));
        var first = await PickedAsync(await UrgentAsync());
        var slow = await PickedAsync((await route.FetchedAsync(await route.Target.OrderedAsync((product, 1)), (product, 1))).Route);
        var second = await PickedAsync(await UrgentAsync());
        var over = await UrgentAsync();
        var ended = (await over.ReadAsync()).Header.Code;
        await over.WithdrawnAsync((await over.ReadAsync()).Header.Order!.Id, over.Document.Id);
        var newest = await PickedAsync(route.For(await route.OpenedAsync(new TransferProduct(product, 1))));

        var query = $"branchId={source.Branch.Id}";
        async Task<IEnumerable<string>> ListAsync(string more = "") => (await source.Admin.TransfersAsync(query + more)).Items.Select(t => t.Code);
        async Task<IEnumerable<string>> OutgoingAsync(string more = "") =>
            (await source.Admin.GetFromJsonAsync<OutgoingTransferPage>($"/api/transfers/outgoing?{query}{more}", Ct))!.Items.Select(t => t.Code);

        Assert.Equal([second, first, newest, slow, oldest], await ListAsync());
        Assert.Equal([first, newest], await ListAsync("&skip=1&take=2"));
        Assert.Equal([second, first, newest, ended, slow, oldest], await ListAsync("&state=all"));
        Assert.Equal([first, second, oldest, slow, newest], await OutgoingAsync());
        Assert.Equal([second, oldest], await OutgoingAsync("&skip=1&take=2"));

        // Nobody waits for the goods of a cancelled order; picked, they keep its transfer open.
        await route.Target.CancelledAsync(urgent[0].Header.Order!.Id);
        Assert.Equal([second, newest, slow, first, oldest], await ListAsync());
        Assert.Equal([second, oldest, first, slow, newest], await OutgoingAsync());
    }

    /// <summary>B-3: who takes goods over is told that nothing goes to an order that is over: cancelled, or delivered from elsewhere.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_transfer_says_that_its_order_is_over(bool cancelled)
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).OnTheWayAsync(5, 2);
        async Task<(bool, bool)> StandsAsync() => (await route.ReadAsync()).Header.Order is { } named ? (named.IsCancelled, named.IsClosed) : default;
        Assert.Equal((false, false), await StandsAsync());
        if (cancelled)
        {
            await route.CancelledAsync(order);
        }
        else
        {
            // Closed the way a delivery closes it.
            await route.Target.InventoryAsync(db => db.CustomerOrders.Where(o => o.Id == order.Header.Id)
                .ExecuteUpdateAsync(set => set.SetProperty(o => o.ClosedAt, DateTimeOffset.UtcNow), Ct));
        }

        Assert.Equal((cancelled, true), await StandsAsync());
    }

    [Fact]
    public async Task The_depot_sees_the_orders_number_and_not_whose_it_is()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 5);
        var order = await route.UrgentAsync(product, 3);
        (_, route) = await route.FetchedAsync(order, (product, 3));
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        await route.Source.PostedAsync(route.Picking(product, 1));
        var named = new TransferOrder(order.Header.Id, order.Header.Code, OrderPriority.Urgent, IsCancelled: false) { AnyPicked = true };

        // Who works at the depot only, and who sees the shop too: the code is a link for the second one.
        foreach (var (client, opens) in new[]
        {
            (await UserAsync(route, DepotKeys, route.Source.Branch.Id), false),
            (await UserAsync(route, DepotKeys, route.Source.Branch.Id, route.Target.Branch.Id), true),
        })
        {
            var expected = named with { CanOpen = opens };
            var search = order.Header.Code.ToLowerInvariant();
            Assert.Equal(expected, Assert.Single((await client.PickListsAsync("q=" + search)).Items).Order);
            Assert.Equal(expected, Assert.Single((await client.GetFromJsonAsync<PickListLinePage>("/api/picking/lines?q=" + search, Ct))!.Items).Order);
            Assert.Equal(expected, (await client.PickListAsync(list.Header.Id)).Header.Order);
            Assert.Equal(expected, (await client.TransferAsync(route.Document.Id)).Header.Order);
            Assert.Equal(expected, Assert.Single((await client.GetFromJsonAsync<TransferPage>("/api/transfers", Ct))!.Items).Order);
            Assert.Equal(expected, Assert.Single((await client.GetFromJsonAsync<OutgoingTransferPage>("/api/transfers/outgoing", Ct))!.Items).Order);
            foreach (var path in new[] { "/api/picking", "/api/picking/lines", $"/api/picking/{list.Header.Id}", "/api/transfers", $"/api/transfers/{route.Document.Id}", "/api/transfers/outgoing" })
            {
                var said = await client.GetStringAsync(path, Ct);
                Assert.Contains(order.Header.Code, said, StringComparison.Ordinal);
                Assert.DoesNotContain(order.Header.PartyName, said, StringComparison.Ordinal);
                Assert.DoesNotContain(order.Header.PartyCode, said, StringComparison.Ordinal);
            }
        }
    }

    /// <summary>What is set aside at the sender is its stock (K15), and is all a bound transfer's list can plan.</summary>
    [Fact]
    public async Task Only_the_sender_sees_what_is_left_to_pick()
    {
        var (_, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 5, quantity: 3);
        await route.Source.PostedAsync(route.Picking(product, 1));
        async Task<decimal?> LeftAsync(StockWorld at) =>
            (await (await UserAsync(route, DepotKeys, at.Branch.Id)).TransferAsync(route.Document.Id)).Lines.Single().Allocated;

        Assert.Equal(2m, await LeftAsync(route.Source));
        Assert.Null(await LeftAsync(route.Target));
    }
}
