using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// What the database itself holds the tables of T2-04 to (K1, K13, K25): one open list per source, one slip per movement,
/// slips and price corrections that are only added to, and code series without gaps from a cache.
/// </summary>
public sealed class PickingTableTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly Guid Company = Guid.NewGuid();

    private static PickList List(string code, Guid source, PickCloseKind? closed = null) => new()
    {
        Id = Guid.NewGuid(), CompanyId = Company, Code = code, BranchId = Guid.NewGuid(), SourceDocumentKind = DocumentKind.CustomerOrder, SourceDocumentId = source,
        CloseKind = closed, ClosedAt = closed is null ? null : DateTimeOffset.UtcNow,
    };

    private static DeliveryNote Note(string code, Guid movement) => new()
    {
        Id = Guid.CreateVersion7(), CompanyId = Company, Code = code, BranchId = Guid.NewGuid(), PartyId = Guid.NewGuid(), MovementId = movement,
        CreatedAt = DateTimeOffset.UtcNow,
    };

    private async Task<string> RefusedAsync(params object[] rows)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        return await world.InventoryAsync(async db =>
        {
            db.AddRange(rows);
            return (await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync(Ct))).InnerException!.Message;
        });
    }

    [Theory]
    [InlineData("PickListCodes")]
    [InlineData("DeliveryNoteCodes")]
    public async Task The_code_series_keep_no_cache(string sequence)
    {
        using var client = factory.CreateClient();
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, $"SELECT COUNT(*) FROM sys.sequences WHERE name = '{sequence}' AND is_cached = 0"));
    }

    [Fact]
    public async Task A_source_has_one_open_list_and_as_many_closed_ones_as_it_had()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var source = Guid.NewGuid();
        await world.InventoryAsync(async db =>
        {
            db.AddRange(List("TL-900001", source, PickCloseKind.Completed), List("TL-900002", source, PickCloseKind.Manual), List("TL-900003", source), List("TL-900004", Guid.NewGuid()));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains(PickingModel.OpenSourceIndex, await RefusedAsync(List("TL-900005", source)), StringComparison.Ordinal);
        Assert.Contains(PickingModel.CodeIndex, await RefusedAsync(List("TL-900003", Guid.NewGuid())), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_movement_has_one_slip_and_a_slip_is_never_changed_or_deleted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var movement = Guid.NewGuid();
        await world.InventoryAsync(async db =>
        {
            db.Add(Note("TF-900001", movement));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains(SaleModel.NoteMovementIndex, await RefusedAsync(Note("TF-900002", movement)), StringComparison.Ordinal);
        Assert.Contains(SaleModel.NoteCodeIndex, await RefusedAsync(Note("TF-900001", Guid.NewGuid())), StringComparison.Ordinal);
        await world.InventoryAsync(async db =>
        {
            var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"UPDATE inventory.DeliveryNotes SET ReceivedBy = 'x' WHERE MovementId = {movement}", Ct));
            var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM inventory.DeliveryNotes WHERE MovementId = {movement}", Ct));
            Assert.Equal((50001, 50001), (update.Number, delete.Number));
            (await db.DeliveryNotes.SingleAsync(n => n.MovementId == movement, Ct)).ReceivedBy = "x";
            return await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        });
    }

    [Fact]
    public async Task A_price_correction_is_numbered_once_and_never_changed_or_deleted()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var movement = (await world.ReceiveAsync(product.Id, "AA01", 1)).MovementId;
        SalePriceCorrection Correction(int sequence, decimal price = 5) => new()
        {
            Id = Guid.CreateVersion7(), CompanyId = Company, MovementId = movement, ProductId = product.Id, Sequence = sequence, UnitPrice = price, Currency = "TRY",
            CreatedAt = DateTimeOffset.UtcNow,
        };
        await world.InventoryAsync(async db =>
        {
            db.Add(Correction(1));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains(SaleModel.PriceSequenceIndex, await RefusedAsync(Correction(1)), StringComparison.Ordinal);
        Assert.Contains("CK_SalePriceCorrections_Values", await RefusedAsync(Correction(2, -1)), StringComparison.Ordinal);
        Assert.Contains("CK_SalePriceCorrections_Values", await RefusedAsync(Correction(0)), StringComparison.Ordinal);
        var rate = Correction(2);
        (rate.RateOnly, rate.Currency, rate.Rate) = (true, "USD", 41);
        Assert.Contains("CK_SalePriceCorrections_Values", await RefusedAsync(rate), StringComparison.Ordinal); // a rate alone says no price
        rate.UnitPrice = null;
        var empty = Correction(3);
        empty.UnitPrice = null;
        Assert.Contains("CK_SalePriceCorrections_Values", await RefusedAsync(empty), StringComparison.Ordinal);
        await world.InventoryAsync(async db =>
        {
            db.Add(rate);
            return await db.SaveChangesAsync(Ct);
        });
        await world.InventoryAsync(async db =>
        {
            var update = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"UPDATE inventory.SalePriceCorrections SET UnitPrice = 1 WHERE MovementId = {movement}", Ct));
            var delete = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlAsync($"DELETE FROM inventory.SalePriceCorrections WHERE MovementId = {movement}", Ct));
            Assert.Equal((50001, 50001), (update.Number, delete.Number));
            (await db.SalePriceCorrections.SingleAsync(c => c.MovementId == movement && c.RateOnly, Ct)).Rate = 42;
            return await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync(Ct));
        });
    }

    [Fact]
    public async Task A_line_plans_something_and_names_a_movement_once()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var list = List("TL-900011", Guid.NewGuid());
        PickListLine Line(int no, decimal planned) => new()
        {
            Id = Guid.CreateVersion7(), ListId = list.Id, LineNo = no, ProductId = Guid.NewGuid(), ConditionId = world.Boxed, PlannedQuantity = planned,
        };
        var line = Line(1, 3);
        var movement = Guid.NewGuid();
        PickListPick Pick(decimal quantity, Guid of) => new() { Id = Guid.CreateVersion7(), ListId = list.Id, LineId = line.Id, MovementId = of, Quantity = quantity };
        await world.InventoryAsync(async db =>
        {
            db.AddRange(list, line, Pick(1, movement));
            return await db.SaveChangesAsync(Ct);
        });

        Assert.Contains("CK_PickListLines_Quantity", await RefusedAsync(Line(2, 0)), StringComparison.Ordinal);
        Assert.Contains("CK_PickListPicks_Quantity", await RefusedAsync(Pick(0, Guid.NewGuid())), StringComparison.Ordinal);
        Assert.Contains(PickingModel.PickKeyIndex, await RefusedAsync(Pick(1, movement)), StringComparison.Ordinal);
    }
}
