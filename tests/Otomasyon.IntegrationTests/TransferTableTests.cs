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

    private static TransferDispatchSlip Slip(string code, Transfer transfer, Guid movement) =>
        new() { Id = Guid.CreateVersion7(), CompanyId = Company, Code = code, TransferId = transfer.Id, MovementId = movement };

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
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.sequences WHERE name = 'DispatchSlipCodes' AND is_cached = 0"));
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        Assert.Equal(("TR-000001", "SF-000001"), (await db.NextTransferCodeAsync(Ct), await db.NextDispatchSlipCodeAsync(Ct)));
    }

    [Fact]
    public async Task A_movement_has_one_dispatch_slip_and_a_slip_is_never_changed_or_deleted()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = await route.Source.BearingAsync();
        var (first, second) = (await route.Source.ReceiveAsync(product.Id, "A-01", 1), await route.Source.ReceiveAsync(product.Id, "A-01", 1));
        var transfer = Row("TR-900011");
        Assert.Null(await SaveAsync(transfer, Slip("SF-900001", transfer, first.MovementId)));

        Assert.Contains(TransferModel.SlipMovementIndex, await SaveAsync(Slip("SF-900002", transfer, first.MovementId)), StringComparison.Ordinal);
        Assert.Contains(TransferModel.SlipCodeIndex, await SaveAsync(Slip("SF-900001", transfer, second.MovementId)), StringComparison.Ordinal);
        await route.Source.InventoryAsync(async db =>
        {
            var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"UPDATE inventory.TransferDispatchSlips SET Code = 'x' WHERE TransferId = {transfer.Id}", Ct));
            var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM inventory.TransferDispatchSlips WHERE TransferId = {transfer.Id}", Ct));
            Assert.Equal((50001, 50001), (update.Number, delete.Number));
            (await db.TransferDispatchSlips.SingleAsync(s => s.TransferId == transfer.Id, Ct)).Code = "x";
            return await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        });
    }

    /// <summary>Transfers that left before the slips stay without one; once a slip is written its number is not given up again.</summary>
    [Fact]
    public async Task The_slips_come_to_transfers_that_have_left_and_go_back_only_while_none_is_written()
    {
        await using var own = new OtomasyonApiFactory();
        var route = await TransferRoute.CreateAsync(own);
        var product = await route.Source.BearingAsync();
        route = route.For(await route.OpenedAsync(new TransferProduct(product.Id, 2)));
        await route.OnTheWayAsync(product.Id, 1);

        await MigrateAsync(own, "_AddTransfers");
        Assert.Equal(0, await SlipTablesAsync());
        await MigrateAsync(own, null);
        Assert.Equal((1, 0), (await SlipTablesAsync(), await route.Source.InventoryAsync(db => db.TransferDispatchSlips.CountAsync(Ct))));

        await route.PickedAsync(product.Id, 1, receive: true);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        var refused = await Assert.ThrowsAsync<SqlException>(() => MigrateAsync(own, "_AddTransfers"));

        Assert.Equal((50005, 1), (refused.Number, await SlipTablesAsync()));

        Task<int> SlipTablesAsync() => ReportingModuleTests.ScalarAsync(own, "SELECT COUNT(*) FROM sys.tables WHERE name = 'TransferDispatchSlips'");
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

    internal static async Task MigrateAsync(OtomasyonApiFactory factory, string? ending)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(ending is null ? null : db.Database.GetMigrations().Single(m => m.EndsWith(ending, StringComparison.Ordinal)), Ct);
    }
}
