using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Two people closing the same reservation at once (issue 11): 20 rounds each, started together at an async barrier.
/// No balance goes below zero, the ledger agrees with the balances, and what was reserved is accounted for once.
/// </summary>
public sealed class ReservationConcurrencyTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const int Rounds = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_deliveries_of_all_that_is_left_go_through_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", Rounds * 3);
        for (var round = 0; round < Rounds; round++)
        {
            var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)))).Reservation.Header.Id;

            var responses = await StartLine.RunAsync(2, async _ =>
            {
                using var response = await world.Admin.PostAsJsonAsync(
                    $"/api/reservations/{id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey()), Ct);
                return response.StatusCode;
            });

            Assert.Equal(1, responses.Count(s => s == HttpStatusCode.OK));
            Assert.All(responses.Where(s => s != HttpStatusCode.OK), s => Assert.Contains(s, new[] { HttpStatusCode.Conflict, HttpStatusCode.BadRequest }));
            var detail = await world.Admin.ReservationAsync(id);
            Assert.Equal((3m, 3m, 0m, false), (detail.Lines[0].Reserved, detail.Lines[0].Delivered, detail.Lines[0].Remaining, detail.Header.IsOpen));
        }

        Assert.Equal(0m, await world.QuantityAsync(product.Id, BinAreas.ReservedCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_delivery_racing_a_cancellation_accounts_for_every_piece_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        for (var round = 0; round < Rounds; round++)
        {
            var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 4)))).Reservation.Header.Id;

            await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver",
                        new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 3)]), Ct)
                    : await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/cancel",
                        new CancelReservationRequest(StockOperationTestData.NewKey(), [new ReturnLine(product.Id, 3)]), Ct);
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest, response.StatusCode.ToString());
                return response.StatusCode;
            });

            var detail = await world.Admin.ReservationAsync(id);
            var line = detail.Lines[0];
            Assert.Equal(4m, line.Delivered + line.Returned + line.Remaining);
            Assert.Equal(1m, line.Remaining);
            Assert.True(detail.Header.IsOpen);
        }

        Assert.Equal(Rounds * 1m, await world.QuantityAsync(product.Id, BinAreas.ReservedCode));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Products_added_while_all_that_is_left_is_delivered_are_delivered_or_left_open_never_lost()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", Rounds * 3);
        for (var round = 0; round < Rounds; round++)
        {
            var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Reservation.Header.Id;

            var statuses = await StartLine.RunAsync(2, async i =>
            {
                using var response = i == 0
                    ? await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/lines",
                        new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1)]), Ct)
                    : await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey()), Ct);
                Assert.True(response.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict or HttpStatusCode.BadRequest, response.StatusCode.ToString());
                return response.StatusCode;
            });

            var detail = await world.Admin.ReservationAsync(id);
            var line = detail.Lines[0];
            Assert.Equal(statuses[0] == HttpStatusCode.OK ? 3m : 2m, line.Reserved);
            Assert.Equal(line.Reserved, line.Delivered + line.Remaining);
            Assert.Equal(line.Remaining > 0, detail.Header.IsOpen);
        }

        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }
}
