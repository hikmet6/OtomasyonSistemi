using System.Net;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Picking;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Inventory.Transfers;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Depodan getir" and "İsteği geri çek" on an order (T2-08; K2, K4, K6, K9): goods asked for from another location are set
/// aside there for the order, no longer wait, and do not come from the order's own shelves too.
/// </summary>
public sealed class OrderFetchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Goods_asked_for_are_set_aside_at_the_sender_and_no_longer_wait()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 3);

        Assert.Equal((3m, 0m), order.Fetching());
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        var transfer = await route.Source.InventoryAsync(db => db.Transfers.AsNoTracking().SingleAsync(t => t.Id == route.Document.Id, Ct));
        Assert.Equal(
            (order.Header.Id, route.Source.Branch.Id, route.Target.Branch.Id, TransferStatus.Preparing),
            (transfer.OrderId, transfer.SourceBranchId, transfer.TargetBranchId, transfer.Status));
        var line = await route.Source.InventoryAsync(db => db.TransferLines.AsNoTracking().SingleAsync(l => l.TransferId == transfer.Id, Ct));
        Assert.Equal((product, 3m, 3m), (line.ProductId, line.Quantity, line.AllocatedQuantity));
        var fetch = Assert.Single(order.Fetches);
        Assert.Equal((transfer.Id, transfer.Code, route.Source.Branch.Code, TransferStatus.Preparing), (fetch.TransferId, fetch.Code, fetch.SourceBranchCode, fetch.Status));
        Assert.Equal([new OrderFetchLine(product, 3, 3)], fetch.Lines);
        Assert.Equal((OrderEventKind.Requested, (Guid?)product, (decimal?)3m, transfer.Code), order.History.Select(h => (h.Kind, h.ProductId, h.Quantity, h.Note)).First());
        Assert.True(order.Header.IsOpen);
        Assert.Equal(0, order.Header.WaitingCount);
    }

    /// <summary>Example A: one line from the shop's shelf and two other locations; giving one up lets its part wait again.</summary>
    [Fact]
    public async Task A_line_may_come_from_the_shelf_and_two_locations()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var other = route with { Source = await StockWorld.CreateAsync(factory, route.Source.Admin, true, "A-01") };
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await other.Source.ReceiveAsync(product, "A-01", 2);
        await route.Target.ReceiveAsync(product, "B-01", 2);
        var order = await route.Target.OrderedAsync((product, 8));

        (order, route) = await route.FetchedAsync(order, (product, 4));
        (order, other) = await other.FetchedAsync(order, (product, 2));

        Assert.Equal((8m, 0m, 0m, 2m, 0m, 0m), order.State());
        Assert.Equal((6m, 0m), order.Fetching());
        Assert.Equal((6m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal((0m, 0m), await other.AssertAllocationsAsync(product));

        order = (await other.WithdrawnAsync(order.Header.Id, other.Document.Id)).Order;

        Assert.Equal((4m, 2m), order.Fetching());
        Assert.Equal((2m, 0m), await other.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task What_is_on_the_way_does_not_wait_nor_come_from_the_shelf()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 3);
        await route.Target.ReceiveAsync(product, "B-01", 5);

        // Neither "Tahsis et" nor "Mal geldi" nor a picking or a delivery from the shop's shelf gives the same goods twice.
        order = await route.OrderAsync(order);
        Assert.Equal((0, 0), (order.Header.WaitingCount, order.Header.ArrivedCount));
        using (var allocated = await route.Target.Admin.OrderActionAsync(
            order.Header.Id, "allocate", new AllocateOrderRequest(StockOperationTestData.NewKey(), order.Header.Version)))
        {
            Assert.Equal(HttpStatusCode.BadRequest, allocated.StatusCode);
        }

        using (var delivered = await route.Target.Admin.OrderActionAsync(order.Header.Id, "deliver", new DeliverOrderRequest(
            StockOperationTestData.NewKey(), Lines: [new DeliverLine(product, 1) { FromBinId = route.Target.Bin("B-01").Id }])))
        {
            Assert.Equal(HttpStatusCode.Conflict, delivered.StatusCode);
            Assert.Contains(OrderRules.OverOrderMessage, await delivered.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        Assert.Equal(0m, (await route.Target.InventoryAsync(db => PickSources.ReadAsync(db, [new DocumentRef(order.Header.DocumentKind, order.Header.Id)], Ct))).Values.Single().Takeable[product]);

        // What it wants on top of that comes from the shelf as ever.
        order = (await route.Target.Admin.ActedAsync(order.Header.Id, "quantities", new ChangeOrderQuantitiesRequest(
            StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(product, 5)]))).Order;
        Assert.Equal((5m, 0m, 0m, 2m, 0m, 3m), order.State());
        var list = await route.Target.Admin.PickListOpenedAsync(order.Header.Id);
        Assert.Equal(2, Assert.Single(list.Lines).Planned);
        await route.Target.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Target.Bin("B-01").Id, 2));
        Assert.Equal((5m, 0m, 2m, 0m, 0m, 3m), (await route.OrderAsync(order)).State());
        Assert.Equal((7m, 3m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task No_more_is_asked_for_than_waits_and_the_sender_has_free()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var (product, other) = ((await route.Source.BearingAsync()).Id, (await route.Source.BearingAsync()).Id);
        await route.Source.ReceiveAsync(product, "A-01", 5);
        await route.Source.OrderedAsync((product, 3));
        var order = await route.Target.OrderedAsync((product, 4));

        async Task<(HttpStatusCode, string Field, decimal? Available)> RefusedAsync(params (Guid, decimal)[] lines)
        {
            using var response = await route.Target.Admin.OrderActionAsync(order.Header.Id, "fetches", route.Fetch(order, lines));
            var problem = await StockOperationTestData.ProblemAsync(response);
            var available = problem.TryGetProperty("available", out var there) ? there.GetDecimal() : (decimal?)null;
            return (response.StatusCode, problem.GetProperty("errors").EnumerateObject().First().Name, available);
        }

        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].quantity", 4m), await RefusedAsync((product, 5)));

        // Three of the five are another order's at the depot; all or nothing (K2).
        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].quantity", 2m), await RefusedAsync((product, 3)));
        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].quantity", null), await RefusedAsync((product, 0)));
        Assert.Equal((HttpStatusCode.BadRequest, "lines[0].productId", null), await RefusedAsync((other, 1)));
        Assert.Equal((HttpStatusCode.BadRequest, "lines", null), await RefusedAsync());
        Assert.Equal((2m, 0m), await route.AssertAllocationsAsync(product));
        Assert.Equal(0, await route.Source.InventoryAsync(db => db.Transfers.CountAsync(t => t.SourceBranchId == route.Source.Branch.Id, Ct)));

        (order, route) = await route.FetchedAsync(order, (product, 2));
        Assert.Equal((2m, 2m), order.Fetching());
        Assert.Equal((0m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task The_same_form_again_finds_the_same_transfer()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        var order = await route.Target.OrderedAsync((product, 6));
        var form = route.Fetch(order, (product, 3));

        var answers = await Task.WhenAll(Enumerable.Range(0, 3).Select(_ => route.Target.Admin.ActedAsync(order.Header.Id, "fetches", form)));
        var again = await route.Target.Admin.ActedAsync(order.Header.Id, "fetches", form);

        Assert.True(again.Replayed);
        Assert.Single(answers.Append(again).Select(a => a.TransferId).Distinct());
        Assert.Single(again.Order.Fetches);
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
        using var another = await route.Target.Admin.OrderActionAsync(order.Header.Id, "fetches", form with { Lines = [new OrderQuantity(product, 2)] });
        Assert.Equal(HttpStatusCode.Conflict, another.StatusCode);
        using var stale = await route.Target.Admin.OrderActionAsync(order.Header.Id, "fetches", route.Fetch(order, (product, 1)));
        Assert.Equal((HttpStatusCode.Conflict, "version"), (stale.StatusCode, (await StockOperationTestData.ProblemAsync(stale)).GetProperty("field").GetString()));
    }

    [Fact]
    public async Task Needs_view_at_the_source_and_operate_at_the_shop()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        var order = await route.Target.OrderedAsync((product, 3));

        async Task<HttpClient> UserAsync(string permission, params UserBranchAccessEntry[] places) => (await InventoryTestData.UserAsync(
            factory, route.Source.Admin, "getir." + Guid.NewGuid().ToString("N")[..8], [InventoryPermissions.ReservationsView, permission], places)).Client;
        var shop = new UserBranchAccessEntry(route.Target.Branch.Id, BranchAccessLevel.Operate);
        var depotSeen = new UserBranchAccessEntry(route.Source.Branch.Id, BranchAccessLevel.View);
        var form = route.Fetch(order, (product, 3));
        async Task<HttpStatusCode> TriedAsync(HttpClient client)
        {
            using var response = await client.OrderActionAsync(order.Header.Id, "fetches", form);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(await UserAsync(InventoryPermissions.ReservationsCreate, shop)));
        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(await UserAsync(InventoryPermissions.ReservationsCreate, shop with { Level = BranchAccessLevel.View }, depotSeen)));
        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(await UserAsync(InventoryPermissions.ReservationsDeliver, shop, depotSeen)));

        // Neither the transfer permission nor İşlem at the depot is asked for.
        var clerk = await UserAsync(InventoryPermissions.ReservationsCreate, shop, depotSeen);
        var fetched = await clerk.ActedAsync(order.Header.Id, "fetches", form);
        using var withdrawn = await clerk.WithdrawFetchAsync(order.Header.Id, fetched.TransferId!.Value, new(StockOperationTestData.NewKey(), fetched.Order.Header.Version));
        Assert.Equal(HttpStatusCode.OK, withdrawn.StatusCode);
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Only_an_open_order_asks_and_only_another_location()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", 10);
        await route.Target.ReceiveAsync(product, "B-01", 1);
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await route.Target.Admin.ReservedAsync(StockOperationTestData.Reservation(route.Target, customer.Id, new OperationLine(product, 1)))).Order;
        var order = await route.Target.OrderedAsync((product, 3));

        async Task<string> RefusedAsync(OrderDetail document, Guid source)
        {
            using var response = await route.Target.Admin.OrderActionAsync(document.Header.Id, "fetches", route.Fetch(document, (product, 1)) with { SourceBranchId = source });
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            return (await StockOperationTestData.FieldErrorAsync(response)).Field;
        }

        Assert.Equal("reservation", await RefusedAsync(reservation, route.Source.Branch.Id));
        Assert.Equal("sourceBranchId", await RefusedAsync(order, route.Target.Branch.Id));
        Assert.Equal("sourceBranchId", await RefusedAsync(order, Guid.Empty));
        Assert.Equal("sourceBranchId", await RefusedAsync(order, Guid.NewGuid()));
        order = (await route.Target.Admin.ActedAsync(order.Header.Id, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), order.Header.Version))).Order;
        Assert.Equal("reservation", await RefusedAsync(order, route.Source.Branch.Id));
    }

    [Fact]
    public async Task A_request_given_back_frees_the_goods_and_closes_the_transfer_and_its_list()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 3);
        var list = await route.Source.Admin.TransferListOpenedAsync(route.Document.Id);
        var form = new WithdrawFetchRequest(StockOperationTestData.NewKey(), order.Header.Version);

        using var response = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, form);
        var withdrawn = await StockOperationTestData.ReservationResultAsync(response);

        Assert.Equal((0m, 3m), withdrawn.Order.Fetching());
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
        var transfer = await route.ReadAsync();
        Assert.Equal((TransferStatus.Cancelled, CustomerOrderService.WithdrawnReason), (transfer.Header.Status, transfer.CancelReason));
        // Closed in the same transaction, not when somebody reads the list next.
        Assert.Equal(transfer.CancelledAt, await route.Source.InventoryAsync(db => db.PickLists.Where(l => l.Id == list.Header.Id).Select(l => l.ClosedAt).SingleAsync(Ct)));
        var last = withdrawn.Order.History[0];
        Assert.Equal((OrderEventKind.RequestReleased, (decimal?)3m, $"{transfer.Header.Code} · Geri çekildi"), (last.Kind, last.Quantity, last.Note));

        // Sent again it is answered as written; a second giving back finds nothing to give.
        using var again = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, form);
        Assert.True((await StockOperationTestData.ReservationResultAsync(again)).Replayed);
        using var second = await route.Target.Admin.WithdrawFetchAsync(order.Header.Id, route.Document.Id, new(StockOperationTestData.NewKey(), withdrawn.Order.Header.Version));
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
    }

    [Fact]
    public async Task Only_the_orders_own_transfer_is_given_back()
    {
        var (order, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 3);
        var unbound = await route.OpenedAsync(new TransferProduct(product, 1));
        var stranger = await route.Target.OrderedAsync((product, 1));

        async Task<HttpStatusCode> TriedAsync(OrderDetail document, Guid transferId)
        {
            using var response = await route.Target.Admin.WithdrawFetchAsync(document.Header.Id, transferId, new(StockOperationTestData.NewKey(), document.Header.Version));
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.NotFound, await TriedAsync(order, unbound.Header.Id));
        Assert.Equal(HttpStatusCode.NotFound, await TriedAsync(stranger, route.Document.Id));
        Assert.Equal(HttpStatusCode.NotFound, await TriedAsync(order, Guid.NewGuid()));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Until step 5 gives the depot its own way (K7), a bound transfer ends from the order's side only: nothing it holds is left behind.</summary>
    [Fact]
    public async Task The_depot_does_not_cancel_a_bound_transfer_and_leave_its_allocation_behind()
    {
        var (_, route, product) = await (await TransferRoute.CreateAsync(factory)).BoundAsync(stock: 10, quantity: 3);

        using var cancelled = await route.Source.Admin.CancelTransferAsync(route.Document.Id, "Depoda yok");

        Assert.Equal(HttpStatusCode.Conflict, cancelled.StatusCode);
        Assert.Contains(TransferService.BoundMessage, await cancelled.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));
    }
}
