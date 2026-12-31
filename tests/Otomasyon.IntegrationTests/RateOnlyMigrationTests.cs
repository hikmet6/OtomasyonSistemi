using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The corrections of before the exchange rate could be written alone (ADR 0018): each stays a price and reads as it did, and the
/// way back is open until the first rate is written alone.
/// </summary>
public sealed class RateOnlyMigrationTests
{
    private const string Shown = """
        SELECT CONCAT('row|', Id, '|', MovementId, '|', Sequence, '|', UnitPrice, '|', Currency, '|', Rate, '|', PreviousUnitPrice, '|', PreviousCurrency, '|', PreviousRate, '|', EnteredFactor, '|', Note, '|', CreatedAt) AS [Value]
        FROM inventory.SalePriceCorrections
        UNION ALL SELECT CONCAT('line|', LineId, '|', EnteredUnitId, '|', UnitPrice, '|', PriceCurrency, '|', PriceRate) FROM reporting.MovementLines
        UNION ALL SELECT CONCAT('sale|', LineId, '|', Amount, '|', Currency) FROM reporting.SaleLines
        """;

    private const string Column = "SELECT COUNT(*) FROM sys.columns WHERE name = 'RateOnly' AND object_id = OBJECT_ID('inventory.SalePriceCorrections')";

    private const string Guards = """
        SELECT (SELECT COUNT(*) FROM sys.triggers WHERE is_disabled = 0 AND name = 'TR_SalePriceCorrections_Immutable')
            + 10 * (SELECT COUNT(*) FROM sys.check_constraints WHERE is_disabled = 0 AND is_not_trusted = 0 AND name = 'CK_SalePriceCorrections_Values')
        """;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Corrections_of_before_read_as_they_did_and_a_rate_alone_closes_the_way_back()
    {
        await using var factory = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var box = await world.Admin.CreateUnitAsync(CatalogTestData.NewName("Koli"));
        var product = await world.BearingAsync(units: [new ProductUnit(box.Id, 12)]);
        var customer = (await world.Admin.CreatePartyAsync(isSupplier: false)).Id;
        // Two entries: a box of the second sale is split over them.
        await world.ReceiveAsync(product.Id, "AA01", 29, OrderTestData.Today.AddDays(-20));
        await world.ReceiveAsync(product.Id, "AA01", 40, OrderTestData.Today.AddDays(-10));
        var sales = new List<StockOperationResult>();
        foreach (var rate in new decimal?[] { null, null, 40, 40 })
        {
            sales.Add(await world.Admin.OperatedAsync("/stock/sales", new StockOperationRequest(
                StockOperationTestData.NewKey(), [new OperationLine(product.Id, 1, box.Id, UnitPrice: 100, Currency: "USD", Rate: rate)], world.Branch.Id, customer)));
        }

        // The rate of the version before was a price written again; one sale has two corrections, one is in liras now, one has none.
        await PriceAsync(0, new SetSalePriceRequest(0, 110, box.Id, "USD", 41));
        await PriceAsync(0, new SetSalePriceRequest(1, 120, box.Id, "USD"));
        await PriceAsync(1, new SetSalePriceRequest(0, 7.5m, Currency: "USD", Rate: 42, Note: "iskonto"));
        await PriceAsync(2, new SetSalePriceRequest(0, 4000, box.Id));
        var before = await RowsAsync(factory);
        Assert.Equal((1, 11), (await ReportingModuleTests.ScalarAsync(factory, Column), await ReportingModuleTests.ScalarAsync(factory, Guards)));

        await DownAsync(factory);
        Assert.Equal((0, 11), (await ReportingModuleTests.ScalarAsync(factory, Column), await ReportingModuleTests.ScalarAsync(factory, Guards)));
        Assert.Equal(before, await RowsAsync(factory)); // the views of the version before
        await RefusesChangesAsync();
        await UpAsync(factory);

        Assert.Equal((1, 11), (await ReportingModuleTests.ScalarAsync(factory, Column), await ReportingModuleTests.ScalarAsync(factory, Guards)));
        Assert.Equal(before, await RowsAsync(factory));
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM inventory.SalePriceCorrections WHERE RateOnly = 1"));
        await RefusesChangesAsync();

        using (var rated = await world.Admin.PostAsJsonAsync(
            $"/api/delivery-notes/{sales[3].DeliveryNoteId}/rates", new SetSlipRatesRequest([new("USD", 43)], [new(product.Id, "USD", 0)], Replace: true), Ct))
        {
            Assert.True(rated.IsSuccessStatusCode, await rated.Content.ReadAsStringAsync(Ct));
        }

        await RefusesChangesAsync();
        var written = await RowsAsync(factory);
        var refused = await Assert.ThrowsAsync<SqlException>(() => DownAsync(factory));
        Assert.Equal((50011, 1), (refused.Number, await ReportingModuleTests.ScalarAsync(factory, Column)));
        await UpAsync(factory);
        Assert.Equal(written, await RowsAsync(factory));

        async Task PriceAsync(int sale, SetSalePriceRequest request)
        {
            using var response = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{sales[sale].MovementId}/sale-price/{product.Id}", request, Ct);
            Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        }

        async Task RefusesChangesAsync()
        {
            foreach (var change in new[] { "UPDATE inventory.SalePriceCorrections SET Rate = 1", "DELETE FROM inventory.SalePriceCorrections" })
            {
                Assert.Equal(50001, (await Assert.ThrowsAsync<SqlException>(() => ReportingModuleTests.ScalarAsync(factory, change))).Number);
            }
        }
    }

    private static async Task<List<string>> RowsAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var rows = await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().Database.SqlQueryRaw<string>(Shown).ToListAsync(Ct);
        return [.. rows.Order(StringComparer.Ordinal)];
    }

    /// <summary>Takes the database back to the version before, the views first (ADR 0013).</summary>
    private static async Task DownAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        await reporting.GetService<IMigrator>().MigrateAsync(Before(reporting, "_ReadRateOnlyCorrections"), Ct);
        await inventory.GetService<IMigrator>().MigrateAsync(Before(inventory, "_RateOnlyCorrections"), Ct);
    }

    private static async Task UpAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
    }

    private static string Before(DbContext db, string name) => db.Database.GetMigrations().TakeWhile(m => !m.EndsWith(name, StringComparison.Ordinal)).Last();
}
