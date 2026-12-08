using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Parties.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A form sent again under its key answers with what it wrote the first time, whatever changed since (review 11, M2): a
/// retired reason, a passive customer or a reservation closed meanwhile do not turn the retry into a refusal. A key
/// reused for another form is a conflict, "all that is left" included (review 11, M1).
/// </summary>
public sealed class OperationRetryTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static async Task AssertAgainAsync(HttpResponseMessage response, Guid movementId)
    {
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode}: {text}");
        using var document = JsonDocument.Parse(text);
        var operation = document.RootElement.TryGetProperty("operation", out var inner) ? inner : document.RootElement;
        Assert.Equal((movementId, true), (operation.GetProperty("movementId").GetGuid(), operation.GetProperty("alreadyPosted").GetBoolean()));
    }

    [Fact]
    public async Task A_fire_sent_again_after_its_reason_was_retired_answers_with_the_first_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var name = "Geçici " + Guid.NewGuid().ToString("N")[..6];
        var reason = await world.Admin.PostAsync<StockReasonInfo>("/api/stock/reasons", new SaveStockReasonRequest(name, StockReasonScope.Waste));
        var form = new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2)], world.Branch.Id, ReasonId: reason.Id);
        var first = await world.Admin.OperatedAsync("/stock/waste", form);

        using var retire = await world.Admin.PutAsJsonAsync($"/api/stock/reasons/{reason.Id}", new SaveStockReasonRequest(name, StockReasonScope.Waste, IsActive: false), Ct);
        retire.EnsureSuccessStatusCode();
        using var again = await world.Admin.OperateAsync("/stock/waste", form);

        await AssertAgainAsync(again, first.MovementId);
        Assert.Equal(8m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task A_sale_a_reservation_and_a_delivery_sent_again_after_the_customer_went_passive_answer_with_the_first_result()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var sale = new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id, customer.Id);
        var sold = await world.Admin.OperatedAsync("/stock/sales", sale);
        var reservation = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3));
        var opened = await world.Admin.ReservedAsync(reservation);
        var id = opened.Reservation.Header.Id;
        var deliver = new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)]);
        using (var delivered = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", deliver, Ct))
        {
            delivered.EnsureSuccessStatusCode();
        }

        var deliveredId = (await world.LinesAsync(product.Id)).Last().MovementId;
        using var passive = await world.Admin.PutAsJsonAsync(
            $"/api/parties/{customer.Id}", new SavePartyRequest(customer.Title, PartyKind.Company, IsCustomer: true, IsActive: false), Ct);
        passive.EnsureSuccessStatusCode();

        using var saleAgain = await world.Admin.OperateAsync("/stock/sales", sale);
        using var reservationAgain = await world.Admin.ReserveAsync(reservation);
        using var deliverAgain = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", deliver, Ct);

        await AssertAgainAsync(saleAgain, sold.MovementId);
        await AssertAgainAsync(reservationAgain, opened.Operation.MovementId);
        await AssertAgainAsync(deliverAgain, deliveredId);
        Assert.Equal(6m, await world.QuantityAsync(product.Id, "AA01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Products_added_again_after_the_reservation_closed_answer_with_the_first_result()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.BearingAsync();
        var second = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(first.Id, "AA01", 5);
        await world.ReceiveAsync(second.Id, "AA01", 5);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(first.Id, 2)))).Reservation.Header.Id;
        var add = new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(second.Id, 1)]);
        using var addResponse = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/lines", add, Ct);
        var added = await StockOperationTestData.ReservationResultAsync(addResponse);
        using (var all = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey()), Ct))
        {
            all.EnsureSuccessStatusCode();
        }

        Assert.False((await world.Admin.ReservationAsync(id)).Header.IsOpen);
        using var again = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/lines", add, Ct);

        await AssertAgainAsync(again, added.Operation.MovementId);
        Assert.Equal(4m, await world.QuantityAsync(second.Id, "AA01"));
    }

    [Fact]
    public async Task A_key_of_all_that_is_left_sent_to_the_other_route_or_one_of_named_lines_sent_as_all_is_a_conflict()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);
        async Task<Guid> OpenAsync(decimal quantity) =>
            (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, quantity)))).Reservation.Header.Id;
        Task<HttpResponseMessage> SendAsync(Guid id, string route, string key, decimal? quantity = null) => route == "deliver"
            ? world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", new DeliverReservationRequest(key, quantity is { } d ? [new DeliverLine(product.Id, d)] : null), Ct)
            : world.Admin.PostAsJsonAsync($"/api/reservations/{id}/cancel", new CancelReservationRequest(key, quantity is { } c ? [new ReturnLine(product.Id, c)] : null), Ct);

        var delivered = await OpenAsync(4);
        var deliverAll = StockOperationTestData.NewKey();
        using var deliverFirst = await SendAsync(delivered, "deliver", deliverAll);
        var deliverMovement = (await StockOperationTestData.ReservationResultAsync(deliverFirst)).Operation.MovementId;
        using var deliverOnCancel = await SendAsync(delivered, "cancel", deliverAll);
        using var deliverAgain = await SendAsync(delivered, "deliver", deliverAll);

        var cancelled = await OpenAsync(3);
        var cancelAll = StockOperationTestData.NewKey();
        using var cancelFirst = await SendAsync(cancelled, "cancel", cancelAll);
        var cancelMovement = (await StockOperationTestData.ReservationResultAsync(cancelFirst)).Operation.MovementId;
        using var cancelOnDeliver = await SendAsync(cancelled, "deliver", cancelAll);
        using var cancelAgain = await SendAsync(cancelled, "cancel", cancelAll);

        var named = await OpenAsync(2);
        var namedKey = StockOperationTestData.NewKey();
        using var namedFirst = await SendAsync(named, "deliver", namedKey, 2);
        namedFirst.EnsureSuccessStatusCode();
        using var namedAsAll = await SendAsync(named, "deliver", namedKey);

        Assert.Equal(HttpStatusCode.Conflict, deliverOnCancel.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, cancelOnDeliver.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, namedAsAll.StatusCode);
        await AssertAgainAsync(deliverAgain, deliverMovement);
        await AssertAgainAsync(cancelAgain, cancelMovement);
        Assert.Equal(14m, await world.QuantityAsync(product.Id, "AA01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_fire_sent_again_after_its_reason_was_renamed_answers_with_the_first_movement()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var name = "Kayıp " + Guid.NewGuid().ToString("N")[..6];
        var reason = await world.Admin.PostAsync<StockReasonInfo>("/api/stock/reasons", new SaveStockReasonRequest(name, StockReasonScope.Waste));
        var form = new StockOperationRequest(
            StockOperationTestData.NewKey(), [new OperationLine(product.Id, 2)], world.Branch.Id, ReasonId: reason.Id, Note: "depoda bulunamadı");
        var first = await world.Admin.OperatedAsync("/stock/waste", form);

        // Review 11 fix round, R1: the retry is built with the reason text its key stored, not the reason's new name.
        using var rename = await world.Admin.PutAsJsonAsync(
            $"/api/stock/reasons/{reason.Id}", new SaveStockReasonRequest(name + " mal", StockReasonScope.Waste), Ct);
        rename.EnsureSuccessStatusCode();
        using var again = await world.Admin.OperateAsync("/stock/waste", form);

        await AssertAgainAsync(again, first.MovementId);
        Assert.Equal(8m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task A_key_of_another_movement_sent_to_add_products_is_a_conflict_even_on_a_closed_reservation()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var sale = new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)], world.Branch.Id, customer.Id);
        await world.Admin.OperatedAsync("/stock/sales", sale);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Reservation.Header.Id;
        var deliverKey = StockOperationTestData.NewKey();
        using (var all = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", new DeliverReservationRequest(deliverKey), Ct))
        {
            all.EnsureSuccessStatusCode();
        }

        // Review 11 fix round, R2: only a key that added products to this reservation is a replay of /lines.
        using var saleKey = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{id}/lines", new AddReservationLinesRequest(sale.IdempotencyKey, [new OperationLine(product.Id, 1)]), Ct);
        using var deliverKeyAsLines = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{id}/lines", new AddReservationLinesRequest(deliverKey, [new OperationLine(product.Id, 1)]), Ct);

        Assert.Equal(HttpStatusCode.Conflict, saleKey.StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, deliverKeyAsLines.StatusCode);
        Assert.Equal(7m, await world.QuantityAsync(product.Id, "AA01"));
    }
}
