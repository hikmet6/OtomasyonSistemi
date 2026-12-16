using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Persistence.Migrations;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The movement's own location (issue 15, review 15 I-2): the engine writes it on every movement, a reversal included,
/// and the migration fills it for the movements written before the column, from their first line, leaving the ledger
/// immutable again.
/// </summary>
public sealed class MovementBranchTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_posting_and_its_reversal_record_their_location()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 2);
        var reversal = (await world.ReverseAsync(receipt.MovementId, "Yanlış girildi")).Posted!;

        Assert.Equal(world.Branch.Id, (await world.MovementAsync(receipt.MovementId)).BranchId);
        Assert.Equal(world.Branch.Id, (await world.MovementAsync(reversal.MovementId)).BranchId);
    }

    [Fact]
    public async Task The_backfill_reads_the_first_line_and_leaves_the_ledger_immutable()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var grease = await world.GreaseAsync();
        var receipt = await world.ReceiveAsync(grease.Id, "AA01", 2);
        var line = (await world.MovementAsync(receipt.MovementId)).Lines.Single();
        var old = Guid.NewGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var companyId = (await world.MovementAsync(receipt.MovementId)).CompanyId;
        await db.Database.ExecuteSqlAsync(
            $"""
            INSERT INTO inventory.StockMovements (Id, CompanyId, Kind, DocumentKind, DocumentId, CreatedAt)
                VALUES ({old}, {companyId}, 1, 0, {Guid.Empty}, SYSDATETIMEOFFSET());
            INSERT INTO inventory.StockMovementLines
                (Id, MovementId, [LineNo], ProductId, Quantity, FromDocumentKind, FromDocumentId, ToBinId, ToConditionId, ToDocumentKind, ToDocumentId, BatchId)
                VALUES ({Guid.NewGuid()}, {old}, 1, {grease.Id}, 1, 0, {Guid.Empty}, {world.Bin("AA01").Id}, {line.ToConditionId}, 0, {Guid.Empty}, {line.BatchId});
            """,
            Ct);
        Assert.Null((await world.MovementAsync(old)).BranchId);

        await db.Database.ExecuteSqlRawAsync(AddMovementBranch.BackfillSql, Ct);

        Assert.Equal(world.Branch.Id, (await world.MovementAsync(old)).BranchId);
        Assert.Equal(world.Branch.Id, (await world.MovementAsync(receipt.MovementId)).BranchId);
        var error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync(
            $"UPDATE inventory.StockMovements SET BranchId = NULL WHERE Id = {old}", Ct));
        Assert.Equal(50001, error.Number);
    }
}
