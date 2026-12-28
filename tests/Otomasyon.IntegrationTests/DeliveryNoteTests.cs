using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Identity.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Teslim fişi (T2-04, K13..K15): every delivery and every counter sale has exactly one numbered slip, the same form sent
/// again answers with the same number, a reversal cancels it without touching it, and the slip reads its lines and its
/// price from the ledger.
/// </summary>
public sealed class DeliveryNoteTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private const string Sales = "/stock/sales";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private async Task<(StockWorld World, Guid ProductId, Guid CustomerId)> StockedAsync(decimal quantity = 20)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", quantity);
        return (world, product.Id, customer.Id);
    }

    private static StockOperationRequest Sale(StockWorld world, Guid customerId, params OperationLine[] lines) =>
        new(StockOperationTestData.NewKey(), lines, world.Branch.Id, customerId);

    private static Task<List<DeliveryNote>> NotesAsync(StockWorld world) =>
        world.InventoryAsync(db => db.DeliveryNotes.AsNoTracking().Where(n => n.BranchId == world.Branch.Id).OrderBy(n => n.Code).ToListAsync(Ct));

    private static async Task<DeliveryNoteDetail> NoteAsync(HttpClient client, Guid id) =>
        (await client.GetFromJsonAsync<DeliveryNoteDetail>($"/api/delivery-notes/{id}", Ct))!;

    private static async Task<DeliveryNoteList> ListAsync(HttpClient client, string query) =>
        (await client.GetFromJsonAsync<DeliveryNoteList>($"/api/delivery-notes?{query}", Ct))!;

    /// <summary>B-10: a number is drawn when nothing can refuse any more, so what is refused leaves no gap in the slips or the orders.</summary>
    [Fact]
    public async Task What_is_refused_uses_up_no_number()
    {
        var (world, productId, customerId) = await StockedAsync();
        var order = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customerId, new OperationLine(productId, 15)))).Order; // 5 are free
        var first = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)));
        var passive = await world.BearingAsync();
        var card = (await world.Admin.GetFromJsonAsync<ProductSummary>($"/api/products/{passive.Id}", Ct))!;
        using (var closed = await world.Admin.PutAsJsonAsync($"/api/products/{passive.Id}", new SaveProductRequest(
            card.CategoryId, null, card.BrandId, card.Designation, card.Name, card.UnitId, IsActive: false, RowVersion: card.RowVersion), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, closed.StatusCode);
        }

        using var sale = await world.Admin.OperateAsync(Sales, Sale(world, customerId, new OperationLine(productId, 9)));
        using var reservation = await world.Admin.ReserveAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 9)));
        using var ordered = await world.Admin.ReserveAsync(OrderTestData.Order(world, customerId, new OperationLine(passive.Id, 1)));
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict, HttpStatusCode.BadRequest), (sale.StatusCode, reservation.StatusCode, ordered.StatusCode));

        var second = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)));
        var reserved = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 1)))).Order;
        Assert.Equal(1, Number(second.DeliveryNoteCode!) - Number(first.DeliveryNoteCode!));
        Assert.Equal(1, Number(reserved.Header.Code) - Number(order.Header.Code));

        static int Number(string code) => int.Parse(code[3..], System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public async Task A_counter_sale_gets_a_numbered_slip_with_who_took_the_goods()
    {
        var (world, productId, customerId) = await StockedAsync();

        var result = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 2)) with { ReceivedBy = "  Ahmet Usta " });

        Assert.Matches("^TF-[0-9]{6}$", result.DeliveryNoteCode);
        var note = Assert.Single(await NotesAsync(world));
        Assert.Equal(
            (result.DeliveryNoteId, result.DeliveryNoteCode, (Guid?)null, result.MovementId, customerId, "Ahmet Usta"),
            ((Guid?)note.Id, note.Code, note.OrderId, note.MovementId, note.PartyId, note.ReceivedBy));
        var detail = await NoteAsync(world.Admin, note.Id);
        Assert.Equal((note.Code, world.Branch.Code, "Ahmet Usta", false, (string?)null),
            (detail.Header.Code, detail.Header.BranchCode, detail.Header.ReceivedBy, detail.Header.IsCancelled, detail.Header.OrderCode));
        Assert.Equal((2m, false), (Assert.Single(detail.Lines).Quantity, detail.Lines[0].HasMixedPrices));
        Assert.False(string.IsNullOrEmpty(detail.Header.CreatedByName));
        using var scope = factory.Services.CreateScope();
        Assert.Equal(await scope.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetCompanyNameAsync(Ct), detail.CompanyName);
        Assert.NotEmpty(detail.CompanyName);
    }

    [Fact]
    public async Task The_same_sale_sent_again_or_twice_at_once_answers_with_the_same_slip()
    {
        var (world, productId, customerId) = await StockedAsync();
        var form = Sale(world, customerId, new OperationLine(productId, 1)) with { ReceivedBy = "Ayşe" };

        var answers = await StartLine.RunAsync(4, _ => world.Admin.OperatedAsync(Sales, form));
        var late = await world.Admin.OperatedAsync(Sales, form);
        using var other = await world.Admin.OperateAsync(Sales, form with { ReceivedBy = "Fatma" });
        using var none = await world.Admin.OperateAsync(Sales, form with { ReceivedBy = null });

        var note = Assert.Single(await NotesAsync(world));
        Assert.All([.. answers, late], a => Assert.Equal((note.MovementId, (Guid?)note.Id, note.Code), (a.MovementId, a.DeliveryNoteId, a.DeliveryNoteCode)));
        Assert.True(late.AlreadyPosted);
        Assert.Equal((HttpStatusCode.Conflict, HttpStatusCode.Conflict), (other.StatusCode, none.StatusCode));
        Assert.Equal(19m, await world.QuantityAsync(productId, "AA01"));
    }

    [Fact]
    public async Task The_receiver_is_optional_bounded_and_only_written_on_a_sale()
    {
        var (world, productId, customerId) = await StockedAsync();

        var without = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)) with { ReceivedBy = "   " });
        using var longName = await world.Admin.OperateAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)) with { ReceivedBy = new string('a', 101) });
        using var internalUse = await world.Admin.OperateAsync("/stock/internal-use",
            new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(productId, 1)], world.Branch.Id) { ReceivedBy = "Ahmet" });

        Assert.Null(Assert.Single(await NotesAsync(world)).ReceivedBy);
        Assert.NotNull(without.DeliveryNoteCode);
        Assert.Equal("receivedBy", (await StockOperationTestData.FieldErrorAsync(longName)).Field);
        Assert.Equal(("receivedBy", DeliveryNoteRules.NotASaleMessage), await StockOperationTestData.FieldErrorAsync(internalUse));
    }

    [Fact]
    public async Task An_internal_use_and_a_refused_sale_leave_no_slip()
    {
        var (world, productId, customerId) = await StockedAsync();

        var used = await world.Admin.OperatedAsync("/stock/internal-use",
            new StockOperationRequest(StockOperationTestData.NewKey(), [new OperationLine(productId, 1)], world.Branch.Id));
        using var refused = await world.Admin.OperateAsync(Sales, Sale(world, customerId, new OperationLine(productId, 999)));

        Assert.Equal((null, null), (used.DeliveryNoteId, used.DeliveryNoteCode));
        Assert.Equal(HttpStatusCode.Conflict, refused.StatusCode);
        Assert.Empty(await NotesAsync(world));
    }

    [Fact]
    public async Task Each_delivery_of_a_reservation_has_its_own_slip_and_the_document_lists_them()
    {
        var (world, productId, customerId) = await StockedAsync();
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 5)))).Order.Header;
        var first = new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(productId, 2)]);
        var rest = new DeliverOrderRequest(StockOperationTestData.NewKey()) { ReceivedBy = "Mehmet" };

        var part = await world.Admin.ActedAsync(order.Id, "deliver", first);
        var done = await world.Admin.ActedAsync(order.Id, "deliver", rest);
        var again = await world.Admin.ActedAsync(order.Id, "deliver", rest);
        using var renamed = await world.Admin.OrderActionAsync(order.Id, "deliver", rest with { ReceivedBy = "Ali" });
        using var longName = await world.Admin.OrderActionAsync(order.Id, "deliver", rest with { IdempotencyKey = StockOperationTestData.NewKey(), ReceivedBy = new string('a', 101) });

        var notes = await NotesAsync(world);
        Assert.Equal([part.Operation!.DeliveryNoteCode, done.Operation!.DeliveryNoteCode], notes.Select(n => (string?)n.Code));
        Assert.All(notes, n => Assert.Equal((order.Id, customerId), (n.OrderId!.Value, n.PartyId)));
        Assert.Equal([null, "Mehmet"], notes.Select(n => n.ReceivedBy));
        Assert.Equal((true, done.Operation.DeliveryNoteCode), (again.Operation!.AlreadyPosted, again.Operation.DeliveryNoteCode));
        Assert.Equal(HttpStatusCode.Conflict, renamed.StatusCode);
        Assert.False(longName.IsSuccessStatusCode);
        Assert.Equal(notes.Select(n => n.Code).Reverse(), done.Order.DeliveryNotes.Select(n => n.Code));
        Assert.Equal(order.Code, done.Order.DeliveryNotes[0].OrderCode);
    }

    [Fact]
    public async Task A_document_from_before_customer_orders_gets_a_slip_when_it_is_delivered()
    {
        var (world, productId, customerId) = await StockedAsync();
        var id = await world.OldReservationAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 2)), "AYR-900001");

        var delivered = await world.Admin.ActedAsync(id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()));

        var detail = await NoteAsync(world.Admin, delivered.Operation!.DeliveryNoteId!.Value);
        Assert.Equal(("AYR-900001", (Guid?)id), (detail.Header.OrderCode, detail.Header.OrderId));
    }

    [Fact]
    public async Task A_reversed_sale_or_delivery_cancels_its_slip_and_selling_again_writes_a_new_one()
    {
        var (world, productId, customerId) = await StockedAsync();
        var sold = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 2)));
        var reason = (await world.Admin.GetFromJsonAsync<List<StockReasonInfo>>("/api/stock/reasons?scope=Reversal", Ct))!.First(r => !r.RequiresNote);

        using var reversed = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{sold.MovementId}/reverse", new ReverseMovementRequest(reason.Id, null), Ct);
        var next = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 2)));
        var list = await ListAsync(world.Admin, $"branchId={world.Branch.Id}");
        var detail = await NoteAsync(world.Admin, sold.DeliveryNoteId!.Value);

        Assert.Equal(HttpStatusCode.OK, reversed.StatusCode);
        Assert.Equal([(next.DeliveryNoteCode, false), (sold.DeliveryNoteCode, true)], list.Items.Select(i => ((string?)i.Code, i.IsCancelled)));
        Assert.NotEqual(sold.DeliveryNoteCode, next.DeliveryNoteCode);
        Assert.NotNull(detail.CancelledAt);
        Assert.Equal(2m, Assert.Single(detail.Lines).Quantity);
    }

    [Fact]
    public async Task The_lines_of_a_slip_add_up_the_batches_and_show_the_price_only_to_who_may_see_it()
    {
        var (world, productId, customerId) = await StockedAsync(quantity: 3);
        await world.ReceiveAsync(productId, "AA02", 4, IstanbulDate.Today(TimeProvider.System).AddDays(-3));
        var other = await world.BearingAsync();
        await world.ReceiveAsync(other.Id, "AA01", 5);
        var sold = await world.Admin.OperatedAsync(Sales, Sale(world, customerId,
            new OperationLine(productId, 6, UnitPrice: 125.5m), new OperationLine(other.Id, 1, UnitPrice: 10), new OperationLine(other.Id, 1, UnitPrice: 12)));
        using var seller = await world.OperatorAsync([DeliveryNotePermissions.View]);

        var priced = await NoteAsync(world.Admin, sold.DeliveryNoteId!.Value);
        var blind = await NoteAsync(seller, sold.DeliveryNoteId!.Value);

        Assert.True(sold.Lines.Count(l => l.ProductId == productId) > 1);
        Assert.Equal([(productId, 6m, (decimal?)125.5m, false), (other.Id, 2m, null, true)],
            priced.Lines.Select(l => (l.ProductId, l.Quantity, l.UnitPrice, l.HasMixedPrices)));
        Assert.Equal("TRY", priced.Lines[0].Currency);
        Assert.All(blind.Lines, l => Assert.Equal((null, null, null, false), (l.UnitPrice, l.Currency, l.Rate, l.HasMixedPrices)));
        Assert.Equal(2, priced.Header.ProductCount);
    }

    [Fact]
    public async Task The_list_is_filtered_by_source_customer_document_code_and_day()
    {
        var (world, productId, customerId) = await StockedAsync();
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 1)))).Order.Header;
        var delivered = (await world.Admin.ActedAsync(order.Id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()))).Operation!;
        var second = await world.Admin.CreatePartyAsync(isSupplier: false);
        var sold = await world.Admin.OperatedAsync(Sales, Sale(world, second.Id, new OperationLine(productId, 1)) with { ReceivedBy = "Zeki" });
        var here = $"branchId={world.Branch.Id}";
        var today = IstanbulDate.Today(TimeProvider.System);

        async Task<string?[]> Codes(string query) => [.. (await ListAsync(world.Admin, $"{here}&{query}")).Items.Select(i => (string?)i.Code)];

        Assert.Equal([sold.DeliveryNoteCode, delivered.DeliveryNoteCode], await Codes(string.Empty));
        Assert.Equal([delivered.DeliveryNoteCode], await Codes("source=order"));
        Assert.Equal([sold.DeliveryNoteCode], await Codes("source=counter"));
        Assert.Equal([sold.DeliveryNoteCode], await Codes($"partyId={second.Id}"));
        Assert.Equal([delivered.DeliveryNoteCode], await Codes($"orderId={order.Id}"));
        Assert.Equal([delivered.DeliveryNoteCode], await Codes($"q={order.Code}"));
        Assert.Equal([sold.DeliveryNoteCode], await Codes("q=zeki"));
        Assert.Equal([sold.DeliveryNoteCode], await Codes($"q={sold.DeliveryNoteCode![3..]}"));
        Assert.Equal([delivered.DeliveryNoteCode], await Codes("skip=1&take=1"));
        Assert.Equal(2, (await Codes($"from={today:yyyy-MM-dd}&to={today:yyyy-MM-dd}")).Length);
        Assert.Empty(await Codes($"to={today.AddDays(-1):yyyy-MM-dd}"));
        foreach (var wrong in new[] { "source=x", "take=0", "take=201", "skip=-1", $"from={today:yyyy-MM-dd}&to={today.AddDays(-1):yyyy-MM-dd}" })
        {
            using var refused = await world.Admin.GetAsync($"/api/delivery-notes?{here}&{wrong}", Ct);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        }
    }

    /// <summary>A day no slip can have is refused on its box, as in the count reports; it used to be a server error.</summary>
    [Theory]
    [InlineData("from")]
    [InlineData("to")]
    public async Task A_date_out_of_range_is_refused_on_its_field(string field)
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        foreach (var day in new[] { "0001-01-01", "1999-12-31", "2101-01-01", "9999-12-31" })
        {
            using var refused = await admin.GetAsync($"/api/delivery-notes?{field}={day}", Ct);
            Assert.True(refused.StatusCode == HttpStatusCode.BadRequest, $"{field}={day}: {refused.StatusCode}");
            Assert.Equal((field, "Tarih 01.01.2000 ile 31.12.2100 arasında olmalı."), await StockOperationTestData.FieldErrorAsync(refused));
        }

        using var edges = await admin.GetAsync("/api/delivery-notes?from=2000-01-01&to=2100-12-31", Ct);
        Assert.Equal(HttpStatusCode.OK, edges.StatusCode);
    }

    [Fact]
    public async Task Slips_need_their_permission_and_sight_of_the_location()
    {
        var (world, productId, customerId) = await StockedAsync();
        var elsewhere = await StockWorld.CreateAsync(factory, world.Admin, true, "AA01");
        var sold = await world.Admin.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)));
        using var viewer = await world.OperatorAsync([DeliveryNotePermissions.View], BranchAccessLevel.View);
        using var stranger = await elsewhere.OperatorAsync([DeliveryNotePermissions.View]);
        using var without = await world.OperatorAsync([InventoryPermissions.StockExitSell, InventoryPermissions.ReservationsView]);
        var url = $"/api/delivery-notes/{sold.DeliveryNoteId}";

        using var seen = await viewer.GetAsync(url, Ct);
        using var hidden = await stranger.GetAsync(url, Ct);
        using var refused = await without.GetAsync(url, Ct);
        using var list = await without.GetAsync("/api/delivery-notes", Ct);
        using var foreignList = await stranger.GetAsync($"/api/delivery-notes?branchId={world.Branch.Id}", Ct);
        using var missing = await world.Admin.GetAsync($"/api/delivery-notes/{Guid.NewGuid()}", Ct);

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.Forbidden, HttpStatusCode.NotFound),
            (seen.StatusCode, hidden.StatusCode, refused.StatusCode, list.StatusCode, foreignList.StatusCode, missing.StatusCode));
        Assert.Empty((await ListAsync(stranger, string.Empty)).Items);
        // The seller still learns the number of the slip it wrote.
        Assert.NotNull((await without.OperatedAsync(Sales, Sale(world, customerId, new OperationLine(productId, 1)))).DeliveryNoteCode);
    }

    [Fact]
    public async Task An_order_names_its_slips_only_to_who_may_see_slips()
    {
        var (world, productId, customerId) = await StockedAsync();
        var order = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customerId, new OperationLine(productId, 1)))).Order.Header;
        await world.Admin.ActedAsync(order.Id, "deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()));
        using var reader = await world.OperatorAsync([InventoryPermissions.ReservationsView]);

        Assert.Single((await world.Admin.ReservationAsync(order.Id)).DeliveryNotes);
        Assert.Empty((await reader.ReservationAsync(order.Id)).DeliveryNotes);
    }
}
