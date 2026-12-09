using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>İptal et ve rafa geri al (issue 11): goods back from Ayrılanlar to a shelf, the one they came from unless told otherwise.</summary>
public sealed class ReservationCancelTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Task<HttpResponseMessage> CancelAsync(HttpClient client, Guid id, CancelReservationRequest request) =>
        client.PostAsJsonAsync($"/api/reservations/{id}/cancel", request, Ct);

    [Fact]
    public async Task Goods_go_back_to_the_shelf_they_came_from_with_their_batch_and_condition()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var received = await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Open);
        await world.ReceiveAsync(product.Id, "AA02", 5, condition: world.Boxed);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id,
            new OperationLine(product.Id, 4, FromBinId: world.Bin("AA01").Id)));
        var id = opened.Reservation.Header.Id;
        Assert.Equal("AA01", opened.Reservation.Lines[0].SuggestedReturnBinCode);

        using var part = await CancelAsync(world.Admin, id, new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 1)]));
        var partResult = await StockOperationTestData.ReservationResultAsync(part);
        using var elsewhere = await CancelAsync(world.Admin, id,
            new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 1, world.Bin("AA02").Id)]));
        await StockOperationTestData.ReservationResultAsync(elsewhere);

        var back = Assert.Single(partResult.Operation.Lines);
        Assert.Equal(((Guid?)world.Bin("AA01").Id, received.Lines[0].BatchId, (Guid?)world.Open), (back.ToBinId, back.BatchId, back.ToConditionId));
        Assert.Equal((2m, 6m), (await world.QuantityAsync(product.Id, "AA01"), await world.QuantityAsync(product.Id, "AA02")));
        var detail = await world.Admin.ReservationAsync(id);
        Assert.Equal((4m, 2m, 2m, true), (detail.Lines[0].Reserved, detail.Lines[0].Returned, detail.Lines[0].Remaining, detail.Header.IsOpen));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_shelf_under_count_is_not_the_suggested_return_shelf_and_the_goods_go_to_Gelenler()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id,
            new OperationLine(product.Id, 2, FromBinId: world.Bin("AA01").Id)));
        var id = opened.Reservation.Header.Id;
        await world.Admin.StartedAsync(world.Bin("AA01").Id);

        var detail = await world.Admin.ReservationAsync(id);
        using var cancelled = await CancelAsync(world.Admin, id, new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 1)]));
        var result = await StockOperationTestData.ReservationResultAsync(cancelled);

        Assert.Equal(BinAreas.IncomingCode, detail.Lines[0].SuggestedReturnBinCode);
        Assert.Equal((Guid?)world.Area(BinKind.Incoming).Id, Assert.Single(result.Operation.Lines).ToBinId);
        Assert.Equal(3m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task Taking_back_all_that_is_left_closes_the_reservation_and_Satilabilir_grows_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.BearingAsync();
        var second = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(first.Id, "AA01", 5);
        await world.ReceiveAsync(second.Id, "AA01", 5);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id,
            new OperationLine(first.Id, 3), new OperationLine(second.Id, 2)));

        using var response = await CancelAsync(world.Admin, opened.Reservation.Header.Id, new CancelReservationRequest(StockOperationTestData.NewKey()));
        var result = await StockOperationTestData.ReservationResultAsync(response);

        Assert.False(result.Reservation.Header.IsOpen);
        Assert.All(result.Reservation.Lines, l => Assert.Equal(0m, l.Remaining));
        Assert.Equal((5m, 5m), (await world.QuantityAsync(first.Id, "AA01"), await world.QuantityAsync(second.Id, "AA01")));
        Assert.Equal(MovementKind.Unreserve, (await world.MovementAsync(result.Operation.MovementId)).Kind);
    }

    [Fact]
    public async Task A_shelf_the_user_names_keeps_the_batch_and_condition_and_one_at_another_location_is_refused()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var other = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var received = await world.ReceiveAsync(product.Id, "AA01", 5, condition: world.Open);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)))).Reservation.Header.Id;

        using var named = await CancelAsync(world.Admin, id,
            new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 2, world.Bin("AA02").Id)]));
        using var away = await CancelAsync(world.Admin, id,
            new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 1, other.Bin("BB01").Id)]));

        var back = Assert.Single((await StockOperationTestData.ReservationResultAsync(named)).Operation.Lines);
        Assert.Equal(((Guid?)world.Bin("AA02").Id, received.Lines[0].BatchId, (Guid?)world.Open), (back.ToBinId, back.BatchId, back.ToConditionId));
        Assert.Equal(("lines[0].toBinId", Otomasyon.Modules.Inventory.Stock.MovementRules.CrossBranchMessage), await StockOperationTestData.FieldErrorAsync(away));
        Assert.Equal((1m, 2m, 2m), ((await world.Admin.ReservationAsync(id)).Lines[0].Remaining,
            await world.QuantityAsync(product.Id, "AA01"), await world.QuantityAsync(product.Id, "AA02")));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task The_suggested_shelf_leaves_out_a_reserve_that_was_reversed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await world.ReceiveAsync(product.Id, "AA02", 5);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id,
            new OperationLine(product.Id, 2, FromBinId: world.Bin("AA01").Id)))).Reservation.Header.Id;
        using var addResponse = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/lines",
            new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, FromBinId: world.Bin("AA02").Id)]), Ct);
        var added = await StockOperationTestData.ReservationResultAsync(addResponse);
        Assert.Equal("AA02", added.Reservation.Lines[0].SuggestedReturnBinCode);

        Assert.True((await world.ReverseAsync(added.Operation.MovementId, "Yanlış raftan")).Succeeded);

        Assert.Equal("AA01", (await world.Admin.ReservationAsync(id)).Lines[0].SuggestedReturnBinCode);
    }

    [Fact]
    public async Task An_inactive_source_shelf_sends_the_goods_to_Gelenler()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 2);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)));
        await world.SetInactiveByHandAsync("AA01");

        var detail = await world.Admin.ReservationAsync(opened.Reservation.Header.Id);
        using var response = await CancelAsync(world.Admin, opened.Reservation.Header.Id, new CancelReservationRequest(StockOperationTestData.NewKey()));
        await StockOperationTestData.ReservationResultAsync(response);

        Assert.Equal(BinAreas.IncomingCode, detail.Lines[0].SuggestedReturnBinCode);
        Assert.Equal(2m, await world.QuantityAsync(product.Id, BinAreas.IncomingCode));
    }

    [Fact]
    public async Task Cancelling_needs_its_permission_and_a_warehouse_user_may_cancel_without_delivering()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 4);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)));
        using var seller = await world.OperatorAsync([InventoryPermissions.ReservationsDeliver]);
        using var warehouse = await world.OperatorAsync([InventoryPermissions.ReservationsCancel]);

        using var refused = await CancelAsync(seller, opened.Reservation.Header.Id, new CancelReservationRequest(StockOperationTestData.NewKey()));
        using var allowed = await CancelAsync(warehouse, opened.Reservation.Header.Id, new CancelReservationRequest(StockOperationTestData.NewKey()));

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        Assert.Equal(4m, await world.QuantityAsync(product.Id, "AA01"));
    }
}
