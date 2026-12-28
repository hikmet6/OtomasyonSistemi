using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the database itself holds the tables of T2-06 to (K5), the numbers that are stored, and the migration: it leaves the
/// ledger as it was, and goes back only while nothing was written that the version before does not know.
/// </summary>
public sealed class TransferTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static readonly Guid Company = Guid.NewGuid();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Transfer Row(string code, Guid? source = null, Guid? target = null) => new()
    {
        Id = Guid.CreateVersion7(), CompanyId = Company, Code = code, SourceBranchId = source ?? Guid.NewGuid(), TargetBranchId = target ?? Guid.NewGuid(),
        Status = TransferStatus.Preparing,
    };

    private static TransferLine Line(Transfer transfer, Guid product, int no = 1, decimal quantity = 1) =>
        new() { Id = Guid.CreateVersion7(), TransferId = transfer.Id, LineNo = no, ProductId = product, Quantity = quantity };

    private async Task<string?> SaveAsync(params object[] rows)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        db.AddRange(rows);
        try
        {
            await db.SaveChangesAsync(Ct);
            return null;
        }
        catch (DbUpdateException exception)
        {
            return exception.InnerException!.Message;
        }
    }

    [Fact]
    public async Task A_transfer_goes_to_another_location_under_its_own_code_with_one_line_per_product()
    {
        var (first, product, here) = (Row("TR-900001"), Guid.NewGuid(), Guid.NewGuid());
        Assert.Null(await SaveAsync(first, Line(first, product), Line(first, Guid.NewGuid(), 2)));

        Assert.Contains("CK_Transfers_Branches", await SaveAsync(Row("TR-900002", here, here)), StringComparison.Ordinal);
        Assert.Contains(TransferModel.CodeIndex, await SaveAsync(Row("TR-900001")), StringComparison.Ordinal);
        Assert.Contains(TransferModel.LineProductIndex, await SaveAsync(Line(first, product, 3)), StringComparison.Ordinal);
        Assert.Contains("CK_TransferLines_Quantity", await SaveAsync(Line(first, Guid.NewGuid(), 3, 0)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_numbers_are_the_ones_agreed_and_the_codes_leave_no_gap_at_a_restart()
    {
        Assert.Equal(
            [("Preparing", 1), ("OnTheWay", 2), ("Received", 3), ("Cancelled", 4)],
            Enum.GetValues<TransferStatus>().Select(s => (s.ToString(), (int)s)));
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.sequences WHERE name = 'TransferCodes' AND is_cached = 0"));
        await using var scope = factory.Services.CreateAsyncScope();
        Assert.Equal("TR-000001", await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().NextTransferCodeAsync(Ct));
    }

    [Fact]
    public async Task The_other_location_of_a_movement_has_its_own_index()
    {
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory,
            $"SELECT COUNT(*) FROM sys.indexes WHERE name = '{InventoryDbContext.MovementTargetBranchIndex}' AND filter_definition = '([ToBranchId] IS NOT NULL)'"));
    }

    [Fact]
    public async Task The_migration_leaves_the_ledger_alone_and_goes_back_while_there_is_no_transfer()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "A-01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "A-01", 5);

        await MigrateAsync(own, "_AddCountTasks");
        Assert.Equal(0, await TablesAsync(own));
        await MigrateAsync(own, null);

        Assert.Equal(2, await TablesAsync(own));
        Assert.Null((await world.InventoryAsync(db => db.StockMovements.AsNoTracking().SingleAsync(Ct))).ToBranchId);
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task It_does_not_go_back_once_a_transfer_or_a_movement_of_one_was_written(bool movement)
    {
        await using var own = new OtomasyonApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        if (movement)
        {
            await route.OnTheWayAsync((await route.Source.BearingAsync()).Id, 1);
        }
        else
        {
            await route.Source.InventoryAsync(db =>
            {
                db.Add(Row("TR-900001"));
                return db.SaveChangesAsync(Ct);
            });
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(own, "_AddCountTasks"));

        Assert.Equal(50004, refused.Number);
        Assert.Equal(2, await TablesAsync(own));
    }

    private static Task<int> TablesAsync(OtomasyonApiFactory factory) =>
        ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.tables WHERE name IN ('Transfers', 'TransferLines')");

    private static async Task MigrateAsync(OtomasyonApiFactory factory, string? ending)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(ending is null ? null : db.Database.GetMigrations().Single(m => m.EndsWith(ending, StringComparison.Ordinal)), Ct);
    }
}
