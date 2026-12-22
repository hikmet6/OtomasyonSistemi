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

        await DownAndUpAsync();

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
    public async Task The_migration_leaves_no_defaults_and_the_history_of_an_order_is_append_only()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        // A default left behind would let a later row forget what it is.
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID('inventory.Reservations')"));
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.sequences WHERE name = 'CustomerOrderCodes' AND is_cached = 0"));

        var order = new CustomerOrder
        {
            Id = Guid.NewGuid(), Type = CustomerOrderType.Order, DocumentKind = DocumentKind.CustomerOrder, CompanyId = Guid.NewGuid(), Code = "MS-900001",
            BranchId = Guid.NewGuid(), PartyId = Guid.NewGuid(),
        };
        var entry = new CustomerOrderEvent
        {
            Id = Guid.CreateVersion7(), CompanyId = order.CompanyId, OrderId = order.Id, Kind = OrderEventKind.Created, CreatedAt = DateTimeOffset.UtcNow,
        };
        db.CustomerOrders.Add(order);
        db.OrderEvents.Add(entry);
        await db.SaveChangesAsync(Ct);

        var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"UPDATE inventory.CustomerOrderEvents SET Note = 'x' WHERE Id = {entry.Id}", Ct));
        var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM inventory.CustomerOrderEvents WHERE Id = {entry.Id}", Ct));
        Assert.Equal((50001, 50001), (update.Number, delete.Number));
        entry.Note = "x";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Theory]
    [InlineData("UPDATE inventory.Reservations SET ExpiresAt = NULL WHERE Id = @id", "CK_Reservations_ExpiresAt")]
    [InlineData("UPDATE inventory.Reservations SET DocumentKind = 3 WHERE Id = @id", "CK_Reservations_DocumentKind")]
    [InlineData("INSERT INTO inventory.CustomerOrderLines (Id, OrderId, [LineNo], ProductId, Quantity, AllocatedQuantity, CreatedAt) VALUES (NEWID(), @id, 1, NEWID(), 2, 3, SYSDATETIMEOFFSET())", "CK_CustomerOrderLines_Allocated")]
    [InlineData("INSERT INTO inventory.CustomerOrderLines (Id, OrderId, [LineNo], ProductId, Quantity, AllocatedQuantity, CreatedAt) VALUES (NEWID(), @id, 1, NEWID(), NULL, 1, SYSDATETIMEOFFSET())", "CK_CustomerOrderLines_Allocated")]
    [InlineData("INSERT INTO inventory.CustomerOrderLines (Id, OrderId, [LineNo], ProductId, Quantity, AllocatedQuantity, CreatedAt) VALUES (NEWID(), @id, 1, NEWID(), -1, 0, SYSDATETIMEOFFSET())", "CK_CustomerOrderLines_")]
    [InlineData("INSERT INTO inventory.ProductAllocations (ProductId, BranchId, Quantity) VALUES (NEWID(), @id, -1)", "CK_ProductAllocations_Quantity")]
    public async Task The_tables_refuse_what_the_rules_never_write(string sql, string constraint)
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var id = Guid.NewGuid();
        db.CustomerOrders.Add(new CustomerOrder
        {
            Id = id, Type = CustomerOrderType.Reservation, DocumentKind = DocumentKind.CustomerOrder, CompanyId = Guid.NewGuid(), Code = "MS-900002",
            BranchId = Guid.NewGuid(), PartyId = Guid.NewGuid(), ExpiresAt = new DateOnly(2027, 1, 1),
        });
        await db.SaveChangesAsync(Ct);

        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(sql, [new SqlParameter("@id", id)], Ct));

        Assert.Contains(constraint, error.Message, StringComparison.Ordinal);
    }

    private static async Task<List<(Guid, decimal, DocumentKind, Guid)>> QuantsAsync(StockWorld world, Guid productId) =>
        [.. (await world.QuantsAsync(productId)).OrderBy(q => q.Id).Select(q => (q.Id, q.Quantity, q.DocumentKind, q.DocumentId))];

    /// <summary>Takes the database back to T2-02 (the views first, as ADR 0013 says) and forward again.</summary>
    private async Task DownAndUpAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        await reporting.GetService<IMigrator>().MigrateAsync(Ending(reporting, "_AddPutawayDocumentView"), Ct);
        await inventory.GetService<IMigrator>().MigrateAsync(Ending(inventory, "_AddPutaway"), Ct);
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.columns WHERE object_id = OBJECT_ID('inventory.Reservations') AND name IN ('Type', 'DocumentKind', 'RowVersion')"));
        await inventory.GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        await reporting.GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
    }

    private static string Ending(DbContext db, string name) => db.Database.GetMigrations().Single(m => m.EndsWith(name, StringComparison.Ordinal));
}
