using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;

namespace Otomasyon.IntegrationTests;

/// <summary>Ayrılanlar (issue 11): the list and its filters, the detail read from the ledger, the summary, and who sees what.</summary>
public sealed class ReservationReadTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task MoveLastDayAsync(Guid id, int days)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Reservations.Where(r => r.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(r => r.ExpiresAt, r => r.ExpiresAt.AddDays(days)), Ct);
    }

    private static async Task<ReservationList> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<ReservationList>("/api/reservations" + query, Ct))!;

    [Fact]
    public async Task The_list_filters_by_state_and_customer_and_puts_the_expired_first()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var other = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);
        async Task<ReservationListItem> OpenAsync(Guid party, decimal quantity) =>
            (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, party, new OperationLine(product.Id, quantity)))).Reservation.Header;
        var fresh = await OpenAsync(customer.Id, 1);
        var late = await OpenAsync(customer.Id, 1);
        var done = await OpenAsync(customer.Id, 2);
        var others = await OpenAsync(other.Id, 1);
        await MoveLastDayAsync(late.Id, -9);
        var document = new DocumentRef(DocumentKind.Reservation, done.Id);
        await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        var at = $"?branchId={world.Branch.Id}";

        var open = await ListAsync(world.Admin, at);
        var expired = await ListAsync(world.Admin, at + "&state=expired");
        var closed = await ListAsync(world.Admin, at + "&state=closed");
        var mine = await ListAsync(world.Admin, at + $"&state=all&partyId={customer.Id}");
        var byCode = await ListAsync(world.Admin, at + $"&state=all&q={fresh.Code.ToLowerInvariant()}");

        Assert.Equal([late.Id, fresh.Id, others.Id], open.Items.Select(i => i.Id));
        Assert.Equal(3, open.Total);
        Assert.True(open.Items[0].IsExpired);
        Assert.Equal([late.Id], expired.Items.Select(i => i.Id));
        Assert.Equal([done.Id], closed.Items.Select(i => i.Id));
        Assert.False(closed.Items[0].IsOpen);
        Assert.Equal(3, mine.Total);
        Assert.Equal(fresh.Id, Assert.Single(byCode.Items).Id);
        Assert.Equal((other.Code, other.Title), (open.Items[2].PartyCode, open.Items[2].PartyName));
    }

    [Fact]
    public async Task The_detail_reads_reserved_delivered_returned_and_what_is_left_from_the_ledger()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 6)));
        var document = new DocumentRef(DocumentKind.Reservation, opened.Reservation.Header.Id);
        await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        await world.PostedAsync(new PostingRequest(MovementKind.Unreserve,
            [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id, Document: document), To: new StockTarget(world.Bin("AA02").Id))],
            PartyId: customer.Id, Document: document));

        var detail = await world.Admin.ReservationAsync(opened.Reservation.Header.Id);

        var line = Assert.Single(detail.Lines);
        Assert.Equal((6m, 2m, 1m, 3m), (line.Reserved, line.Delivered, line.Returned, line.Remaining));
        Assert.Equal((product.InternalCode, "AA01"), (line.InternalCode, line.SuggestedReturnBinCode));
        Assert.True(detail.Header.IsOpen);
    }

    [Fact]
    public async Task A_reversal_counts_as_the_opposite_of_what_it_reverses_and_reopens_or_closes_the_document()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 4)));
        var id = opened.Reservation.Header.Id;
        var document = new DocumentRef(DocumentKind.Reservation, id);
        var delivery = await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 4, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        Assert.False((await world.Admin.ReservationAsync(id)).Header.IsOpen);

        Assert.True((await world.ReverseAsync(delivery.MovementId, "Yanlış teslim")).Succeeded);
        var reopened = await world.Admin.ReservationAsync(id);
        Assert.True(reopened.Header.IsOpen);
        Assert.Equal((4m, 0m, 4m), (reopened.Lines[0].Reserved, reopened.Lines[0].Delivered, reopened.Lines[0].Remaining));

        Assert.True((await world.ReverseAsync(opened.Operation.MovementId, "Yanlış ayırma")).Succeeded);
        var undone = await world.Admin.ReservationAsync(id);
        Assert.False(undone.Header.IsOpen);
        Assert.Equal((0m, 0m, 0m), (undone.Lines[0].Reserved, undone.Lines[0].Delivered, undone.Lines[0].Remaining));
    }

    [Fact]
    public async Task A_list_repairs_its_open_rows_and_its_page_and_leaves_other_closed_rows_to_their_own_read()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)));
        var id = opened.Reservation.Header.Id;
        var document = new DocumentRef(DocumentKind.Reservation, id);
        using (var extended = await world.Admin.PostAsJsonAsync($"/api/reservations/{id}/extend", new ExtendReservationRequest(opened.Reservation.Header.ExpiresAt.AddDays(1)), Ct))
        {
            extended.EnsureSuccessStatusCode();
        }

        // Delivered behind the endpoints' back: the open row is closed by the next list, as the system, not as the user who extended it.
        var delivery = await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        Assert.DoesNotContain(id, (await ListAsync(world.Admin, $"?branchId={world.Branch.Id}")).Items.Select(i => i.Id));
        var closedRow = await RowAsync(id);
        Assert.Equal((true, (Guid?)null), (closedRow.ClosedAt is not null, closedRow.UpdatedBy));

        // A reversal brings the goods back: an Açık list does not scan closed rows for it; reading its page reopens it.
        Assert.True((await world.ReverseAsync(delivery.MovementId, "Yanlış teslim")).Succeeded);
        Assert.DoesNotContain(id, (await ListAsync(world.Admin, $"?branchId={world.Branch.Id}")).Items.Select(i => i.Id));
        Assert.NotNull((await RowAsync(id)).ClosedAt);
        var closedPage = await ListAsync(world.Admin, $"?branchId={world.Branch.Id}&state=closed");
        Assert.True(Assert.Single(closedPage.Items, i => i.Id == id).IsOpen);
        Assert.Contains(id, (await ListAsync(world.Admin, $"?branchId={world.Branch.Id}")).Items.Select(i => i.Id));
    }

    private async Task<Reservation> RowAsync(Guid id)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Reservations.AsNoTracking().SingleAsync(r => r.Id == id, Ct);
    }

    [Fact]
    public async Task A_page_of_fifty_reservations_is_read_with_the_same_number_of_queries_as_a_page_of_five()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 100);
        for (var i = 0; i < 50; i++)
        {
            var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
            await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        }

        async Task<int> CommandsAsync(int take)
        {
            using var counter = new CommandCounter(factory, "InventoryDbContext");
            var page = await ListAsync(world.Admin, $"?branchId={world.Branch.Id}&take={take}");
            Assert.Equal(take, page.Items.Count);
            return counter.Count;
        }

        var small = await CommandsAsync(5);
        var large = await CommandsAsync(50);

        Assert.Equal(small, large);
    }

    [Fact]
    public async Task A_location_the_caller_may_not_see_is_left_out_of_the_list_and_its_detail_is_403()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var hidden = await StockWorld.CreateAsync(factory, true, "BB01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        await hidden.ReceiveAsync(product.Id, "BB01", 5);
        var seen = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        var unseen = await hidden.Admin.ReservedAsync(StockOperationTestData.Reservation(hidden, customer.Id, new OperationLine(product.Id, 1)));
        using var clerk = await world.OperatorAsync([InventoryPermissions.ReservationsView], BranchAccessLevel.View);
        using var stranger = await world.OperatorAsync([InventoryPermissions.StockView]);

        var list = await ListAsync(clerk, $"?partyId={customer.Id}");
        using var detail = await clerk.GetAsync($"/api/reservations/{unseen.Reservation.Header.Id}", Ct);
        using var other = await clerk.GetAsync($"/api/reservations?branchId={hidden.Branch.Id}", Ct);
        using var refused = await stranger.GetAsync("/api/reservations", Ct);

        Assert.Equal(seen.Reservation.Header.Id, Assert.Single(list.Items).Id);
        Assert.Equal(HttpStatusCode.Forbidden, detail.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, other.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
    }

    [Fact]
    public async Task The_summary_counts_the_open_reservations_and_the_expired_among_them()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var first = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        await MoveLastDayAsync(first.Reservation.Header.Id, -8);

        var summary = (await world.Admin.GetFromJsonAsync<ReservationSummary>($"/api/reservations/summary?branchId={world.Branch.Id}", Ct))!;

        Assert.Equal(new ReservationSummary(2, 1), summary);
    }

    [Fact]
    public async Task The_summary_never_counts_an_emptied_reservation_as_open()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 10);
        var emptied = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Reservation.Header.Id;
        await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        var document = new DocumentRef(DocumentKind.Reservation, emptied);

        // Delivered behind the endpoints' back, as when a delivery's answer was lost after its commit: 16's Bekleyen İşler
        // reads this summary, so it closes the emptied row before counting (review 11 fix round, R8).
        await world.PostedAsync(new PostingRequest(MovementKind.Deliver,
            [new PostingLine(product.Id, 2, From: new StockSource(world.Branch.Id, Document: document))], PartyId: customer.Id, Document: document));
        var summary = (await world.Admin.GetFromJsonAsync<ReservationSummary>($"/api/reservations/summary?branchId={world.Branch.Id}", Ct))!;

        Assert.Equal(new ReservationSummary(1, 0), summary);
        Assert.NotNull((await RowAsync(emptied)).ClosedAt);
    }
}
