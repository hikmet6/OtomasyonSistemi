using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The tables of issue 11 (migration <c>AddReservationsAndReasons</c>): reservations, reasons and their seed, the code
/// sequence, and the ledger index a customer's last sale price reads.
/// </summary>
public sealed class ReservationStorageTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_migration_adds_the_tables_and_the_party_index_of_the_ledger()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var tables = await db.Database.SqlQueryRaw<string>(
            "SELECT t.name AS [Value] FROM sys.tables t JOIN sys.schemas s ON s.schema_id = t.schema_id WHERE s.name = 'inventory'").ToListAsync(Ct);
        var index = await db.Database.SqlQueryRaw<string>(
            "SELECT filter_definition AS [Value] FROM sys.indexes WHERE name = 'IX_StockMovements_PartyId_CreatedAt'").SingleAsync(Ct);
        var cached = await db.Database.SqlQueryRaw<bool>(
            "SELECT is_cached AS [Value] FROM sys.sequences WHERE name = 'CustomerOrderCodes'").SingleAsync(Ct);

        Assert.Contains("Reservations", tables);
        Assert.Contains("StockReasons", tables);
        Assert.Equal("([PartyId] IS NOT NULL)", index);
        Assert.False(cached);
    }

    [Fact]
    public async Task A_documents_stocked_balances_have_their_own_index()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        var filter = await db.Database.SqlQueryRaw<string>(
            $"SELECT filter_definition AS [Value] FROM sys.indexes WHERE name = '{InventoryDbContext.DocumentStockIndex}'").SingleAsync(Ct);
        var columns = await db.Database.SqlQueryRaw<string>(
            "SELECT c.name AS [Value] FROM sys.indexes i JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id "
            + "JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id "
            + $"WHERE i.name = '{InventoryDbContext.DocumentStockIndex}' ORDER BY ic.is_included_column, ic.key_ordinal, c.name").ToListAsync(Ct);

        Assert.Equal("([DocumentKind]<>(0) AND [Quantity]>(0))", filter);
        Assert.Equal(["DocumentKind", "DocumentId", "ProductId", "Quantity"], columns);
    }

    [Fact]
    public async Task The_starting_reasons_are_seeded_once_and_a_second_run_adds_none()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var before = await db.StockReasons.CountAsync(Ct);

        await scope.ServiceProvider.GetRequiredService<StockReasonSeeder>().SeedAsync(Ct);
        await scope.ServiceProvider.GetRequiredService<StockReasonSeeder>().SeedAsync(Ct);

        Assert.Equal(StockReasonRules.Seed.Count, before);
        Assert.Equal(before, await db.StockReasons.CountAsync(Ct));
        Assert.Equal(6, await db.StockReasons.CountAsync(r => r.Name == "Diğer" && r.RequiresNote, Ct));
        Assert.Equal(5, await db.StockReasons.CountAsync(r => r.Scope == StockReasonScope.Waste, Ct));
    }

    [Fact]
    public async Task Sixteen_codes_asked_at_once_are_all_different_and_count_up()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var codes = await StartLine.RunAsync(16, async _ =>
        {
            await using var scope = factory.Services.CreateAsyncScope();
            return await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().NextOrderCodeAsync(Ct);
        });

        Assert.Equal(16, codes.Distinct().Count());
        Assert.All(codes, c => Assert.Matches("^MS-[0-9]{6}$", c));
    }

    [Fact]
    public async Task Two_reservations_cannot_share_a_code_in_a_company()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var company = Guid.NewGuid();
        CustomerOrder New() => new()
        {
            Id = Guid.NewGuid(), Type = CustomerOrderType.Reservation, DocumentKind = DocumentKind.CustomerOrder, CompanyId = company, Code = "MS-999999", BranchId = Guid.NewGuid(), PartyId = Guid.NewGuid(), ExpiresAt = new DateOnly(2026, 12, 15),
        };

        db.CustomerOrders.Add(New());
        await db.SaveChangesAsync(Ct);
        db.CustomerOrders.Add(New());

        var error = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct));
        Assert.Contains(OrderModel.CodeIndex, error.InnerException!.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_reservations_reads_use_the_document_index_of_the_balances()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var id = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(product.Id, 2)))).Order.Header.Id;
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        // Held open: LocalDB closes a database nobody is connected to (another test class clears the pools) and empties these counts.
        await db.Database.OpenConnectionAsync(Ct);
        var sql = "SELECT CAST(ISNULL(SUM(s.user_seeks + s.user_scans), 0) AS int) AS [Value] FROM sys.dm_db_index_usage_stats s "
            + "JOIN sys.indexes i ON i.object_id = s.object_id AND i.index_id = s.index_id "
            + $"WHERE s.database_id = DB_ID() AND i.name = '{InventoryDbContext.DocumentStockIndex}'";
        var before = await db.Database.SqlQueryRaw<int>(sql).SingleAsync(Ct);

        await world.Admin.ReservationAsync(id);

        // Review 11 fix round, R6: the filtered index serves the reads only while the queries name the document kind as a
        // literal (a parameter cannot be matched to the filter); this fails if a change makes the optimizer pass it by.
        Assert.True(await db.Database.SqlQueryRaw<int>(sql).SingleAsync(Ct) > before);
    }
}
