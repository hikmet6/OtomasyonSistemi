using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Müşteri için ayır (issue 11, ADR 0009): the document and its Reserve movement in one flow, once per form.</summary>
public sealed class ReservationCreateTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static DateOnly Today => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, TimeZoneInfo.FindSystemTimeZoneById("Europe/Istanbul")).DateTime);

    private async Task<List<Reservation>> RowsAsync(Guid partyId)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Reservations.AsNoTracking().Where(r => r.PartyId == partyId).ToListAsync(Ct);
    }

    [Fact]
    public async Task A_reservation_takes_the_goods_out_of_Satilabilir_into_Ayrilanlar_under_the_customer()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var request = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)) with { Note = "Cuma gelecek" };

        using var response = await world.Admin.ReserveAsync(request);
        var result = await StockOperationTestData.ReservationResultAsync(response);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var header = result.Reservation.Header;
        Assert.Matches("^AYR-[0-9]{6}$", header.Code);
        Assert.Equal((customer.Id, customer.Code, world.Branch.Code, Today.AddDays(7)), (header.PartyId, header.PartyCode, header.BranchCode, header.ExpiresAt));
        Assert.Equal((true, false, 1, "Cuma gelecek"), (header.IsOpen, header.IsExpired, header.ProductCount, header.Note));
        var line = Assert.Single(result.Reservation.Lines);
        Assert.Equal((3m, 0m, 0m, 3m), (line.Reserved, line.Delivered, line.Returned, line.Remaining));
        Assert.Equal((world.Bin("AA01").Id, "AA01"), (line.SuggestedReturnBinId!.Value, line.SuggestedReturnBinCode));
        Assert.Equal(world.Piece.Name, line.BaseUnitName);

        var stock = (await world.Admin.GetFromJsonAsync<ProductStockDetail>($"/api/stock/products/{product.Id}", Ct))!;
        var level = Assert.Single(stock.Levels.Branches);
        Assert.Equal((7m, 3m), (level.Available, level.Reserved));
        var reserved = Assert.Single(stock.Rows, r => r.BinKind == BinKind.Reserved);
        Assert.Equal(new DocumentRef(DocumentKind.Reservation, header.Id), reserved.Document);
        var movement = await world.MovementAsync(result.Operation.MovementId);
        Assert.Equal((MovementKind.Reserve, (Guid?)customer.Id, "Cuma gelecek"), (movement.Kind, movement.PartyId, movement.Note));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task A_reservation_needs_a_customer_a_key_a_day_not_gone_no_price_and_an_open_Ayrilanlar()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var closed = await StockWorld.CreateAsync(factory, false, "BB01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        await closed.ReceiveAsync(product.Id, "BB01", 10);
        var request = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1));

        using var noCustomer = await world.Admin.ReserveAsync(request with { PartyId = Guid.Empty });
        using var noKey = await world.Admin.ReserveAsync(request with { IdempotencyKey = null });
        using var past = await world.Admin.ReserveAsync(request with { IdempotencyKey = StockOperationTestData.NewKey(), ExpiresAt = Today.AddDays(-1) });
        using var price = await world.Admin.ReserveAsync(request with { IdempotencyKey = StockOperationTestData.NewKey(), Lines = [new OperationLine(product.Id, 1, UnitPrice: 5)] });
        using var area = await world.Admin.ReserveAsync(StockOperationTestData.Reservation(closed, customer.Id, new OperationLine(product.Id, 1)));

        Assert.Equal(("partyId", OperationRules.CustomerRequiredMessage), await StockOperationTestData.FieldErrorAsync(noCustomer));
        Assert.Equal(("idempotencyKey", ReservationRules.KeyRequiredMessage), await StockOperationTestData.FieldErrorAsync(noKey));
        Assert.Equal(("expiresAt", ReservationRules.PastMessage), await StockOperationTestData.FieldErrorAsync(past));
        Assert.Equal("lines[0].unitPrice", (await StockOperationTestData.FieldErrorAsync(price)).Field);
        Assert.Equal(("branchId", ReservationRules.ClosedAreaMessage), await StockOperationTestData.FieldErrorAsync(area));
        Assert.Empty(await RowsAsync(customer.Id));
    }

    [Fact]
    public async Task A_last_day_past_the_default_week_needs_the_right_to_extend_and_none_runs_past_a_year()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var seller = await world.OperatorAsync([InventoryPermissions.ReservationsCreate, InventoryPermissions.StockView]);
        CreateReservationRequest Until(int days) =>
            StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)) with { ExpiresAt = Today.AddDays(days) };

        using var week = await seller.ReserveAsync(Until(ReservationRules.DefaultDays));
        using var longer = await seller.ReserveAsync(Until(ReservationRules.DefaultDays + 1));
        using var month = await world.Admin.ReserveAsync(Until(30));
        using var tooFar = await world.Admin.ReserveAsync(Until(ReservationRules.MaxDays + 1));

        Assert.Equal(HttpStatusCode.Created, week.StatusCode);
        Assert.Equal(("expiresAt", ReservationRules.LongerNeedsExtendMessage), await StockOperationTestData.FieldErrorAsync(longer));
        Assert.Equal(HttpStatusCode.Created, month.StatusCode);
        Assert.Equal(("expiresAt", ReservationRules.TooFarMessage), await StockOperationTestData.FieldErrorAsync(tooFar));

        var id = (await StockOperationTestData.ReservationResultAsync(month)).Reservation.Header.Id;
        using var extended = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{id}/extend", new ExtendReservationRequest(Today.AddDays(ReservationRules.MaxDays + 1)), Ct);
        Assert.Equal(("expiresAt", ReservationRules.TooFarMessage), await StockOperationTestData.FieldErrorAsync(extended));
        Assert.Equal(2, (await RowsAsync(customer.Id)).Count);
    }

    [Fact]
    public async Task A_posting_that_fails_leaves_no_document()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 2);

        using var response = await world.Admin.ReserveAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 5)));

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
        Assert.Equal(2m, (await StockOperationTestData.ProblemAsync(response)).GetProperty("available").GetDecimal());
        Assert.Empty(await RowsAsync(customer.Id));
        Assert.Equal(2m, await world.QuantityAsync(product.Id, "AA01"));
    }

    [Fact]
    public async Task The_same_form_sent_twice_is_one_document_with_one_movement_and_one_code()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var request = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2));

        var first = await world.Admin.ReservedAsync(request);
        using var againResponse = await world.Admin.ReserveAsync(request);
        var again = await StockOperationTestData.ReservationResultAsync(againResponse);

        Assert.Equal(HttpStatusCode.OK, againResponse.StatusCode);
        Assert.True(again.Operation.AlreadyPosted);
        Assert.Equal((first.Reservation.Header.Id, first.Reservation.Header.Code, first.Operation.MovementId),
            (again.Reservation.Header.Id, again.Reservation.Header.Code, again.Operation.MovementId));
        Assert.Single(await RowsAsync(customer.Id));
        Assert.Equal(8m, await world.QuantityAsync(product.Id, "AA01"));

        // The last day is part of the form: the same key with another day is another form (review 11, N1).
        using var otherDay = await world.Admin.ReserveAsync(request with { ExpiresAt = Today.AddDays(3) });
        Assert.Equal(HttpStatusCode.Conflict, otherDay.StatusCode);
        Assert.Equal(first.Reservation.Header.ExpiresAt, (await world.Admin.ReservationAsync(first.Reservation.Header.Id)).Header.ExpiresAt);
    }

    [Fact]
    public async Task Sixteen_forms_at_once_get_sixteen_codes_and_one_form_sent_sixteen_times_gets_one_document()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var twin = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 100);
        var same = StockOperationTestData.Reservation(world, twin.Id, new OperationLine(product.Id, 1));

        var many = await StartLine.RunAsync(16, _ => world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1))));
        var repeated = await StartLine.RunAsync(16, _ => world.Admin.ReservedAsync(same));

        Assert.Equal(16, many.Select(r => r.Reservation.Header.Code).Distinct().Count());
        Assert.Equal(16, (await RowsAsync(customer.Id)).Count);
        Assert.Single(repeated.Select(r => r.Operation.MovementId).Distinct());
        Assert.Single(await RowsAsync(twin.Id));
        Assert.Equal(83m, await world.QuantityAsync(product.Id, "AA01"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Fact]
    public async Task Products_are_added_to_an_open_reservation_only()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var first = await world.BearingAsync();
        var second = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(first.Id, "AA01", 5);
        await world.ReceiveAsync(second.Id, "AA01", 5);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(first.Id, 2)));
        var id = opened.Reservation.Header.Id;

        using var addResponse = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{id}/lines", new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(second.Id, 2)]), Ct);
        var added = await StockOperationTestData.ReservationResultAsync(addResponse);
        Assert.Equal(2, added.Reservation.Header.ProductCount);
        Assert.Equal(added.Operation.MovementId, (await world.MovementAsync(added.Operation.MovementId)).Id);

        var document = new DocumentRef(DocumentKind.Reservation, id);
        foreach (var product in new[] { first.Id, second.Id })
        {
            await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
                [new PostingLine(product, 2, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        }

        using var late = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{id}/lines", new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(first.Id, 1)]), Ct);
        using var unknown = await world.Admin.PostAsJsonAsync(
            $"/api/reservations/{Guid.NewGuid()}/lines", new AddReservationLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(first.Id, 1)]), Ct);

        Assert.Equal(("reservation", ReservationRules.ClosedMessage), await StockOperationTestData.FieldErrorAsync(late));
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
        Assert.False((await world.Admin.ReservationAsync(id)).Header.IsOpen);
        Assert.Equal(3m, await world.QuantityAsync(first.Id, "AA01"));
    }
}
