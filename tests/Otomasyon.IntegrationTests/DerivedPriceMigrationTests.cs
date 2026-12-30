using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The columns of the prices per base unit get more decimals over a database that has prices: the append-only rows keep their
/// values and their guards, the views read the new columns, and the way back is open only while no price would be cut.
/// </summary>
public sealed class DerivedPriceMigrationTests
{
    private const string Prices = """
        SELECT CONCAT_WS('|', 'line', Id, CAST(UnitPrice AS decimal(28, 8))) AS [Value] FROM inventory.StockMovementLines
        UNION ALL SELECT CONCAT_WS('|', 'sale', Id, CAST(UnitPrice AS decimal(28, 8)), CAST(PreviousUnitPrice AS decimal(28, 8))) FROM inventory.SalePriceCorrections
        UNION ALL SELECT CONCAT_WS('|', 'batch', Id, CAST(UnitCost AS decimal(28, 8))) FROM inventory.Batches
        UNION ALL SELECT CONCAT_WS('|', 'cost', Id, CAST(UnitCost AS decimal(28, 8)), CAST(PreviousUnitCost AS decimal(28, 8))) FROM inventory.BatchCostCorrections
        """;

    private const string Shown = """
        SELECT CONCAT_WS('|', LineId, CAST(UnitPrice AS decimal(28, 8)), CAST(BatchUnitCost AS decimal(28, 8))) AS [Value] FROM reporting.MovementLines
        UNION ALL SELECT CONCAT_WS('|', LineId, Amount) FROM reporting.SaleLines
        UNION ALL SELECT CONCAT_WS('|', QuantId, CAST(UnitCost AS decimal(28, 8))) FROM reporting.StockBalances
        """;

    private const string WideColumns = """
        SELECT COUNT(*) FROM sys.columns WHERE precision = 22 AND scale = 8 AND OBJECT_SCHEMA_NAME(object_id) = 'inventory'
        """;

