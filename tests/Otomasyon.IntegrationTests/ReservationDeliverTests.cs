using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>Teslim et (issue 11): goods out of the reservation's Ayrılanlar balance to its customer, written as a sale to them.</summary>
public sealed class ReservationDeliverTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(StockWorld World, Guid ProductId, Guid CustomerId, Guid ReservationId)> ReservedAsync(decimal quantity = 3)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, quantity)));
        return (world, product.Id, customer.Id, reservation.Reservation.Header.Id);
    }

    private static Task<HttpResponseMessage> DeliverAsync(HttpClient client, Guid id, DeliverReservationRequest request) =>
        client.PostAsJsonAsync($"/api/reservations/{id}/deliver", request, Ct);

    [Fact]
    public async Task A_part_delivered_is_a_sale_to_the_customer_and_leaves_Satilabilir_alone()
    {
        var (world, productId, customerId, id) = await ReservedAsync();

        using var response = await DeliverAsync(world.Admin, id,
            new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 2, 130)], "Kapıda teslim"));
        var result = await StockOperationTestData.ReservationResultAsync(response);

        var movement = await world.MovementAsync(result.Operation.MovementId);
        Assert.Equal((MovementKind.Deliver, (Guid?)customerId, DocumentKind.Reservation, id, "Kapıda teslim"),
            (movement.Kind, movement.PartyId, movement.DocumentKind, movement.DocumentId, movement.Note));
        Assert.Equal((decimal?)130m, movement.Lines.Single().UnitPrice);
        var line = Assert.Single(result.Reservation.Lines);
        Assert.Equal((3m, 2m, 1m), (line.Reserved, line.Delivered, line.Remaining));
        Assert.True(result.Reservation.Header.IsOpen);
        var level = Assert.Single((await world.Admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{productId}", Ct))!.Levels.Branches);
        Assert.Equal((7m, 1m), (level.Available, level.Reserved));
        var last = (await world.Admin.GetFromJsonAsync<LastSalePriceResult>($"/api/stock/last-sale-price?partyId={customerId}&productId={productId}", Ct))!;
        Assert.Equal(130m, last.Price!.UnitPrice);
        await world.AssertLedgerMatchesBalancesAsync(productId);
    }

    [Fact]
    public async Task Delivering_all_that_is_left_closes_the_reservation_and_sending_it_again_writes_nothing_more()
    {
        var (world, productId, _, id) = await ReservedAsync();
        var request = new DeliverReservationRequest(StockOperationTestData.NewKey());

        using var first = await DeliverAsync(world.Admin, id, request);
        var done = await StockOperationTestData.ReservationResultAsync(first);
        using var again = await DeliverAsync(world.Admin, id, request);
        var repeated = await StockOperationTestData.ReservationResultAsync(again);
        using var late = await DeliverAsync(world.Admin, id, new DeliverReservationRequest(StockOperationTestData.NewKey()));

        Assert.False(done.Reservation.Header.IsOpen);
        Assert.Equal((3m, 0m), (done.Reservation.Lines[0].Delivered, done.Reservation.Lines[0].Remaining));
        Assert.Equal((done.Operation.MovementId, true), (repeated.Operation.MovementId, repeated.Operation.AlreadyPosted));
        Assert.Equal(("reservation", ReservationRules.ClosedMessage), await StockOperationTestData.FieldErrorAsync(late));
        Assert.Equal(7m, await world.QuantityAsync(productId, "AA01"));
        Assert.Equal(0m, await world.QuantityAsync(productId, BinAreas.ReservedCode));
    }

    [Fact]
    public async Task More_than_is_left_or_a_product_not_in_it_is_refused()
    {
        var (world, productId, _, id) = await ReservedAsync();
        var stranger = await world.BearingAsync();

        using var more = await DeliverAsync(world.Admin, id, new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 4)]));
        using var twice = await DeliverAsync(world.Admin, id,
            new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 2), new DeliverLine(productId, 2)]));
        using var other = await DeliverAsync(world.Admin, id, new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(stranger.Id, 1)]));

        Assert.Equal("lines[0].quantity", (await StockOperationTestData.FieldErrorAsync(more)).Field);
        Assert.Equal(3m, (await StockOperationTestData.ProblemAsync(more)).GetProperty("available").GetDecimal());
        Assert.Equal("lines[1].quantity", (await StockOperationTestData.FieldErrorAsync(twice)).Field);
        Assert.Equal(("lines[0].productId", ReservationService.NotInReservationMessage), await StockOperationTestData.FieldErrorAsync(other));
        Assert.Equal(3m, await world.QuantityAsync(productId, BinAreas.ReservedCode));
    }

    [Fact]
    public async Task A_price_without_the_price_permission_is_ignored_and_delivering_needs_its_permission()
    {
        var (world, productId, _, id) = await ReservedAsync();
        using var deliverer = await world.OperatorAsync([InventoryPermissions.ReservationsDeliver]);
        using var canceller = await world.OperatorAsync([InventoryPermissions.ReservationsCancel]);

        using var refused = await DeliverAsync(canceller, id, new DeliverReservationRequest(StockOperationTestData.NewKey()));
        using var response = await DeliverAsync(deliverer, id, new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 1, 99)]));
        var result = await StockOperationTestData.ReservationResultAsync(response);

        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Null((await world.MovementAsync(result.Operation.MovementId)).Lines.Single().UnitPrice);
    }
}
