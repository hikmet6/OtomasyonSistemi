using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Orders;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Opening an order (T2-03, K11, K12): nothing moves, what is free is allocated and the rest waits; once per form; and
/// adding products to it.
/// </summary>
public sealed class OrderCreateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task An_order_for_more_than_there_is_takes_what_is_free_and_waits_for_the_rest()
    {
        // No Ayrılanlar area: an order moves nothing (K12).
        var world = await StockWorld.CreateAsync(factory, false, "A-01");
        var product = await world.BearingAsync();
        var nothing = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 8), new OperationLine(nothing.Id, 2)) with
        {
            Priority = OrderPriority.Urgent, DeliveryDate = OrderTestData.Today.AddDays(3), Note = " Cuma gelecek ",
        };

        using var response = await world.Admin.ReserveAsync(form);
        var result = await StockOperationTestData.ReservationResultAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal((null, false), (result.Operation, result.Replayed));
        var header = result.Order.Header;
        Assert.Matches("^MS-[0-9]{6}$", header.Code);
        Assert.Equal((CustomerOrderType.Order, DocumentKind.CustomerOrder, OrderPriority.Urgent, OrderTestData.Today.AddDays(3), (DateOnly?)null, "Cuma gelecek"),
            (header.Type, header.DocumentKind, header.Priority, header.DeliveryDate, header.ExpiresAt, header.Note));
        Assert.Equal((true, 2, 2, 0), (header.IsOpen, header.ProductCount, header.WaitingCount, header.ArrivedCount));
        Assert.Equal((8m, 0m, 0m, 5m, 3m, 0m), result.Order.State(product.Id));
        Assert.Equal((2m, 0m, 0m, 0m, 2m, 0m), result.Order.State(nothing.Id));
        Assert.Equal([0m, 0m], await world.AssertAllocationsAsync(product.Id, nothing.Id));
        Assert.Empty(await world.InventoryAsync(db => db.StockMovements.Where(m => m.DocumentId == header.Id).ToListAsync(Ct)));

        // Satılabilir is zero, not below, and the goods are still on the shelf.
        var stock = (await world.Admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{product.Id}", Ct))!;
        var level = Assert.Single(stock.Levels.Branches);
        Assert.Equal((0m, 5m, 0m), (level.Available, level.Allocated, level.Reserved));
        Assert.Equal([(OrderEventKind.Created, null, null), (OrderEventKind.Allocated, 0m, 5m)],
            (await world.EventsAsync(header.Id)).Select(e => (e.Kind, e.PreviousQuantity, e.Quantity)));
        Assert.Equal([OrderEventKind.Allocated, OrderEventKind.Created], result.Order.History.Select(h => h.Kind));
        Assert.All(result.Order.History, h => Assert.False(string.IsNullOrEmpty(h.UserName)));
    }

    [Fact]
    public async Task The_first_order_gets_the_goods_and_an_urgent_one_takes_nothing_from_it()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);

        var first = await world.OrderedAsync((product.Id, 4));
        var urgent = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 4)) with { Priority = OrderPriority.Urgent })).Order;

        Assert.Equal((4m, 0m, 0m, 1m, 3m, 0m), urgent.State());
        Assert.Equal(4m, (await world.Admin.ReservationAsync(first.Header.Id)).State().Allocated);
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task The_same_form_twice_is_one_order_and_another_body_under_its_key_is_a_conflict()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 5);
        var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 3));

        var first = await world.Admin.ReservedAsync(form);
        using var again = await world.Admin.ReserveAsync(form);
        using var other = await world.Admin.ReserveAsync(form with { Priority = OrderPriority.Urgent });
        using var reservation = await world.Admin.ReserveAsync(form with { Type = CustomerOrderType.Reservation });
        var reserved = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1));
        await world.Admin.ReservedAsync(reserved);
        using var asOrder = await world.Admin.ReserveAsync(reserved with { Type = CustomerOrderType.Order });

        var answer = await StockOperationTestData.ReservationResultAsync(again);
        Assert.Equal((HttpStatusCode.OK, first.Order.Header.Id, true), (again.StatusCode, answer.Order.Header.Id, answer.Replayed));
        foreach (var conflict in new[] { other, reservation, asOrder })
        {
            Assert.Equal(HttpStatusCode.Conflict, conflict.StatusCode);
            Assert.Equal(StockPosting.KeyReusedMessage, (await StockOperationTestData.ProblemAsync(conflict)).GetProperty("title").GetString());
        }

        Assert.Equal(3m, await world.AllocatedAsync(first.Order.Header.Id, product.Id));
        Assert.Equal(2, await world.InventoryAsync(db => db.CustomerOrders.CountAsync(o => o.PartyId == customer.Id, Ct)));
    }

    [Fact]
    public async Task An_order_needs_a_customer_a_day_within_a_year_lines_that_fit_and_no_shelf()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var serial = await world.BearingAsync(tracking: TrackingType.Serial);
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var supplier = await world.Admin.CreatePartyAsync(isSupplier: true);
        var passive = await world.Admin.PostAsync<PartySummary>(
            "/api/parties", new SavePartyRequest(CatalogTestData.NewName("Cari"), PartyKind.Company, IsCustomer: true, IsActive: false));
        var form = OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 1));

        async Task<(string, string)> RefusedAsync(CreateOrderRequest request)
        {
            using var response = await world.Admin.ReserveAsync(request with { IdempotencyKey = StockOperationTestData.NewKey() });
            return await StockOperationTestData.FieldErrorAsync(response);
        }

        Assert.Equal(("partyId", OperationRules.CustomerRequiredMessage), await RefusedAsync(form with { PartyId = Guid.Empty }));
        Assert.Equal(("partyId", PartyRules.NotCustomerMessage), await RefusedAsync(form with { PartyId = supplier.Id }));
        Assert.Equal(("partyId", "Cari bulunamadı."), await RefusedAsync(form with { PartyId = Guid.NewGuid() }));
        Assert.Equal(("partyId", "Pasif bir cari seçilemez."), await RefusedAsync(form with { PartyId = passive.Id }));
        Assert.Equal(("branchId", OperationRules.LocationRequiredMessage), await RefusedAsync(form with { BranchId = Guid.Empty }));
        Assert.Equal(("expiresAt", ReservationRules.NoExpiryMessage), await RefusedAsync(form with { ExpiresAt = OrderTestData.Today.AddDays(2) }));
        Assert.Equal(("deliveryDate", OrderRules.PastDeliveryMessage), await RefusedAsync(form with { DeliveryDate = OrderTestData.Today.AddDays(-1) }));
        Assert.Equal(("deliveryDate", OrderRules.FarDeliveryMessage), await RefusedAsync(form with { DeliveryDate = OrderTestData.Today.AddDays(366) }));
        Assert.Equal(("deliveryDate", CustomerOrderService.DeliveryOnReservationMessage),
            await RefusedAsync(form with { Type = CustomerOrderType.Reservation, DeliveryDate = OrderTestData.Today }));
        Assert.Equal("lines", (await RefusedAsync(form with { Lines = [] })).Item1);
        Assert.Equal("lines", (await RefusedAsync(form with { Lines = [.. Enumerable.Repeat(form.Lines[0], OrderLimits.MaxLines + 1)] })).Item1);
        Assert.Equal(("lines[0].quantity", StockQuantityRules.WholeMessage), await RefusedAsync(form with { Lines = [new OperationLine(product.Id, 1.5m)] }));
        Assert.Equal("lines[0].quantity", (await RefusedAsync(form with { Lines = [new OperationLine(product.Id, 0)] })).Item1);
        Assert.Equal("lines[0].unitId", (await RefusedAsync(form with { Lines = [new OperationLine(product.Id, 1, UnitId: Guid.NewGuid())] })).Item1);
        Assert.Equal(("lines[0].productId", StockPosting.SerialMessage), await RefusedAsync(form with { Lines = [new OperationLine(serial.Id, 1)] }));
        Assert.Equal(("lines[0].fromBinId", CustomerOrderService.NoShelfMessage),
            await RefusedAsync(form with { Lines = [new OperationLine(product.Id, 1, FromBinId: world.Bin("A-01").Id)] }));
        Assert.Equal(0, await world.InventoryAsync(db => db.CustomerOrders.CountAsync(o => o.PartyId == customer.Id, Ct)));
    }

    /// <summary>
    /// A line with two faults names one of them: the card, then the shelf an order does not take, the quantity, the unit,
    /// what it makes in base units, and the price last.
    /// </summary>
    [Fact]
    public async Task Of_two_faults_in_a_line_the_first_checked_is_named()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (product, serial) = (await world.BearingAsync(), await world.BearingAsync(tracking: TrackingType.Serial));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var (foreign, shelf) = (Guid.NewGuid(), world.Bin("A-01").Id);
        async Task<(string, string)> RefusedAsync(params OperationLine[] lines)
        {
            using var response = await world.Admin.ReserveAsync(OrderTestData.Order(world, customer.Id, lines));
            return await StockOperationTestData.FieldErrorAsync(response);
        }

        Assert.Equal(("lines[0].productId", "Ürünü seçin."), await RefusedAsync(new OperationLine(Guid.Empty, 0, UnitId: foreign, FromBinId: shelf)));
        Assert.Equal(("lines[0].productId", "Stok kartı bulunamadı."), await RefusedAsync(new OperationLine(Guid.NewGuid(), 0, UnitId: foreign, FromBinId: shelf)));
        Assert.Equal(("lines[0].productId", StockPosting.SerialMessage), await RefusedAsync(new OperationLine(serial.Id, 0, UnitId: foreign, FromBinId: shelf)));
        Assert.Equal(("lines[0].fromBinId", CustomerOrderService.NoShelfMessage), await RefusedAsync(new OperationLine(product.Id, 0, UnitId: foreign, FromBinId: shelf)));
        Assert.Equal(("lines[0].quantity", "Miktar sıfırdan büyük olmalı."), await RefusedAsync(new OperationLine(product.Id, 0, UnitId: foreign, UnitPrice: -1)));
        Assert.Equal(("lines[0].unitId", "Bu ürün bu birimi kullanmıyor."), await RefusedAsync(new OperationLine(product.Id, 1.5m, UnitId: foreign, UnitPrice: -1)));
        Assert.Equal(("lines[0].quantity", StockQuantityRules.WholeMessage), await RefusedAsync(new OperationLine(product.Id, 1.5m, UnitPrice: -1)));
        Assert.Equal("lines[0].unitPrice", (await RefusedAsync(new(product.Id, 1, UnitPrice: -1), new(Guid.Empty, 1))).Item1);
    }

    [Fact]
    public async Task Of_a_passive_card_only_what_is_there_can_be_ordered()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 3);
        var card = (await world.Admin.GetFromJsonAsync<ProductSummary>($"/api/products/{product.Id}", Ct))!;
        using (var passive = await world.Admin.PutAsJsonAsync($"/api/products/{product.Id}", new SaveProductRequest(
            card.CategoryId, null, card.BrandId, card.Designation, card.Name, card.UnitId, IsActive: false, RowVersion: card.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, passive.StatusCode);
        }

        using var more = await world.Admin.ReserveAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 4)));
        var there = await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(product.Id, 3)));

        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(more)).Field);
        Assert.Equal((3m, 0m, 0m, 3m, 0m, 0m), there.Order.State());
        Assert.Equal([0m], await world.AssertAllocationsAsync(product.Id));
    }

    [Fact]
    public async Task Products_are_added_a_known_one_wants_more_and_a_new_price_replaces_the_old()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var second = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "A-01", 30);
        var opened = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id,
            new OperationLine(product.Id, 1, UnitId: box.Id, UnitPrice: 120), new OperationLine(product.Id, 1, UnitId: box.Id)))).Order;
        Assert.Equal((24m, 24m, 0m), (opened.Lines[0].Quantity, opened.Lines[0].Allocated, opened.Lines[0].Waiting));
        Assert.Equal((120m, "TRY", box.Name, 12m), (opened.Lines[0].UnitPrice, opened.Lines[0].Currency, opened.Lines[0].PriceUnitName, opened.Lines[0].PriceUnitFactor));

        var form = new AddOrderLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 10, UnitPrice: 11), new OperationLine(second.Id, 1)])
        {
            Version = opened.Header.Version,
        };
        using var blind = await world.Admin.OrderActionAsync(opened.Header.Id, "lines", form with { Version = null });
        var added = await world.Admin.ActedAsync(opened.Header.Id, "lines", form);
        var again = await world.Admin.ActedAsync(opened.Header.Id, "lines", form);

        Assert.Equal(HttpStatusCode.Conflict, blind.StatusCode);
        Assert.Equal((34m, 0m, 0m, 30m, 4m, 0m), added.Order.State(product.Id));
        Assert.Equal((1m, 0m, 0m, 0m, 1m, 0m), added.Order.State(second.Id));
        Assert.Equal((11m, world.Piece.Name), added.Order.Lines.Where(l => l.ProductId == product.Id).Select(l => (l.UnitPrice!.Value, l.PriceUnitName!)).Single());
        Assert.Equal((true, 34m), (again.Replayed, again.Order.State(product.Id).Quantity));
        Assert.Equal([0m, 0m], await world.AssertAllocationsAsync(product.Id, second.Id));
    }

    [Fact]
    public async Task What_was_typed_is_kept_only_while_it_says_the_whole_quantity()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var (boxed, plain, mixed) = (await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]), await world.BearingAsync(), await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var order = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id,
            new OperationLine(boxed.Id, 5, UnitId: box.Id), new OperationLine(plain.Id, 4), new OperationLine(plain.Id, 6),
            new OperationLine(mixed.Id, 1, UnitId: box.Id), new OperationLine(mixed.Id, 3)))).Order;
        async Task<(decimal?, decimal?)> KeptAsync(Guid productId)
        {
            var line = await world.OrderLineAsync(order.Header.Id, productId);
            return (line.Quantity, line.EnteredQuantity);
        }

        async Task AddBoxesAsync(decimal boxes) => order = (await world.Admin.ActedAsync(order.Header.Id, "lines",
            new AddOrderLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(boxed.Id, boxes, UnitId: box.Id)]) { Version = order.Header.Version })).Order;

        Assert.Equal((60m, 5m), await KeptAsync(boxed.Id));
        Assert.Equal((10m, null), await KeptAsync(plain.Id));
        Assert.Equal((15m, null), await KeptAsync(mixed.Id));
        await AddBoxesAsync(1);
        Assert.Equal((72m, 6m), await KeptAsync(boxed.Id));

        // Changed in pieces, it is no number of boxes any more, and two boxes more do not make it one.
        order = (await world.Admin.ActedAsync(order.Header.Id, "quantities",
            new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(boxed.Id, 50)]))).Order;
        await AddBoxesAsync(2);
        Assert.Equal((74m, null), await KeptAsync(boxed.Id));

        // Taken off the order and ordered again: the line starts over.
        order = (await world.Admin.ActedAsync(order.Header.Id, "quantities",
            new ChangeOrderQuantitiesRequest(StockOperationTestData.NewKey(), order.Header.Version, [new OrderQuantity(boxed.Id, 0)]))).Order;
        await AddBoxesAsync(3);
        Assert.Equal((36m, 3m), await KeptAsync(boxed.Id));
    }

    [Fact]
    public async Task A_reservation_keeps_the_price_agreed_and_hashes_as_before_without_one()
    {
        var world = await StockWorld.CreateAsync(factory, true, "A-01");
        var (priced, plain) = (await world.BearingAsync(), await world.BearingAsync());
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(priced.Id, "A-01", 5);
        await world.ReceiveAsync(plain.Id, "A-01", 5);
        var form = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(priced.Id, 2, UnitPrice: 40, Currency: "usd", Rate: 41.5m), new OperationLine(plain.Id, 1));

        var opened = await world.Admin.ReservedAsync(form);
        var again = await world.Admin.ReservedAsync(form);
        using var other = await world.Admin.ReserveAsync(form with { Lines = [form.Lines[0] with { UnitPrice = 41 }, form.Lines[1]] });
        var added = await world.Admin.ActedAsync(opened.Order.Header.Id, "lines", new AddOrderLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(plain.Id, 1, UnitPrice: 7)]));

        Assert.Equal((40m, "USD", 41.5m), opened.Order.Lines.Where(l => l.ProductId == priced.Id).Select(l => (l.UnitPrice!.Value, l.Currency!, l.Rate!.Value)).Single());
        Assert.Null(opened.Order.Lines.Single(l => l.ProductId == plain.Id).UnitPrice);
        Assert.Null(opened.Order.Lines[0].Quantity);
        Assert.Equal((true, opened.Operation!.MovementId), (again.Replayed, again.Operation!.MovementId));
        Assert.Equal(HttpStatusCode.Conflict, other.StatusCode);
        Assert.Equal((7m, 2m), added.Order.Lines.Where(l => l.ProductId == plain.Id).Select(l => (l.UnitPrice!.Value, l.Remaining)).Single());
        Assert.Null((await world.MovementAsync(opened.Operation.MovementId)).Lines[0].UnitPrice);
        Assert.Equal([OrderEventKind.Created], opened.Order.History.Select(h => h.Kind));
    }
}
