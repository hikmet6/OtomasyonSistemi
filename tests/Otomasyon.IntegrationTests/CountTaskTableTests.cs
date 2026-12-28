using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the database itself holds the tables of T2-05 to (K1): one open task per shelf, one live mark per line and task;
/// and the migration, which only adds and drops the two tables.
/// </summary>
public sealed class CountTaskTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static CountTask TaskOn(Guid bin, CountTaskCloseKind? closed = null) => new()
    {
        Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), BranchId = Guid.NewGuid(), BinId = bin, CreatedAt = DateTimeOffset.UtcNow,
        CloseKind = closed, ClosedAt = closed is null ? null : DateTimeOffset.UtcNow,
    };

    private static ShelfMiss MissOf(CountTask task, PickListDetail list, bool withdrawn) => new()
    {
        Id = Guid.CreateVersion7(), CompanyId = task.CompanyId, TaskId = task.Id, PickListId = list.Header.Id, LineId = list.Lines[0].Id, BinId = task.BinId,
        ProductId = list.Lines[0].ProductId, ConditionId = list.Lines[0].ConditionId, MissingQuantity = 2, SystemQuantity = 5, CreatedAt = DateTimeOffset.UtcNow,
        WithdrawnAt = withdrawn ? DateTimeOffset.UtcNow : null,
    };

    private static async Task<string> RefusedAsync(StockWorld world, object row) => await world.InventoryAsync(async db =>
    {
        db.Add(row);
        return (await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct))).InnerException!.Message;
    });

    [Fact]
    public async Task A_shelf_has_one_open_task_and_as_many_closed_ones_as_it_had()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        await world.InventoryAsync(async db =>
        {
            db.AddRange(
                TaskOn(world.Bin("AA01").Id, CountTaskCloseKind.Counted), TaskOn(world.Bin("AA01").Id, CountTaskCloseKind.Withdrawn),
                TaskOn(world.Bin("AA01").Id), TaskOn(world.Bin("AA02").Id));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains(CountTaskModel.OpenBinIndex, await RefusedAsync(world, TaskOn(world.Bin("AA01").Id)), StringComparison.Ordinal);
        Assert.Contains("FK_CountTasks_Bins_BinId", await RefusedAsync(world, TaskOn(Guid.NewGuid())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_line_has_one_live_mark_in_a_task_and_a_withdrawn_one_does_not_count()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var list = await world.Admin.PickListOpenedAsync((await world.OrderedAsync((product.Id, 2))).Header.Id);
        var line = list.Lines.Single();
        var task = TaskOn(world.Bin("AA01").Id);
        ShelfMiss Miss(bool withdrawn) => MissOf(task, list, withdrawn);
        await world.InventoryAsync(async db =>
        {
            db.AddRange(task, Miss(true), Miss(true), Miss(false));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains(CountTaskModel.LiveMissIndex, await RefusedAsync(world, Miss(false)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_migration_adds_and_drops_two_tables_and_leaves_open_lists_alone()
    {
        await using var own = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(own, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var list = await world.Admin.PickListOpenedAsync((await world.OrderedAsync((product.Id, 2))).Header.Id);
        var task = TaskOn(world.Bin("AA01").Id);
        await world.InventoryAsync(async db =>
        {
            db.AddRange(task, MissOf(task, list, withdrawn: false));
            return await db.SaveChangesAsync(Ct);
        });

        await MigrateAsync(own, "_AddPickingAndDelivery");
        Assert.Equal(0, await TablesAsync(own));
        await MigrateAsync(own, null);

        Assert.Equal(2, await TablesAsync(own));
        Assert.Equal(0, await world.InventoryAsync(db => db.CountTasks.CountAsync(Ct)));
        var after = await world.Admin.PickListAsync(list.Header.Id);
        Assert.Equal((true, 2m), (after.Header.IsOpen, after.Lines.Single().Remaining));
    }

    private static Task<int> TablesAsync(OtomasyonApiFactory factory) =>
        ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.tables WHERE name IN ('CountTasks', 'ShelfMisses')");

    private static async Task MigrateAsync(OtomasyonApiFactory factory, string? ending)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        await db.GetService<IMigrator>().MigrateAsync(ending is null ? null : db.Database.GetMigrations().Single(m => m.EndsWith(ending, StringComparison.Ordinal)), Ct);
    }
}
