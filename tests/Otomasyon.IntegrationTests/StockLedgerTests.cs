using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The stock tables themselves (issue 10, ADR 0007): the storage condition seed, a balance that can never go below zero,
/// and a ledger nobody can change or delete, neither through the context nor by hand.
/// </summary>
public sealed class StockLedgerTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_seed_writes_the_seven_conditions_once()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();

        await scope.ServiceProvider.GetRequiredService<StorageConditionSeeder>().SeedAsync(Ct);
        await scope.ServiceProvider.GetRequiredService<StorageConditionSeeder>().SeedAsync(Ct);
        var conditions = await db.StorageConditions.AsNoTracking().OrderBy(c => c.Priority).ThenBy(c => c.IsUnspecified).ToListAsync(Ct);

        Assert.Equal(StorageConditionRules.Seed.Select(s => s.Name), conditions.Select(c => c.Name));
        Assert.Equal("Kutulu", Assert.Single(conditions, c => c.IsDefault).Name);
        Assert.Equal("Belirtilmemiş", Assert.Single(conditions, c => c.IsUnspecified).Name);
        Assert.All(conditions, c => Assert.True(c.IsActive));
    }

    [Fact]
    public async Task A_balance_cannot_go_below_zero_even_by_hand()
    {
        var (db, scope, quant) = await QuantAsync();
        await using var _ = scope;

        var error = await Assert.ThrowsAsync<SqlException>(() =>
            db.Database.ExecuteSqlAsync($"UPDATE inventory.StockQuants SET Quantity = Quantity - 6 WHERE Id = {quant.Id}", Ct));

        Assert.Equal(547, error.Number);
        Assert.Equal(5m, await db.StockQuants.Where(q => q.Id == quant.Id).Select(q => q.Quantity).SingleAsync(Ct));
    }

    [Fact]
    public async Task Ledger_rows_cannot_be_updated_or_deleted_by_hand()
    {
        var (db, scope, movement) = await MovementAsync();
        await using var _ = scope;

        Task Run(FormattableString sql) => db.Database.ExecuteSqlAsync(sql, Ct);
        var errors = new[]
        {
            await Assert.ThrowsAsync<SqlException>(() => Run($"UPDATE inventory.StockMovements SET Note = N'x' WHERE Id = {movement.Id}")),
            await Assert.ThrowsAsync<SqlException>(() => Run($"DELETE FROM inventory.StockMovementLines WHERE MovementId = {movement.Id}")),
            await Assert.ThrowsAsync<SqlException>(() => Run($"UPDATE inventory.StockMovementLines SET Quantity = 99 WHERE MovementId = {movement.Id}")),
            await Assert.ThrowsAsync<SqlException>(() => Run($"DELETE FROM inventory.StockMovements WHERE Id = {movement.Id}")),
        };

        Assert.All(errors, e => Assert.Equal(50001, e.Number));
        Assert.Contains("ters hareketle", errors[0].Message, StringComparison.Ordinal);
        Assert.Equal(1m, await db.StockMovementLines.Where(l => l.MovementId == movement.Id).Select(l => l.Quantity).SingleAsync(Ct));
    }

    [Fact]
    public async Task The_context_refuses_to_change_or_delete_a_movement()
    {
        var (db, scope, movement) = await MovementAsync();
        await using var _ = scope;

        movement.Note = "değişti";
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        db.Entry(movement).State = EntityState.Unchanged;
        db.StockMovementLines.Remove(movement.Lines[0]);
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
    }

    [Fact]
    public async Task A_batch_keeps_its_supplier_date_and_cost_by_hand_and_in_the_context()
    {
        var (db, scope, _, batch, _) = await PlacesAsync();
        await using var __ = scope;

        Task Run(FormattableString sql) => db.Database.ExecuteSqlAsync(sql, Ct);
        var errors = new[]
        {
            await Assert.ThrowsAsync<SqlException>(() => Run($"UPDATE inventory.Batches SET SupplierId = NEWID() WHERE Id = {batch.Id}")),
            await Assert.ThrowsAsync<SqlException>(() => Run($"DELETE FROM inventory.Batches WHERE Id = {batch.Id}")),
        };
        batch.LotNo = "DEĞİŞTİ";
        var context = await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));

        Assert.All(errors, e => Assert.Equal(50001, e.Number));
        Assert.Contains("Parti", errors[0].Message, StringComparison.Ordinal);
        Assert.Contains("batch", context.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(1, await db.Batches.CountAsync(b => b.Id == batch.Id && b.LotNo == null, Ct));
    }

    private async Task<(InventoryDbContext Db, AsyncServiceScope Scope, StockQuant Quant)> QuantAsync()
    {
        var (db, scope, bin, batch, condition) = await PlacesAsync();
        var quant = new StockQuant
        {
            Id = Guid.CreateVersion7(), ProductId = batch.ProductId, BinId = bin.Id, BranchId = bin.BranchId, BinKind = bin.Kind,
            BatchId = batch.Id, ConditionId = condition, Quantity = 5m,
        };
        db.StockQuants.Add(quant);
        await db.SaveChangesAsync(Ct);
        return (db, scope, quant);
    }

    private async Task<(InventoryDbContext Db, AsyncServiceScope Scope, StockMovement Movement)> MovementAsync()
    {
        var (db, scope, bin, batch, condition) = await PlacesAsync();
        var movement = new StockMovement
        {
            Id = Guid.CreateVersion7(), CompanyId = batch.CompanyId, Kind = MovementKind.Receipt,
            Lines =
            [
                new StockMovementLine
                {
                    Id = Guid.CreateVersion7(), LineNo = 1, ProductId = batch.ProductId, Quantity = 1m, ToBinId = bin.Id, ToConditionId = condition,
                    BatchId = batch.Id,
                },
            ],
        };
        db.StockMovements.Add(movement);
        await db.SaveChangesAsync(Ct);
        return (db, scope, movement);
    }

    private async Task<(InventoryDbContext Db, AsyncServiceScope Scope, Bin Bin, Batch Batch, Guid Condition)> PlacesAsync()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var branch = await admin.CreateBranchAsync();
        var shelf = await InventoryTestData.CreateBinAsync(admin, branch.Id, "DEFTER-" + Guid.NewGuid().ToString("N")[..4].ToUpperInvariant());

        var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var companyId = await scope.ServiceProvider.GetRequiredService<ICompanyDirectory>().GetCompanyIdAsync(Ct);
        var bin = await db.Bins.AsNoTracking().SingleAsync(b => b.Id == shelf.Id, Ct);
        var condition = await db.StorageConditions.Where(c => c.IsUnspecified).Select(c => c.Id).SingleAsync(Ct);
        var productId = Guid.NewGuid();
        var batch = new Batch
        {
            Id = Guid.CreateVersion7(), CompanyId = companyId, ProductId = productId, ReceiptDate = new DateOnly(2026, 12, 7),
            Fingerprint = BatchFingerprint.Compute(productId, new DateOnly(2026, 12, 7), null, null, DocumentRef.None, null, null, null),
        };
        db.Batches.Add(batch);
        await db.SaveChangesAsync(Ct);
        return (db, scope, bin, batch, condition);
    }
}
