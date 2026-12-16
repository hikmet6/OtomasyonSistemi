using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Geri al (issue 15, K10): <c>POST /api/stock/movements/{id}/reverse</c> with a reason of the reversal list, the
/// engine's Turkish answers (404, 400, 403, 409), no key needed, and a reservation's state repaired when its goods come
/// back.
/// </summary>
public sealed class MovementReversalEndpointTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_reversal_reasons_are_seeded_and_the_last_needs_a_note()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var reasons = await admin.GetFromJsonAsync<List<StockReasonInfo>>($"/api/stock/reasons?scope={StockReasonScope.Reversal}", Ct);

        Assert.Equal([("Yanlış girildi", false), ("Mükerrer kayıt", false), ("Diğer", true)], reasons!.Select(r => (r.Name, r.RequiresNote)));
    }

    [Fact]
    public async Task A_movement_is_reversed_with_its_reason_and_answers_the_reversals_id()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 5);
        var sale = await world.SellAsync(grease.Id, "AA01", 2);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var other = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Diğer");

        var reversalId = await ReversedAsync(world.Admin, sale.MovementId, new ReverseMovementRequest(wrong.Id, null));
        var withNote = await ReversedAsync(world.Admin, receipt.MovementId, new ReverseMovementRequest(other.Id, "çift okutuldu"));

        var reversal = await world.MovementAsync(reversalId);
        Assert.Equal((MovementKind.Reversal, "Yanlış girildi", (Guid?)sale.MovementId), (reversal.Kind, reversal.Reason, reversal.ReversesMovementId));
        Assert.Equal("Diğer: çift okutuldu", (await world.MovementAsync(withNote)).Reason);
        Assert.Equal(0m, await world.QuantityAsync(grease.Id, "AA01"));
        var history = await world.Admin.MovementsAsync($"?branchId={world.Branch.Id}");
        Assert.Equal(receipt.MovementId, history.Items.Single(r => r.Id == withNote).ReversesMovementId);
    }

    [Fact]
    public async Task Bad_requests_get_the_engines_words()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 5);
        await world.ReceiveAsync(grease.Id, "AA01", 3);
        await world.SellAsync(grease.Id, "AA01", 7);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var other = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Diğer");
        var waste = await world.Admin.ReasonAsync(StockReasonScope.Waste, "Kayıp");
        var reversalId = await ReversedAsync(world.Admin, (await world.ReceiveAsync(grease.Id, "AA01", 1)).MovementId, new(wrong.Id, null));

        var missing = await ReverseAsync(world.Admin, Guid.NewGuid(), new(wrong.Id, null));
        var again = await ReverseAsync(world.Admin, reversalId, new(wrong.Id, null));
        var noNote = await ReverseAsync(world.Admin, receipt.MovementId, new(other.Id, " "));
        var otherScope = await ReverseAsync(world.Admin, receipt.MovementId, new(waste.Id, null));
        var noReason = await ReverseAsync(world.Admin, receipt.MovementId, new(null, null));
        var shortOfGoods = await ReverseAsync(world.Admin, receipt.MovementId, new(wrong.Id, null));

        Assert.Equal((HttpStatusCode.NotFound, "Hareket bulunamadı."), (missing.Status, missing.Message));
        Assert.Equal((HttpStatusCode.BadRequest, "Ters hareketin tersi alınamaz; gerekiyorsa yeni bir işlem yapın."), (again.Status, again.Message));
        Assert.Equal((HttpStatusCode.BadRequest, "note", "Bu gerekçe için açıklama yazın."), (noNote.Status, noNote.Field, noNote.Message));
        Assert.Equal((HttpStatusCode.BadRequest, "reasonId"), (otherScope.Status, otherScope.Field));
        Assert.Equal((HttpStatusCode.BadRequest, "reasonId"), (noReason.Status, noReason.Field));
        Assert.Equal(HttpStatusCode.Conflict, shortOfGoods.Status);
        Assert.StartsWith("Geri alınamıyor: AA01 rafında yeterli mal yok", shortOfGoods.Message, StringComparison.Ordinal);
        Assert.Equal(1m, await world.QuantityAsync(grease.Id, "AA01"));
    }

    [Fact]
    public async Task A_second_send_is_already_reversed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 5);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Mükerrer kayıt");

        await ReversedAsync(world.Admin, receipt.MovementId, new(wrong.Id, null));
        var second = await ReverseAsync(world.Admin, receipt.MovementId, new(wrong.Id, null));

        Assert.Equal((HttpStatusCode.BadRequest, "Bu hareket zaten geri alındı."), (second.Status, second.Message));
        Assert.Equal(0m, await world.QuantityAsync(grease.Id, "AA01"));
    }

    [Fact]
    public async Task Reversing_needs_the_permission_and_Islem_access_at_the_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 5);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");
        var without = await world.OperatorAsync([InventoryPermissions.MovementsView]);
        var viewer = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.MovementsReverse], BranchAccessLevel.View);
        var worker = await world.OperatorAsync([InventoryPermissions.MovementsView, InventoryPermissions.MovementsReverse]);

        Assert.Equal(HttpStatusCode.Forbidden, (await ReverseAsync(without, receipt.MovementId, new(wrong.Id, null))).Status);
        var refused = await ReverseAsync(viewer, receipt.MovementId, new(wrong.Id, null));
        Assert.Equal(HttpStatusCode.Forbidden, refused.Status);
        Assert.False(string.IsNullOrEmpty(refused.Message));
        Assert.False((await viewer.MovementAsync(receipt.MovementId)).CanReverse);
        Assert.True((await worker.MovementAsync(receipt.MovementId)).CanReverse);
        var reversalId = await ReversedAsync(worker, receipt.MovementId, new(wrong.Id, null));
        Assert.False((await worker.MovementAsync(receipt.MovementId)).CanReverse);
        Assert.False((await worker.MovementAsync(reversalId)).CanReverse);
    }

    [Fact]
    public async Task Reversing_a_delivery_reopens_the_reservation()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(grease.Id, "AA01", 5);
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(
            world, customer.Id, new OperationLine(grease.Id, 2, FromBinId: world.Bin("AA01").Id)));
        var id = reservation.Reservation.Header.Id;
        using var deliver = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/deliver", new DeliverReservationRequest(StockOperationTestData.NewKey()), Ct);
        Assert.Equal(HttpStatusCode.OK, deliver.StatusCode);
        var delivered = (await world.Admin.MovementsAsync($"?documentKind=Reservation&documentId={id}&kind=Deliver")).Items.Single();
        Assert.NotNull(await ClosedAtAsync(id));
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");

        var reversalId = await ReversedAsync(world.Admin, delivered.Id, new(wrong.Id, null));

        Assert.Null(await ClosedAtAsync(id));
        Assert.Equal((DocumentKind.Reservation, id), ((await world.MovementAsync(reversalId)).DocumentKind, (await world.MovementAsync(reversalId)).DocumentId));
    }

    [Fact]
    public async Task An_opening_part_can_be_reversed()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var opening = await world.OpeningAsync(grease.Id, "AA01", 3);
        var wrong = await world.Admin.ReasonAsync(StockReasonScope.Reversal, "Yanlış girildi");

        await ReversedAsync(world.Admin, opening.MovementId, new(wrong.Id, null));

        Assert.Equal(0m, await world.QuantityAsync(grease.Id, "AA01"));
    }

    private static async Task<Guid> ReversedAsync(HttpClient client, Guid movementId, ReverseMovementRequest request)
    {
        using var response = await client.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", request, Ct);
        var text = await response.Content.ReadAsStringAsync(Ct);
        Assert.True(response.StatusCode == HttpStatusCode.OK, $"{(int)response.StatusCode} {text}");
        return (await response.Content.ReadFromJsonAsync<ReverseMovementResult>(Ct))!.MovementId;
    }

    private static async Task<(HttpStatusCode Status, string? Field, string? Message)> ReverseAsync(HttpClient client, Guid movementId, ReverseMovementRequest request)
    {
        using var response = await client.PostAsJsonAsync($"/api/stock/movements/{movementId}/reverse", request, Ct);
        if (response.StatusCode == HttpStatusCode.OK)
        {
            return (response.StatusCode, null, null);
        }

        var text = await response.Content.ReadAsStringAsync(Ct);
        if (string.IsNullOrEmpty(text))
        {
            return (response.StatusCode, null, null);
        }

        using var document = System.Text.Json.JsonDocument.Parse(text);
        if (document.RootElement.TryGetProperty("errors", out var errors))
        {
            var error = errors.EnumerateObject().Single();
            return (response.StatusCode, error.Name, error.Value[0].GetString());
        }

        return (response.StatusCode, null, document.RootElement.TryGetProperty("title", out var title) ? title.GetString() : null);
    }

    private async Task<DateTimeOffset?> ClosedAtAsync(Guid reservationId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Reservations.AsNoTracking()
            .Where(r => r.Id == reservationId).Select(r => r.ClosedAt).SingleAsync(Ct);
    }
}
