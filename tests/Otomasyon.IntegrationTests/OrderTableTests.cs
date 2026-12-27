using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>What the database itself holds the order tables to (T2-03): constraints, no defaults, a history that is only added to.</summary>
public sealed class OrderTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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
    [InlineData("UPDATE inventory.Reservations SET [Type] = 2 WHERE Id = @id", "CK_Reservations_ExpiresAt")]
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
}
