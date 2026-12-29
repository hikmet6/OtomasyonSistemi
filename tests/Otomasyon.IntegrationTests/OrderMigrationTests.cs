using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Reporting.Contracts;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The tables of T2-03 over a database that already has T1's reservations (K1, K2, K6): nothing of theirs is rewritten,
/// and they are delivered, taken back, extended and sent again as before.
/// </summary>
public sealed class OrderMigrationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reservations_from_before_the_migration_keep_their_code_goods_and_history_and_still_work()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);
        var openForm = StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 6)) with { Note = "Cuma gelecek" };
        var open = await world.OldReservationAsync(openForm, "AYR-000041");
        var closed = await world.OldReservationAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)), "AYR-000042");
        using (var delivered = await world.Admin.PostAsJsonAsync($"/api/orders/{closed}/deliver", new DeliverOrderRequest(StockOperationTestData.NewKey()), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, delivered.StatusCode);
        }

        var before = await world.Admin.ReservationAsync(open);
        var quantsBefore = await QuantsAsync(world, product.Id);
        var linesBefore = await world.LinesAsync(product.Id);

        await DownAndUpAsync(factory);

        // The row says what it is; code, last day, note, movements and balances are as they were, and nothing is allocated.
        var rows = await world.InventoryAsync(db => db.CustomerOrders.AsNoTracking().Where(o => o.Id == open || o.Id == closed).ToDictionaryAsync(o => o.Id, Ct));
        Assert.All(rows.Values, r => Assert.Equal((CustomerOrderType.Reservation, DocumentKind.Reservation, OrderPriority.Normal), (r.Type, r.DocumentKind, r.Priority)));
        Assert.Equal(("AYR-000041", before.Header.ExpiresAt, "Cuma gelecek", (DateTimeOffset?)null),
            (rows[open].Code, rows[open].ExpiresAt, rows[open].Note, rows[open].ClosedAt));
        Assert.Equal(("AYR-000042", true), (rows[closed].Code, rows[closed].ClosedAt is not null));
        Assert.Equal(quantsBefore, await QuantsAsync(world, product.Id));
        Assert.Equal(linesBefore.Select(l => (l.Id, l.Quantity)), (await world.LinesAsync(product.Id)).Select(l => (l.Id, l.Quantity)));
        Assert.Equal((0, 0, 0), await world.InventoryAsync(async db =>
            (await db.OrderLines.CountAsync(Ct), await db.ProductAllocations.CountAsync(a => a.Quantity > 0, Ct), await db.OrderEvents.CountAsync(Ct))));

        var after = await world.Admin.ReservationAsync(open);
        // A row version is new after a migration wrote the row; it says nothing about the document.
        Assert.Equal(before.Header with { Version = [] }, after.Header with { Version = [] });
        Assert.Equal(before.Lines, after.Lines);

        // The form that opened it, sent again: the same document and movement, not a second one.
        using (var again = await world.Admin.ReserveAsync(openForm))
        {
            var answer = await StockOperationTestData.ReservationResultAsync(again);
            Assert.Equal((HttpStatusCode.OK, open, true), (again.StatusCode, answer.Order.Header.Id, answer.Operation!.AlreadyPosted));
        }

        // Delivered, taken back and extended as before, under the kind it was written with.
        using (var deliver = await world.Admin.PostAsJsonAsync(
            $"/api/orders/{open}/deliver", new DeliverOrderRequest(StockOperationTestData.NewKey(), [new DeliverLine(product.Id, 1)]), Ct))
        {
            var answer = await StockOperationTestData.ReservationResultAsync(deliver);
            var movement = await world.MovementAsync(answer.Operation!.MovementId);
            Assert.Equal((DocumentKind.Reservation, open), (movement.DocumentKind, movement.DocumentId));
        }

        using (var add = await world.Admin.PostAsJsonAsync(
            $"/api/orders/{open}/lines", new AddOrderLinesRequest(StockOperationTestData.NewKey(), [new OperationLine(product.Id, 3)]), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, add.StatusCode);
        }

        using (var extend = await world.Admin.PostAsJsonAsync($"/api/orders/{open}/extend", new ExtendOrderRequest(before.Header.ExpiresAt!.Value.AddDays(5)), Ct))
        {
            Assert.Equal(HttpStatusCode.OK, extend.StatusCode);
        }

        using (var back = await world.Admin.PostAsJsonAsync($"/api/orders/{open}/return", new ReturnOrderRequest(StockOperationTestData.NewKey()), Ct))
        {
            var answer = await StockOperationTestData.ReservationResultAsync(back);
            Assert.Equal((false, 9m, 1m, 8m, 0m), (answer.Order.Header.IsOpen, answer.Order.Lines[0].Reserved, answer.Order.Lines[0].Delivered,
                answer.Order.Lines[0].Returned, answer.Order.Lines[0].Remaining));
        }

        await world.AssertLedgerMatchesBalancesAsync(product.Id);

        // The history still says AYR-; the first new document starts the MS- series.
        var history = await world.Admin.MovementsAsync("?document=AYR-000041");
        Assert.Equal(4, history.Items.Count);
        Assert.All(history.Items, m => Assert.Equal("Ayırma · AYR-000041", m.Document));
        var opened = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 1)));
        Assert.Equal(("MS-000001", DocumentKind.CustomerOrder), (opened.Order.Header.Code, opened.Order.Header.DocumentKind));
    }

    [Fact]
    public async Task Converted_and_cancelled_reservations_go_back_to_what_they_were_with_a_last_day()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 20);
        async Task<Guid> ConvertedAsync(string code, DateOnly? delivery)
        {
            var id = await world.OldReservationAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 3)), code);
            await world.Admin.ActedAsync(id, "convert", new ConvertOrderRequest(StockOperationTestData.NewKey(), (await world.Admin.ReservationAsync(id)).Header.Version, delivery));
            return id;
        }

        var day = OrderTestData.Today.AddDays(9);
        var (dated, undated, cancelled) = (await ConvertedAsync("AYR-000051", day), await ConvertedAsync("AYR-000052", null), await ConvertedAsync("AYR-000053", null));
        await world.Admin.ActedAsync(cancelled, "cancel", new CancelOrderRequest(StockOperationTestData.NewKey(), (await world.Admin.ReservationAsync(cancelled)).Header.Version));
        await world.Admin.ActedAsync(cancelled, "return", new ReturnOrderRequest(StockOperationTestData.NewKey()));
        var before = await QuantsAsync(world, product.Id);
        var opened = DateOnly.FromDateTime((await world.OrderRowAsync(undated)).CreatedAt.UtcDateTime);

        await DownAndUpAsync(own);

        async Task<(CustomerOrderType, DocumentKind, DateOnly?, bool)> RowAsync(Guid id)
        {
            var row = await world.OrderRowAsync(id);
            return (row.Type, row.DocumentKind, row.ExpiresAt, row.ClosedAt is null);
        }

        Assert.Equal((CustomerOrderType.Reservation, DocumentKind.Reservation, day, true), await RowAsync(dated));
        Assert.Equal((CustomerOrderType.Reservation, DocumentKind.Reservation, opened, true), await RowAsync(undated));
        Assert.Equal((CustomerOrderType.Reservation, DocumentKind.Reservation, opened, false), await RowAsync(cancelled));
        Assert.Equal(before, await QuantsAsync(world, product.Id));
        Assert.Equal(3m, (await world.Admin.ReservationAsync(dated)).Lines.Single().Remaining);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_does_not_go_back_while_the_ledger_or_a_document_uses_the_new_kind(bool order)
    {
        // T2-02 does not know the kind: the movements and the goods in Ayrılanlar would belong to nothing.
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var line = new OperationLine(product.Id, 2);
        var opened = (await world.Admin.ReservedAsync(order
            ? OrderTestData.Order(world, customer.Id, line) : StockOperationTestData.Reservation(world, customer.Id, line))).Order;

        var refused = await Assert.ThrowsAsync<SqlException>(() => DownAsync(own));
        await UpAsync(own);

        Assert.Equal(50002, refused.Number);
        Assert.Contains("MS-", refused.Message, StringComparison.Ordinal);
        var after = await world.Admin.ReservationAsync(opened.Header.Id);
        Assert.Equal(opened.Header.Version, after.Header.Version);
        Assert.Equal(opened.Header, after.Header with { Version = opened.Header.Version });
        Assert.Equal(opened.Lines, after.Lines);
        Assert.Equal(opened.History, after.History);
    }

    private static async Task<List<(Guid, decimal, DocumentKind, Guid)>> QuantsAsync(StockWorld world, Guid productId) =>
        [.. (await world.QuantsAsync(productId)).OrderBy(q => q.Id).Select(q => (q.Id, q.Quantity, q.DocumentKind, q.DocumentId))];

    /// <summary>Takes the database back to T2-02 (the views first, as ADR 0013 says) and forward again.</summary>
    private static async Task DownAndUpAsync(OtomasyonApiFactory factory)
    {
        await DownAsync(factory);
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('inventory.Reservations') AND name IN ('Type', 'DocumentKind', 'RowVersion')"));
        await UpAsync(factory);
    }

    private static async Task DownAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        // Deliveries write a slip since T2-04 and a database of before then has none, so the later migration may go down.
        await inventory.Database.ExecuteSqlRawAsync(
            "DISABLE TRIGGER ALL ON inventory.DeliveryNotes; DELETE FROM inventory.DeliveryNotes; ENABLE TRIGGER ALL ON inventory.DeliveryNotes;", Ct);
        await reporting.GetService<IMigrator>().MigrateAsync(Ending(reporting, "_AddPutawayDocumentView"), Ct);
        await inventory.GetService<IMigrator>().MigrateAsync(Ending(inventory, "_AddPutaway"), Ct);
    }

    private static async Task UpAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
    }

    private static string Ending(DbContext db, string name) => db.Database.GetMigrations().Single(m => m.EndsWith(name, StringComparison.Ordinal));
}
