using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>T2-04, K20 and K26: the price on an open document is filled, changed and removed by itself, by whom, and for which deliveries.</summary>
public sealed class OrderPriceTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    private static readonly string[] Seller =
        [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.ReservationsDeliver, InventoryPermissions.PriceView];

    private static Task<HttpResponseMessage> PricesAsync(HttpClient client, OrderDetail order, params OrderPrice[] lines) =>
        PricesAsync(client, order.Header.Id, new ChangeOrderPricesRequest(Key, order.Header.Version, lines));

    private static Task<HttpResponseMessage> PricesAsync(HttpClient client, Guid id, ChangeOrderPricesRequest request) =>
        client.PutAsJsonAsync($"/api/orders/{id}/prices", request, Ct);

    private static async Task<OrderDetail> PricedAsync(HttpClient client, OrderDetail order, params OrderPrice[] lines)
    {
        using var response = await PricesAsync(client, order, lines);
        return (await PickingTestData.ReadAsync<OrderOperationResult>(response)).Order;
    }

    [Fact]
    public async Task A_new_price_is_for_later_deliveries_and_the_history_says_from_what_to_what()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 10);
        var order = await world.OrderedAsync((product.Id, 6));
        Task<OrderOperationResult> Deliver(decimal quantity) => world.Admin.ActedAsync(order.Header.Id, "deliver",
            new DeliverOrderRequest(Key, [new DeliverLine(product.Id, quantity) { FromBinId = world.Bin("A-01").Id }]));
        async Task<(decimal?, string?, decimal?)> Written(OrderOperationResult delivery)
        {
            var line = Assert.Single((await world.MovementAsync(delivery.Operation!.MovementId)).Lines);
            return (line.UnitPrice, line.PriceCurrency, line.PriceRate);
        }

        var free = await Deliver(1);
        var filled = await PricedAsync(world.Admin, free.Order, new OrderPrice(product.Id, 12.5m));
        var first = await Deliver(1);
        var changed = await PricedAsync(world.Admin, first.Order, new OrderPrice(product.Id, 3, "eur", 48.25m));
        var second = await Deliver(1);
        var removed = await PricedAsync(world.Admin, second.Order, new OrderPrice(product.Id, null));
        var third = await Deliver(1);

        Assert.Equal((null, null, null), await Written(free));
        Assert.Equal((12.5m, "TRY", null), await Written(first));
        Assert.Equal((3m, "EUR", 48.25m), await Written(second));
        Assert.Null((await Written(third)).Item1);
        Assert.Equal((12.5m, "TRY"), (filled.Lines[0].UnitPrice, filled.Lines[0].Currency));
        Assert.Equal((3m, "EUR", 48.25m), (changed.Lines[0].UnitPrice, changed.Lines[0].Currency, changed.Lines[0].Rate));
        Assert.Equal((null, null, null), (removed.Lines[0].UnitPrice, removed.Lines[0].Currency, removed.Lines[0].Rate));
        var notes = removed.History.Where(h => h.Kind == OrderEventKind.HeaderChanged).ToList();
        Assert.Equal(["Fiyat: 3 EUR (kur 48,25) → yok", "Fiyat: 12,5 TRY → 3 EUR (kur 48,25)", "Fiyat: yok → 12,5 TRY"], notes.Select(h => h.Note));
        Assert.All(notes, h => Assert.Equal(product.Id, h.ProductId));
        // The quantities and the allocation stay.
        Assert.Equal((6m, 2m), (third.Order.Lines[0].Quantity, third.Order.Lines[0].Allocated));
        await world.AssertOrderHoldsAsync(order.Header.Id, product.Id);
    }

    [Fact]
    public async Task Who_sees_prices_fills_an_empty_one_and_only_who_may_change_prices_changes_one_written()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (first, second) = (await world.BearingAsync(), await world.BearingAsync());
        var order = await world.OrderedAsync((first.Id, 2), (second.Id, 2));
        using var seller = await world.OperatorAsync(Seller);
        using var manager = await world.OperatorAsync([.. Seller, InventoryPermissions.PriceChange]);
        using var reader = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.PriceView]);
        using var changer = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.PriceView, InventoryPermissions.PriceChange]);
        using var blind = await world.OperatorAsync([InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsCreate, InventoryPermissions.PriceChange]);
        using var looker = await world.OperatorAsync([.. Seller, InventoryPermissions.PriceChange], Modules.Identity.Contracts.BranchAccessLevel.View);

        async Task<HttpStatusCode> Status(HttpClient client, params OrderPrice[] lines)
        {
            using var response = await PricesAsync(client, await world.Admin.ReservationAsync(order.Header.Id), lines);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await Status(reader, new OrderPrice(first.Id, 10)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(blind, new OrderPrice(first.Id, 10)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(looker, new OrderPrice(first.Id, 10)));
        Assert.Equal(HttpStatusCode.OK, await Status(seller, new OrderPrice(first.Id, 10)));
        using (var refused = await PricesAsync(seller, await world.Admin.ReservationAsync(order.Header.Id), new OrderPrice(second.Id, 5), new OrderPrice(first.Id, 11)))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            var problem = await StockOperationTestData.ProblemAsync(refused);
            Assert.Equal(("lines[1].unitPrice", CustomerOrderService.PriceChangeForbiddenMessage), (problem.GetProperty("field").GetString(), problem.GetProperty("title").GetString()));
        }

        Assert.Equal(HttpStatusCode.Forbidden, await Status(seller, new OrderPrice(first.Id, null)));
        Assert.Equal([10m, null], (await world.Admin.ReservationAsync(order.Header.Id)).Lines.OrderBy(l => l.ProductId == first.Id ? 0 : 1).Select(l => l.UnitPrice));
        Assert.Equal(HttpStatusCode.OK, await Status(changer, new OrderPrice(first.Id, 11)));
        Assert.Equal(HttpStatusCode.Forbidden, await Status(changer, new OrderPrice(second.Id, 5)));
        Assert.Equal(HttpStatusCode.OK, await Status(manager, new OrderPrice(first.Id, null), new OrderPrice(second.Id, 5)));

        // Who may not see prices sees that something changed, never how much.
        var hidden = await blind.GetStringAsync($"/api/orders/{order.Header.Id}", Ct);
        Assert.DoesNotContain("Fiyat", hidden, StringComparison.Ordinal);
        Assert.DoesNotContain("TRY", hidden, StringComparison.Ordinal);
        Assert.Equal(4, (await blind.ReservationAsync(order.Header.Id)).History.Count(h => h.Kind == OrderEventKind.HeaderChanged && h.Note is null));
    }

    [Fact]
    public async Task A_reservation_gets_a_price_before_it_is_delivered_and_a_closed_document_none()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        await world.ReceiveAsync(product.Id, "A-01", 24);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 24)))).Order;

        var priced = await PricedAsync(world.Admin, reservation, new OrderPrice(product.Id, 7));
        Assert.Equal((7m, world.Piece.Name, null), (priced.Lines[0].UnitPrice, priced.Lines[0].PriceUnitName, priced.Lines[0].Quantity));
        var delivered = await world.Admin.ActedAsync(reservation.Header.Id, "deliver", new DeliverOrderRequest(Key));
        Assert.Equal(7m, Assert.Single((await world.MovementAsync(delivered.Operation!.MovementId)).Lines).UnitPrice);
        using var closed = await PricesAsync(world.Admin, delivered.Order, new OrderPrice(product.Id, 8));
        Assert.Equal(HttpStatusCode.BadRequest, closed.StatusCode);

        // An order entered in boxes is priced per box, with or without a price so far.
        var order = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 2, box.Id)))).Order;
        Assert.Equal((null, box.Name, 12m), (order.Lines[0].UnitPrice, order.Lines[0].PriceUnitName, order.Lines[0].PriceUnitFactor));
        Assert.Equal((120m, box.Name), (await PricedAsync(world.Admin, order, new OrderPrice(product.Id, 120))).Lines.Select(l => (l.UnitPrice!.Value, l.PriceUnitName!)).Single());
    }

    [Fact]
    public async Task A_wrong_form_is_refused_an_old_one_too_and_one_sent_again_writes_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, other) = (await world.BearingAsync(), await world.BearingAsync());
        var order = await world.OrderedAsync((product.Id, 2));

        async Task<string> Refused(params OrderPrice[] lines)
        {
            using var response = await PricesAsync(world.Admin, order, lines);
            return (await StockOperationTestData.FieldErrorAsync(response)).Field;
        }

        Assert.Equal("lines", await Refused());
        Assert.Equal("lines", await Refused(new OrderPrice(product.Id, 1), new OrderPrice(product.Id, 2)));
        Assert.Equal("lines", await Refused(new OrderPrice(product.Id, null)));
        Assert.Equal("lines[0].productId", await Refused(new OrderPrice(other.Id, 1)));
        Assert.Equal("lines[0].unitPrice", await Refused(new OrderPrice(product.Id, -1)));
        Assert.Equal("lines[0].currency", await Refused(new OrderPrice(product.Id, 1, "GBP")));
        Assert.Equal("lines[0].rate", await Refused(new OrderPrice(product.Id, 1, "TRY", 2)));

        var form = new ChangeOrderPricesRequest(Key, order.Header.Version, [new OrderPrice(product.Id, 9)]);
        var written = await PickingTestData.ReadAsync<OrderOperationResult>(await PricesAsync(world.Admin, order.Header.Id, form));
        var again = await PickingTestData.ReadAsync<OrderOperationResult>(await PricesAsync(world.Admin, order.Header.Id, form));
        using var old = await PricesAsync(world.Admin, order, new OrderPrice(product.Id, 10));
        using var reused = await PricesAsync(world.Admin, order.Header.Id, form with { Lines = [new OrderPrice(product.Id, 10)] });

        Assert.Equal((false, true, 9m), (written.Replayed, again.Replayed, again.Order.Lines[0].UnitPrice));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (old.StatusCode, reused.StatusCode));
        Assert.Single((await world.EventsAsync(order.Header.Id)), e => e.Kind == OrderEventKind.HeaderChanged);
    }

    /// <summary>A line written before the base unit was left out keeps its id (engine review 2, E-11).</summary>
    [Theory]
    [InlineData(CustomerOrderType.Order)]
    [InlineData(CustomerOrderType.Reservation)]
    public async Task A_stored_price_per_base_unit_is_the_same_price_when_it_names_the_unit(CustomerOrderType type)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        using var seller = await world.OperatorAsync(Seller);
        var line = new OperationLine(product.Id, 1, UnitPrice: 10);
        var id = (await seller.ReservedAsync(type == CustomerOrderType.Order
            ? OrderTestData.Order(world, customer.Id, line) : StockOperationTestData.Reservation(world, customer.Id, line))).Order.Header.Id;
        await world.InventoryAsync(db => db.OrderLines.Where(l => l.OrderId == id).ExecuteUpdateAsync(s => s.SetProperty(l => l.EnteredUnitId, world.Piece.Id), Ct));

        foreach (var sent in new[] { line, line with { UnitId = world.Piece.Id } })
        {
            var added = await seller.ActedAsync(id, "lines", new AddOrderLinesRequest(Key, [sent]) { Version = (await world.Admin.ReservationAsync(id)).Header.Version });
            Assert.DoesNotContain(added.Order.History, h => h.Kind == OrderEventKind.HeaderChanged);
        }
    }

    /// <summary>The base unit named by its id is the base unit (engine review, E-5): the same price per piece is the same price.</summary>
    [Theory]
    [InlineData(CustomerOrderType.Order)]
    [InlineData(CustomerOrderType.Reservation)]
    public async Task A_price_per_base_unit_is_the_same_with_and_without_the_units_id(CustomerOrderType type)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        using var seller = await world.OperatorAsync(Seller);
        var plain = new OperationLine(product.Id, 1, UnitPrice: 10);
        var named = plain with { UnitId = world.Piece.Id };
        foreach (var (first, second) in new[] { (plain, named), (named, plain) })
        {
            var form = type == CustomerOrderType.Order ? OrderTestData.Order(world, customer.Id, first) : StockOperationTestData.Reservation(world, customer.Id, first);
            var created = (await seller.ReservedAsync(form)).Order;
            Assert.True((await seller.ReservedAsync(form)).Replayed);

            var added = await seller.ActedAsync(created.Header.Id, "lines", new AddOrderLinesRequest(Key, [second]) { Version = created.Header.Version });

            Assert.Equal((10m, world.Piece.Name), (added.Order.Lines[0].UnitPrice, added.Order.Lines[0].PriceUnitName));
            Assert.DoesNotContain(added.Order.History, h => h.Kind == OrderEventKind.HeaderChanged);
        }
    }

    [Theory]
    [InlineData(CustomerOrderType.Order)]
    [InlineData(CustomerOrderType.Reservation)]
    public async Task Adding_a_product_does_not_change_its_price_without_the_right_to(CustomerOrderType type)
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 20);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        using var seller = await world.OperatorAsync(Seller);
        using var manager = await world.OperatorAsync([.. Seller, InventoryPermissions.PriceChange]);
        var form = type == CustomerOrderType.Order
            ? OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 1))
            : StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1));
        var id = (await seller.ReservedAsync(form)).Order.Header.Id;
        async Task<HttpResponseMessage> Add(HttpClient client, decimal? price) => await client.OrderActionAsync(id, "lines",
            new AddOrderLinesRequest(Key, [new OperationLine(product.Id, 1, UnitPrice: price)]) { Version = (await world.Admin.ReservationAsync(id)).Header.Version });
        async Task<HttpStatusCode> Status(HttpClient client, decimal? price)
        {
            using var response = await Add(client, price);
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await Status(seller, 10));
        Assert.Equal(HttpStatusCode.OK, await Status(seller, 10));
        Assert.Equal(HttpStatusCode.OK, await Status(seller, null));
        using var refused = await Add(seller, 9);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal("lines[0].unitPrice", (await StockOperationTestData.ProblemAsync(refused)).GetProperty("field").GetString());
        var before = (await world.Admin.ReservationAsync(id)).Lines[0];
        Assert.Equal((10m, 4m), (before.UnitPrice, type == CustomerOrderType.Order ? before.Quantity : before.Remaining));

        Assert.Equal(HttpStatusCode.OK, await Status(manager, 9));
        var after = await world.Admin.ReservationAsync(id);
        Assert.Equal(9m, after.Lines[0].UnitPrice);
        Assert.Contains(after.History, h => h.Note == "Fiyat: 10 TRY → 9 TRY");
    }
}