    private const string Guards = """
        SELECT (SELECT COUNT(*) FROM sys.triggers WHERE is_disabled = 0 AND OBJECT_NAME(parent_id) IN ('StockMovementLines', 'SalePriceCorrections', 'Batches', 'BatchCostCorrections'))
            + 100 * (SELECT COUNT(*) FROM sys.check_constraints WHERE is_disabled = 0 AND is_not_trusted = 0 AND name IN ('CK_SalePriceCorrections_Values', 'CK_BatchCostCorrections_Values'))
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Prices_of_before_keep_their_values_and_their_guards()
    {
        await using var factory = new OtomasyonApiFactory();
        var (world, product, _) = await PricedAsync(factory);
        Assert.Equal((6, 204), (await ReportingModuleTests.ScalarAsync(factory, WideColumns), await ReportingModuleTests.ScalarAsync(factory, Guards)));
        var (prices, shown) = (await RowsAsync(factory, Prices), await RowsAsync(factory, Shown));
        Assert.Contains(prices, p => p.EndsWith("8.33330000|25.00000000", StringComparison.Ordinal));

        await DownAsync(factory);
        Assert.Equal((0, 204), (await ReportingModuleTests.ScalarAsync(factory, WideColumns), await ReportingModuleTests.ScalarAsync(factory, Guards)));
        Assert.Equal(prices, await RowsAsync(factory, Prices));
        Assert.Equal(shown, await RowsAsync(factory, Shown)); // the version before reads its own views again
        await UpAsync(factory);

        Assert.Equal((6, 204), (await ReportingModuleTests.ScalarAsync(factory, WideColumns), await ReportingModuleTests.ScalarAsync(factory, Guards)));
        Assert.Equal(prices, await RowsAsync(factory, Prices));
        Assert.Equal(shown, await RowsAsync(factory, Shown));
        foreach (var change in new[] { "UPDATE inventory.SalePriceCorrections SET UnitPrice = 1", "DELETE FROM inventory.StockMovementLines", "UPDATE inventory.Batches SET UnitCost = 1", "DELETE FROM inventory.BatchCostCorrections" })
        {
            await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(factory, change));
        }

        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    [Theory]
    [InlineData("line")]
    [InlineData("sale")]
    [InlineData("previous")]
    [InlineData("batch")]
    public async Task It_does_not_go_back_once_a_price_would_be_cut(string what)
    {
        await using var factory = new OtomasyonApiFactory();
        var (world, product, sale) = await PricedAsync(factory);
        const decimal exact = 8.33333333m;
        if (what == "batch")
        {
            await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
                [new PostingLine(product.Id, 1, Assert.Single(product.Units!).UnitId, To: new StockTarget(world.Bin("AA01").Id), Batch: world.Bought(), Price: new LinePrice(100))]));
        }
        else if (what == "line")
        {
            await world.PostedAsync(new PostingRequest(MovementKind.Sale,
                [new PostingLine(product.Id, 1, From: new StockSource(world.Branch.Id), Price: new LinePrice(exact, Derived: true))], PartyId: (await world.Admin.CreatePartyAsync(isSupplier: false)).Id));
        }
        else
        {
            await world.InventoryAsync(async db =>
            {
                db.Add(new SalePriceCorrection
                {
                    Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), MovementId = sale, ProductId = product.Id, Sequence = 2, Currency = "TRY",
                    UnitPrice = what == "sale" ? exact : 9, PreviousUnitPrice = what == "sale" ? 9 : exact, CreatedAt = DateTimeOffset.UtcNow,
                });
                return await db.SaveChangesAsync(Ct);
            });
        }

        var prices = await RowsAsync(factory, Prices);

        var refused = await Assert.ThrowsAsync<SqlException>(() => DownAsync(factory));
        Assert.Equal(6, await ReportingModuleTests.ScalarAsync(factory, WideColumns));
        await UpAsync(factory);

        Assert.Equal(50010, refused.Number);
        Assert.Equal(prices, await RowsAsync(factory, Prices));
    }

    /// <summary>A sale by the box, a price corrected to one with four decimals, and a purchase price corrected once.</summary>
    private static async Task<(StockWorld World, ProductSummary Product, Guid Sale)> PricedAsync(OtomasyonApiFactory factory)
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = (await world.Admin.CreatePartyAsync(isSupplier: false)).Id;
        var target = new StockTarget(world.Bin("AA01").Id);
        var bought = await world.PostedAsync(new PostingRequest(MovementKind.Receipt,
            [new PostingLine(product.Id, 60, To: target, Batch: world.Bought(), Price: new LinePrice(4.1667m))]));
        var sale = await world.PostedAsync(new PostingRequest(MovementKind.Sale,
            [new PostingLine(product.Id, 2, box.Id, From: new StockSource(world.Branch.Id), Price: new LinePrice(300))], PartyId: customer));
        await world.PostedAsync(new PostingRequest(MovementKind.Sale,
            [new PostingLine(product.Id, 3, From: new StockSource(world.Branch.Id), Price: new LinePrice(0.0125m))], PartyId: customer));
        await world.InventoryAsync(async db =>
        {
            db.Add(new SalePriceCorrection
            {
                Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), MovementId = sale.MovementId, ProductId = product.Id, Sequence = 1, UnitPrice = 8.3333m, Currency = "TRY",
                PreviousUnitPrice = 25, CreatedAt = DateTimeOffset.UtcNow,
            });
            db.Add(new BatchCostCorrection
            {
                Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), BatchId = bought.Lines[0].BatchId, Sequence = 1, UnitCost = 4.3333m, Currency = "TRY",
                PreviousUnitCost = 4.1667m, CreatedAt = DateTimeOffset.UtcNow,
            });
            return await db.SaveChangesAsync(Ct);
        });
        return (world, product, sale.MovementId);
    }

    private static async Task<List<string>> RowsAsync(OtomasyonApiFactory factory, string sql)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.SqlQueryRaw<string>(sql).ToListAsync(Ct);
        return [.. rows.Order(StringComparer.Ordinal)];
    }

    /// <summary>Takes the database back to T2-11, the views first (ADR 0013).</summary>
    private static async Task DownAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        await reporting.GetService<IMigrator>().MigrateAsync(Ending(reporting, "_AddSalesReportViews"), Ct);
        await inventory.GetService<IMigrator>().MigrateAsync(Ending(inventory, "_AddCountRounds"), Ct);
    }

    private static async Task UpAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
    }

    private static string Ending(DbContext db, string name) => db.Database.GetMigrations().Single(m => m.EndsWith(name, StringComparison.Ordinal));
}
