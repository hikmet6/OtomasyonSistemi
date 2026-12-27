using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The tables of T2-04 over a database that already has orders and deliveries: nothing of theirs is rewritten, past sales
/// get no slip, and the version before is reached again only while nothing was written that it does not know.
/// </summary>
public sealed class PickingMigrationTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Past_deliveries_and_sales_stay_as_they_were_and_get_no_slip()
    {
        await using var factory = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 20);
        var order = await world.OrderedAsync((product.Id, 5));
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var document = new DocumentRef(DocumentKind.CustomerOrder, order.Header.Id);
        await world.PostedAsync(new PostingRequest(MovementKind.Deliver, [StockWorld.Out(product.Id, 2, world.Bin("AA01").Id)], PartyId: customer.Id, Document: document));
        await world.PostedAsync(new PostingRequest(MovementKind.Sale, [StockWorld.Out(product.Id, 1, world.Bin("AA01").Id)], PartyId: customer.Id));
        var lines = await world.LinesAsync(product.Id);
        var quants = (await world.QuantsAsync(product.Id)).Select(q => (q.Id, q.Quantity)).ToList();

        await DownAsync(factory);
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.tables WHERE name IN ('PickLists', 'PickListLines', 'PickListPicks', 'DeliveryNotes', 'SalePriceCorrections')"));
        Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.sequences WHERE name IN ('PickListCodes', 'DeliveryNoteCodes')"));
        await UpAsync(factory);

        Assert.Equal(0, await world.InventoryAsync(db => db.DeliveryNotes.CountAsync(Ct)));
        Assert.Equal(lines.Select(l => (l.Id, l.Quantity)), (await world.LinesAsync(product.Id)).Select(l => (l.Id, l.Quantity)));
        Assert.Equal(quants, (await world.QuantsAsync(product.Id)).Select(q => (q.Id, q.Quantity)));
        Assert.Equal((5m, 2m, 0m, 3m, 0m, 14m), (await world.Admin.ReservationAsync(order.Header.Id)).State());
    }

    [Theory]
    [InlineData("pick")]
    [InlineData("note")]
    [InlineData("price")]
    public async Task It_does_not_go_back_once_something_was_written_that_the_version_before_does_not_know(string what)
    {
        await using var factory = new OtomasyonApiFactory();
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        var movement = (await world.ReceiveAsync(product.Id, "AA01", 5)).MovementId;
        if (what == "pick")
        {
            var document = new DocumentRef(DocumentKind.CustomerOrder, (await world.OrderedAsync((product.Id, 2))).Header.Id);
            await world.PostedAsync(new PostingRequest(
                MovementKind.Pick,
                [new PostingLine(product.Id, 2, From: new StockSource(BinId: world.Bin("AA01").Id), To: new StockTarget(world.Area(BinKind.Outgoing).Id, Document: document))],
                Document: document));
        }
        else
        {
            await world.InventoryAsync(async db =>
            {
                db.Add(what == "note"
                    ? new DeliveryNote
                    {
                        Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), Code = "TF-900001", BranchId = world.Branch.Id, PartyId = Guid.NewGuid(), MovementId = movement,
                        CreatedAt = DateTimeOffset.UtcNow,
                    }
                    : new SalePriceCorrection
                    {
                        Id = Guid.CreateVersion7(), CompanyId = Guid.NewGuid(), MovementId = movement, ProductId = product.Id, Sequence = 1, UnitPrice = 3, Currency = "TRY",
                        CreatedAt = DateTimeOffset.UtcNow,
                    });
                return await db.SaveChangesAsync(Ct);
            });
        }

        var refused = await Assert.ThrowsAsync<SqlException>(() => DownAsync(factory));
        await UpAsync(factory);

        Assert.Equal(50003, refused.Number);
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.tables WHERE name = 'PickLists'"));
        await world.AssertLedgerMatchesBalancesAsync(product.Id);
    }

    /// <summary>Takes the database back to T2-03, the views first (ADR 0013).</summary>
    private static async Task DownAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var inventory = scope.ServiceProvider.GetRequiredService<InventoryDbContext>();
        var reporting = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        await reporting.GetService<IMigrator>().MigrateAsync(Ending(reporting, "_AddCustomerOrderViews"), Ct);
        await inventory.GetService<IMigrator>().MigrateAsync(Ending(inventory, "_AddCustomerOrders"), Ct);
    }

    private static async Task UpAsync(OtomasyonApiFactory factory)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await scope.ServiceProvider.GetRequiredService<InventoryDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
        await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().GetService<IMigrator>().MigrateAsync(cancellationToken: Ct);
    }

    private static string Ending(DbContext db, string name) => db.Database.GetMigrations().Single(m => m.EndsWith(name, StringComparison.Ordinal));
}
