using System.Net;
using System.Net.Http.Json;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// A reservation past its last day (issue 11): nothing happens by itself, the goods stay in Ayrılanlar and the screens
/// are warned; the day moves only forward. The clock is moved, not the data.
/// </summary>
public sealed class ReservationExpiryTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(factory.Clock.GetUtcNow(), TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    // The clock only moves forward: a session signed in on a later day makes an earlier one look stale.
    private TimeSpan start;

    /// <summary>Moves the clock and signs in again: a session does not outlive the hours it was given.</summary>
    private async Task<HttpClient> ShiftAsync(int days)
    {
        factory.Clock.Offset = start + TimeSpan.FromDays(days);
        return await factory.SignedInAsAdministratorAsync();
    }

    private async Task<(StockWorld World, Guid ProductId, ReservationOperationResult Reservation)> ReservedAsync()
    {
        start = factory.Clock.Offset;
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)));
        return (world, product.Id, reservation);
    }

    [Fact]
    public async Task A_reservation_past_its_last_day_keeps_its_goods_and_is_flagged()
    {
        var (world, productId, reservation) = await ReservedAsync();
        var id = reservation.Reservation.Header.Id;

        using var onLastDay = await ShiftAsync(7);
        var lastDay = await onLastDay.ReservationAsync(id);
        using var admin = await ShiftAsync(10);
        var expired = await admin.ReservationAsync(id);
        var list = (await admin.GetFromJsonAsync<ReservationList>($"/api/reservations?branchId={world.Branch.Id}&state=expired", Ct))!;
        var summary = (await admin.GetFromJsonAsync<ReservationSummary>($"/api/reservations/summary?branchId={world.Branch.Id}", Ct))!;
        var stock = (await admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{productId}", Ct))!;

        Assert.False(lastDay.Header.IsExpired);
        Assert.True(expired.Header.IsExpired);
        Assert.True(expired.Header.IsOpen);
        Assert.Equal(3m, expired.Lines[0].Remaining);
        Assert.Equal(id, Assert.Single(list.Items).Id);
        Assert.Equal(new ReservationSummary(1, 1), summary);
        var level = Assert.Single(stock.Levels.Branches);
        Assert.Equal((7m, 3m), (level.Available, level.Reserved));
    }

    [Fact]
    public async Task The_last_day_moves_only_forward_and_only_with_the_extend_permission()
    {
        var (world, _, reservation) = await ReservedAsync();
        var id = reservation.Reservation.Header.Id;
        using var admin = await ShiftAsync(10);
        var (_, seller) = await InventoryTestData.UserAsync(factory, admin, "uzatamaz." + Guid.NewGuid().ToString("N")[..6],
            [InventoryPermissions.ReservationsView, InventoryPermissions.ReservationsDeliver], new UserBranchAccessEntry(world.Branch.Id, BranchAccessLevel.Operate));
        using var sellerClient = seller;

        using var past = await admin.PostAsJsonAsync($"/api/reservations/{id}/extend", new ExtendReservationRequest(Today.AddDays(-1)), Ct);
        using var refused = await sellerClient.PostAsJsonAsync($"/api/reservations/{id}/extend", new ExtendReservationRequest(Today.AddDays(3)), Ct);
        using var extended = await admin.PostAsJsonAsync($"/api/reservations/{id}/extend", new ExtendReservationRequest(Today.AddDays(3), "Pazartesi gelecek"), Ct);
        var detail = (await extended.Content.ReadFromJsonAsync<ReservationDetail>(Ct))!;
        using var back = await admin.PostAsJsonAsync($"/api/reservations/{id}/extend", new ExtendReservationRequest(Today.AddDays(2)), Ct);

        Assert.Equal(("expiresAt", ReservationRules.PastMessage), await StockOperationTestData.FieldErrorAsync(past));
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extended.StatusCode);
        Assert.Equal((Today.AddDays(3), false, "Pazartesi gelecek"), (detail.Header.ExpiresAt, detail.Header.IsExpired, detail.Header.Note));
        Assert.Equal(("expiresAt", ReservationRules.ExtendMessage), await StockOperationTestData.FieldErrorAsync(back));
    }

    [Fact]
    public async Task An_expired_reservation_is_still_delivered_and_cancelled()
    {
        var (world, productId, reservation) = await ReservedAsync();
        var id = reservation.Reservation.Header.Id;
        using var admin = await ShiftAsync(12);

        using var delivered = await admin.PostAsJsonAsync(
            $"/api/reservations/{id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 1)]), Ct);
        using var cancelled = await admin.PostAsJsonAsync($"/api/reservations/{id}/cancel", new CancelReservationRequest(StockOperationTestData.NewKey()), Ct);
        var result = await StockOperationTestData.ReservationResultAsync(cancelled);

        Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        Assert.False(result.Reservation.Header.IsOpen);
        Assert.Equal((1m, 2m, 0m), (result.Reservation.Lines[0].Delivered, result.Reservation.Lines[0].Returned, result.Reservation.Lines[0].Remaining));
        Assert.Equal(9m, await world.QuantityAsync(productId, "AA01"));
    }
}
