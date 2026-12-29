using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// "Depodan getir" at the counter (T2-08, K9, K10): an order, the transfer that fetches all of it and what that has allocated at
/// the depot are written together or not at all; the depot's pick list is opened after them.
/// </summary>
public sealed class CounterFetchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly string[] SellerKeys = [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.StockView];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private async Task<(TransferRoute Route, Guid Product, CreateOrderRequest Form)> StartAsync(decimal stock = 10, decimal quantity = 3)
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(product, "A-01", stock);
        return (route, product, await FormAsync(route, (product, quantity)));
    }

    private static async Task<CreateOrderRequest> FormAsync(TransferRoute route, params (Guid ProductId, decimal Quantity)[] lines)
    {
        var customer = await route.Target.Admin.CreatePartyAsync(isSupplier: false);
        return OrderTestData.Order(route.Target, customer.Id, [.. lines.Select(l => new OperationLine(l.ProductId, l.Quantity))]) with
        {
            SourceBranchId = route.Source.Branch.Id, Priority = OrderPriority.Urgent,
        };
    }

    /// <summary>Works at the shop and only looks at the depot, as somebody at the counter does.</summary>
    private async Task<HttpClient> SellerAsync(
        TransferRoute route, BranchAccessLevel shop = BranchAccessLevel.Operate, BranchAccessLevel? depot = BranchAccessLevel.View, params string[] more) =>
        (await InventoryTestData.UserAsync(
            factory, route.Source.Admin, "tezgah." + Guid.NewGuid().ToString("N")[..8], [.. SellerKeys, .. more],
            [new UserBranchAccessEntry(route.Target.Branch.Id, shop), .. depot is { } level ? [new UserBranchAccessEntry(route.Source.Branch.Id, level)] : Array.Empty<UserBranchAccessEntry>()])).Client;

    /// <summary>How many orders, transfers and pick lists there are of the product.</summary>
    private static Task<(int Orders, int Transfers, int Lists)> CountAsync(TransferRoute route, Guid product) => route.Source.InventoryAsync(async db => (
        await db.OrderLines.CountAsync(l => l.ProductId == product, Ct),
        await db.TransferLines.CountAsync(l => l.ProductId == product, Ct),
        await db.PickListLines.Where(l => l.ProductId == product).Select(l => l.ListId).Distinct().CountAsync(Ct)));

    [Fact]
    public async Task Opens_an_urgent_order_a_transfer_and_a_list()
    {
        var (route, product, form) = await StartAsync();
        await route.Target.ReceiveAsync(product, "B-01", 2);
        using var seller = await SellerAsync(route);

        var opened = await seller.ReservedAsync(form);

        var order = opened.Order;
        Assert.Equal((CustomerOrderType.Order, OrderPriority.Urgent, true), (order.Header.Type, order.Header.Priority, order.Header.IsOpen));
        Assert.Null(opened.Operation);
        // All of it is asked for; the shop's own two stay for sale.
        Assert.Equal((3m, 0m, 0m, 0m, 0m, 2m), order.State());
        Assert.Equal((3m, 0m), order.Fetching());
        var fetch = Assert.Single(order.Fetches);
        Assert.Equal((opened.TransferId!.Value, TransferStatus.Preparing, false), (fetch.TransferId, fetch.Status, fetch.AnyPicked));
        Assert.Equal(
            [OrderEventKind.Created, OrderEventKind.Requested],
            order.History.OrderBy(h => h.At).Select(h => h.Kind).Where(k => k is not OrderEventKind.LinesAdded));
        Assert.Equal((7m, 2m), await route.AssertAllocationsAsync(product));

        var list = await route.Source.Admin.PickListAsync((await route.Source.Admin.TransferAsync(fetch.TransferId)).OpenPickList!.Id);
        Assert.Equal((true, OrderPriority.Urgent, order.Header.Code), (list.Header.IsOpen, list.Header.Priority, list.Header.Order!.Code));
        Assert.StartsWith("tezgah", (await CreatorAsync(route, list.Header.Id)), StringComparison.Ordinal);
        Assert.Equal((3m, 0m), (Assert.Single(list.Lines).Planned, list.Lines[0].Picked));

        // The seller got the list opened, and no right at the depot with it.
        using var again = await seller.OpenTransferListAsync(fetch.TransferId);
        using var pick = await seller.PostAsJsonAsync($"/api/picking/{list.Header.Id}/pick", new PickRequest(Key, [new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 1)]), Ct);
        Assert.Equal((HttpStatusCode.Forbidden, HttpStatusCode.Forbidden), (again.StatusCode, pick.StatusCode));

        // Picked, sent and taken over, it is the order's as any other fetched goods.
        await route.Source.Admin.PickedAsync(list.Header.Id, new PickLineRequest(list.Lines[0].Id, route.Source.Bin("A-01").Id, 3));
        await route.Source.Admin.DispatchedAsync(fetch.TransferId);
        Assert.Equal([new OrderQuantity(product, 3)], (await route.Target.Admin.TakenOverAsync(fetch.TransferId)).ForOrder);
        Assert.Equal((7m, 2m), await route.AssertAllocationsAsync(product));
    }

    private Task<string> CreatorAsync(TransferRoute route, Guid listId) => route.Source.InventoryAsync(async db =>
    {
        var by = await db.PickLists.Where(l => l.Id == listId).Select(l => l.CreatedBy!.Value).SingleAsync(Ct);
        await using var scope = factory.Services.CreateAsyncScope();
        return (await scope.ServiceProvider.GetRequiredService<IUserDirectory>().FindManyAsync([by], Ct))[by].UserName;
    });

    /// <summary>The same form again, after a lost answer or twice at once, writes nothing more; another form under its key is refused.</summary>
    [Fact]
    public async Task The_same_form_again_is_the_same_order()
    {
        var (route, product, form) = await StartAsync();
        using var seller = await SellerAsync(route);

        var answers = await StartLine.RunAsync(4, async _ =>
        {
            using var response = await seller.ReserveAsync(form);
            return response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Created ? await StockOperationTestData.ReservationResultAsync(response) : null;
        });
        var last = await seller.ReservedAsync(form);

        Assert.True(last.Replayed);
        Assert.All(answers.OfType<OrderOperationResult>(), a => Assert.Equal((last.Order.Header.Id, last.TransferId), (a.Order.Header.Id, a.TransferId)));
        Assert.Equal((1, 1, 1), await CountAsync(route, product));
        Assert.Equal((7m, 0m), await route.AssertAllocationsAsync(product));

        foreach (var other in new[] { form with { SourceBranchId = null }, form with { SourceBranchId = Guid.NewGuid() } })
        {
            using var refused = await seller.ReserveAsync(other);
            Assert.Equal((HttpStatusCode.Conflict, "idempotencyKey"), (refused.StatusCode, (await StockOperationTestData.ProblemAsync(refused)).GetProperty("field").GetString()));
        }
    }

    /// <summary>An older client's form, which names no sender, keeps the hash it was written with, so it is still known when it comes again.</summary>
    [Fact]
    public async Task An_order_without_a_sender_hashes_as_before()
    {
        var (route, _, form) = await StartAsync();
        form = form with { SourceBranchId = null };
        var line = form.Lines[0];

        var order = await route.Target.Admin.ReservedAsync(form);

        var id = order.Order.Header.Id;
        Assert.Null(order.TransferId);
        Assert.Equal(
            OrderRequestHash.Compute("create", id, [form.BranchId, form.PartyId, form.Priority, null, null, null, line.ProductId, line.Quantity, null, null, null, null, null, null]),
            await route.Target.InventoryAsync(db => db.OrderEvents.Where(e => e.OrderId == id && e.IdempotencyKey == form.IdempotencyKey).Select(e => e.RequestHash!).SingleAsync(Ct)));
    }

    /// <summary>A price is optional; one that is given is the order's, for whoever may see prices.</summary>
    [Fact]
    public async Task The_price_is_kept_with_the_order()
    {
        var (route, _, form) = await StartAsync();

        var priced = await route.Target.Admin.ReservedAsync(form with { Lines = [form.Lines[0] with { UnitPrice = 12.5m, Currency = "TRY" }] });

        Assert.Equal((12.5m, "TRY"), (Assert.Single(priced.Order.Lines).UnitPrice, priced.Order.Lines[0].Currency));
    }

    /// <summary>The list is opened for the customer at the counter; asked for on the order's page, it is the depot's to open.</summary>
    [Fact]
    public async Task The_orders_page_opens_no_list()
    {
        var (route, product, form) = await StartAsync();
        var order = await route.Target.Admin.ReservedAsync(form with { SourceBranchId = null });

        await route.FetchedAsync(order.Order, (product, 3));

        Assert.Equal((1, 1, 0), await CountAsync(route, product));
    }

    /// <summary>The depot has less than is asked for: nothing is written, not even the order.</summary>
    [Fact]
    public async Task Too_much_writes_nothing()
    {
        var (route, product, form) = await StartAsync(stock: 10, quantity: 3);
        var few = (await route.Source.BearingAsync()).Id;
        await route.Source.ReceiveAsync(few, "A-01", 2);

        using var refused = await route.Target.Admin.ReserveAsync(form with { Lines = [form.Lines[0], new OperationLine(few, 3)] });

        var problem = await StockOperationTestData.ProblemAsync(refused);
        Assert.Equal((HttpStatusCode.BadRequest, 2m), (refused.StatusCode, problem.GetProperty("available").GetDecimal()));
        Assert.Equal("Gönderen lokasyonda satılabilir 2 var.", problem.GetProperty("errors").GetProperty("lines[1].quantity")[0].GetString());
        Assert.Equal((0, 0, 0), await CountAsync(route, product));
        Assert.Equal((0, 0, 0), await CountAsync(route, few));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>One product in two lines is one line of the order and of the transfer, and is held against the depot's stock together.</summary>
    [Theory]
    [InlineData(6, true)]
    [InlineData(5, false)]
    public async Task Lines_of_one_product_count_together(int stock, bool opens)
    {
        var (route, product, form) = await StartAsync(stock, 3);
        form = form with { Lines = [form.Lines[0], form.Lines[0]] };

        using var response = await route.Target.Admin.ReserveAsync(form);

        Assert.Equal(opens, response.IsSuccessStatusCode);
        if (opens)
        {
            Assert.Equal((6m, 0m), (await StockOperationTestData.ReservationResultAsync(response)).Order.Fetching());
        }

        Assert.Equal((opens ? 0m : 5m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>A card nobody buys in any more is sold off all the same: every piece of it is there.</summary>
    [Fact]
    public async Task A_passive_product_is_fetched()
    {
        var (route, product, form) = await StartAsync();
        var card = (await route.Source.Admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product}", Ct))!;
        using (var passive = await route.Source.Admin.PutAsJsonAsync($"/api/products/{product}", new SaveProductRequest(
            card.CategoryId, null, card.BrandId, card.Designation, card.Name, card.UnitId, IsActive: false, RowVersion: card.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        Assert.Equal((3m, 0m), (await route.Target.Admin.ReservedAsync(form)).Order.Fetching());
    }

    [Fact]
    public async Task Needs_the_right_the_shop_and_a_look_at_the_depot()
    {
        var (route, product, form) = await StartAsync();
        async Task<HttpStatusCode> TriedAsync(HttpClient client, CreateOrderRequest asked)
        {
            using (client)
            {
                using var response = await client.ReserveAsync(asked with { IdempotencyKey = Key });
                return response.StatusCode;
            }
        }

        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(await SellerAsync(route, depot: null), form));
        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(await SellerAsync(route, shop: BranchAccessLevel.View), form));
        Assert.Equal(HttpStatusCode.Forbidden, await TriedAsync(
            (await InventoryTestData.UserAsync(
                factory, route.Source.Admin, "bakan." + Guid.NewGuid().ToString("N")[..8], [InventoryPermissions.ReservationsView],
                [new UserBranchAccessEntry(route.Target.Branch.Id, BranchAccessLevel.Operate), new UserBranchAccessEntry(route.Source.Branch.Id, BranchAccessLevel.View)])).Client,
            form));
        Assert.Equal((0, 0, 0), await CountAsync(route, product));
    }

    [Fact]
    public async Task The_sender_is_another_known_location_of_an_order()
    {
        var (route, product, form) = await StartAsync();
        async Task<(string, string)> RefusedAsync(CreateOrderRequest asked)
        {
            using var response = await route.Target.Admin.ReserveAsync(asked with { IdempotencyKey = Key });
            return await StockOperationTestData.FieldErrorAsync(response);
        }

        Assert.Equal(("sourceBranchId", "Mal siparişin lokasyonundan başka bir lokasyondan istenir."), await RefusedAsync(form with { SourceBranchId = form.BranchId }));
        Assert.Equal(("sourceBranchId", "Lokasyon bulunamadı."), await RefusedAsync(form with { SourceBranchId = Guid.NewGuid() }));
        Assert.Equal(("sourceBranchId", "Gönderen lokasyonu seçin."), await RefusedAsync(form with { SourceBranchId = Guid.Empty }));
        Assert.Equal(
            ("sourceBranchId", "Başka lokasyondan yalnız sipariş için mal istenir."),
            await RefusedAsync(form with { Type = CustomerOrderType.Reservation, Priority = OrderPriority.Normal }));
        Assert.Equal((0, 0, 0), await CountAsync(route, product));
    }

    /// <summary>
    /// K10: the list comes after the order, so an order stands without it. Sent again, the form opens the missing list; once there
    /// was one, by the form or by the depot itself, it opens no other.
    /// </summary>
    [Fact]
    public async Task A_list_that_could_not_be_opened_does_not_lose_the_order()
    {
        var (route, product, form) = await StartAsync();
        var other = form with { IdempotencyKey = Key };
        OrderOperationResult order, byHand;
        await SqlAsync(route, "CREATE TRIGGER inventory.NoLists ON inventory.PickLists AFTER INSERT AS THROW 51000, 'No lists today', 1");
        try
        {
            order = await route.Target.Admin.ReservedAsync(form);
            byHand = await route.Target.Admin.ReservedAsync(other);
        }
        finally
        {
            await SqlAsync(route, "DROP TRIGGER inventory.NoLists");
        }

        Assert.Equal((true, 3m), (order.Order.Header.IsOpen, order.Order.Fetching().Coming));
        Assert.Equal((2, 2, 0), await CountAsync(route, product));
        Assert.Equal((4m, 0m), await route.AssertAllocationsAsync(product));

        // The depot opened the other one's by hand and gave it up; that is its affair.
        var opened = await route.Source.Admin.TransferListOpenedAsync(byHand.TransferId!.Value);
        using (var closed = await route.Source.Admin.PostAsJsonAsync($"/api/picking/{opened.Header.Id}/close", new ClosePickListRequest("Sonra"), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        for (var i = 0; i < 2; i++)
        {
            Assert.True((await route.Target.Admin.ReservedAsync(form)).Replayed);
            Assert.True((await route.Target.Admin.ReservedAsync(other)).Replayed);
            Assert.Equal((2, 2, 2), await CountAsync(route, product));
        }

        Assert.NotNull((await route.Source.Admin.TransferAsync(order.TransferId!.Value)).OpenPickList);
        Assert.Null((await route.Source.Admin.TransferAsync(byHand.TransferId!.Value)).OpenPickList);
    }

    /// <summary>A form sent again long after opens no list for goods that are not picked any more.</summary>
    [Fact]
    public async Task A_form_sent_again_leaves_a_cancelled_transfer_alone()
    {
        var (route, product, form) = await StartAsync();
        var opened = await route.Target.Admin.ReservedAsync(form);
        await route.CancelledAsync(opened.Order);

        var again = await route.Target.Admin.ReservedAsync(form);

        Assert.False(again.Order.Header.IsOpen);
        Assert.Equal((1, 1, 1), await CountAsync(route, product));
        Assert.Equal((10m, 0m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>
    /// K12, F-4, F-5: the counter's whole way, by somebody who works at the shop only. The receipt and the delivery are two requests with
    /// their own keys; each sent twice, the goods come once and are sold once, and the shop's own stock is never touched.
    /// </summary>
    [Fact]
    public async Task The_goods_are_taken_over_and_given_once_each()
    {
        var (route, product, form) = await StartAsync();
        await route.Target.ReceiveAsync(product, "B-01", 2);
        using var seller = await SellerAsync(route, more: [TransferPermissions.View, TransferPermissions.Receive, InventoryPermissions.ReservationsDeliver]);
        var opened = await seller.ReservedAsync(form);
        route = route with { Document = new DocumentRef(DocumentKind.Transfer, opened.TransferId!.Value) };
        await route.Source.PostedAsync(route.Picking(product, 3));
        await route.Source.Admin.DispatchedAsync(route.Document.Id);

        var receipt = new ReceiveTransferRequest(Key, [new TransferGoodsLine(product, (await seller.TransferAsync(route.Document.Id)).Goods[0].ConditionId, 3)]);
        var forOrder = new List<OrderQuantity>();
        for (var i = 0; i < 2; i++)
        {
            using var response = await seller.ReceiveTransferAsync(route.Document.Id, receipt);
            forOrder.AddRange((await PickingTestData.ReadAsync<TransferOperationResult>(response)).ForOrder);
        }

        Assert.Equal([new OrderQuantity(product, 3), new OrderQuantity(product, 3)], forOrder);
        var delivery = new DeliverOrderRequest(Key, [new DeliverLine(product, forOrder[0].Quantity)]);
        var given = await seller.ActedAsync(opened.Order.Header.Id, "deliver", delivery);
        var again = await seller.ActedAsync(opened.Order.Header.Id, "deliver", delivery);

        Assert.Equal((false, true), (given.Replayed, again.Replayed));
        Assert.Equal(given.Operation!.MovementId, again.Operation!.MovementId);
        Assert.False(again.Order.Header.IsOpen);
        Assert.Equal(3m, Assert.Single(again.Order.Lines).Delivered);
        Assert.Single((await route.OrderAsync(again.Order)).DeliveryNotes);
        Assert.Equal((7m, 2m), await route.AssertAllocationsAsync(product));
    }

    /// <summary>Two counters want the last goods: one gets them, the other hears how much there is.</summary>
    [Fact]
    public async Task Two_counters_do_not_share_the_same_goods()
    {
        var route = await TransferRoute.CreateAsync(factory);
        using var watch = await DeadlockWatch.StartAsync(route.Source);
        for (var round = 0; round < 6; round++)
        {
            var (one, two) = ((await route.Source.BearingAsync()).Id, (await route.Source.BearingAsync()).Id);
            await route.Source.ReceiveAsync(one, "A-01", 4);
            await route.Source.ReceiveAsync(two, "A-01", 4);
            CreateOrderRequest[] forms = [await FormAsync(route, (one, 3), (two, 3)), await FormAsync(route, (two, 3), (one, 3))];

            var codes = await StartLine.RunAsync(2, async i =>
            {
                using var response = await route.Target.Admin.ReserveAsync(forms[i]);
                return response.StatusCode;
            });

            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.BadRequest], codes.Order());
            Assert.Equal((1, 1, 1), await CountAsync(route, one));
            Assert.Equal((1m, 0m), await route.AssertAllocationsAsync(one));
            Assert.Equal((1m, 0m), await route.AssertAllocationsAsync(two));
        }
    }

    private static Task<int> SqlAsync(TransferRoute route, string sql) => route.Source.InventoryAsync(db => db.Database.ExecuteSqlRawAsync(sql, Ct));
}
