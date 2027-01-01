using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Operations;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Stock;
using Otomasyon.Modules.Reporting.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// The <c>reporting</c> views (issue 15, step 2) over real postings: an entry, a sale, a move, a reservation, a count
/// difference, an opening and a reversal. Every view compiles against the tables as every module's migrations leave them
/// (the drift guard), and the views come and go with their migration.
/// </summary>
public sealed class ReportingViewsTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_views_show_every_posting_with_its_place_document_and_reversal()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01", "AA02");
        var bearing = await world.BearingAsync();
        var grease = await world.GreaseAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var receipt = await world.PostedAsync(new PostingRequest(
            MovementKind.Receipt,
            [new PostingLine(bearing.Id, 10, To: new StockTarget(world.Bin("AA01").Id, world.Boxed), Batch: world.Bought(new DateOnly(2026, 3, 4), "L-7"),
                Price: new LinePrice(12.5m))]));
        var sale = await world.PostedAsync(new PostingRequest(
            MovementKind.Sale, [new PostingLine(bearing.Id, 2, From: new StockSource(null, world.Bin("AA01").Id), Price: new LinePrice(20m))],
            PartyId: customer.Id));
        var move = await world.PostedAsync(new PostingRequest(
            MovementKind.Move, [new PostingLine(bearing.Id, 3, From: new StockSource(null, world.Bin("AA01").Id), To: new StockTarget(world.Bin("AA02").Id))]));
        var reservation = await world.Admin.ReservedAsync(StockOperationTestData.Reservation(
            world, customer.Id, new OperationLine(bearing.Id, 1, FromBinId: world.Bin("AA02").Id)));
        var (count, approval) = await world.CountedAndApprovedAsync("AA02", CountTestData.Pile(bearing.Id, 1, world.Boxed));
        var importId = Guid.NewGuid();
        var opening = await world.PostedAsync(new PostingRequest(
            MovementKind.OpeningBalance,
            [new PostingLine(grease.Id, 4, To: new StockTarget(world.Bin("AA01").Id), Batch: new NewBatch(new DateOnly(2026, 1, 1)))],
            Document: new DocumentRef(DocumentKind.OpeningImport, importId)));
        var reversal = await world.ReverseAsync(opening.MovementId, "Yanlış girildi");
        Assert.True(reversal.Succeeded, reversal.Failure?.ToString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var ids = new[] { receipt.MovementId, sale.MovementId, move.MovementId, reservation.Operation!.MovementId, approval!.MovementId!.Value, opening.MovementId,
            reversal.Posted!.MovementId };
        var movements = await db.Movements.Where(m => ids.Contains(m.MovementId)).ToDictionaryAsync(m => m.MovementId, Ct);
        var lines = await db.MovementLines.Where(l => ids.Contains(l.MovementId)).ToListAsync(Ct);

        Assert.Equal(7, movements.Count);
        Assert.All(movements.Values, m => Assert.Equal(world.Branch.Id, m.BranchId));
        Assert.Equal((MovementKind.Sale, customer.Id, 1), (movements[sale.MovementId].Kind, movements[sale.MovementId].PartyId, movements[sale.MovementId].LineCount));
        var reserved = movements[reservation.Operation!.MovementId];
        Assert.Equal((DocumentKind.CustomerOrder, reservation.Order.Header.Code), (reserved.DocumentKind, reserved.DocumentCode));
        var counted = movements[approval.MovementId.Value];
        Assert.Equal((MovementKind.CountAdjustment, DocumentKind.CountSession, count.Header.Code), (counted.Kind, counted.DocumentKind, counted.DocumentCode));
        Assert.Equal((DocumentKind.OpeningImport, importId, (string?)null), (movements[opening.MovementId].DocumentKind, movements[opening.MovementId].DocumentId,
            movements[opening.MovementId].DocumentCode));
        Assert.Equal(reversal.Posted.MovementId, movements[opening.MovementId].ReversedByMovementId);
        Assert.Equal(opening.MovementId, movements[reversal.Posted.MovementId].ReversesMovementId);
        Assert.Null(movements[receipt.MovementId].ReversedByMovementId);

        var entry = lines.Single(l => l.MovementId == receipt.MovementId);
        Assert.Equal(((string?)null, "AA01", BinKind.Shelf, "Kutulu", new DateOnly(2026, 3, 4), "L-7", 12.5m, 12.5m, world.Supplier.Id),
            (entry.FromBinCode, entry.ToBinCode, entry.ToBinKind, entry.ToConditionName, entry.ReceiptDate, entry.LotNo, entry.UnitPrice, entry.BatchUnitCost,
                entry.SupplierId));
        var sold = lines.Single(l => l.MovementId == sale.MovementId);
        Assert.Equal(("AA01", (string?)null, 20m, world.Branch.Id), (sold.FromBinCode, sold.ToBinCode, sold.UnitPrice, sold.BranchId));
        var moved = lines.Single(l => l.MovementId == move.MovementId);
        Assert.Equal(("AA01", "AA02", 3m), (moved.FromBinCode, moved.ToBinCode, moved.Quantity));
        var put = lines.Single(l => l.MovementId == reservation.Operation!.MovementId);
        Assert.Equal((BinKind.Reserved, DocumentKind.CustomerOrder, reservation.Order.Header.Code), (put.ToBinKind, put.ToDocumentKind, put.ToDocumentCode));
        var back = lines.Single(l => l.MovementId == reversal.Posted.MovementId);
        Assert.Equal(("AA01", (string?)null, MovementKind.Reversal, "Yanlış girildi", (decimal?)null),
            (back.FromBinCode, back.ToBinCode, back.Kind, back.Reason, back.UnitPrice));

        var balances = await db.StockBalances.Where(b => b.ProductId == bearing.Id || b.ProductId == grease.Id).ToListAsync(Ct);
        Assert.All(balances, b => Assert.True(b.Quantity > 0));
        Assert.DoesNotContain(balances, b => b.ProductId == grease.Id);
        var onShelf = balances.Single(b => b.BinCode == "AA01");
        Assert.Equal((bearing.InternalCode, world.Brand.Name, world.Bearings.Name, world.Piece.Name, 5m, "Kutulu", 12.5m, new DateOnly(2026, 3, 4)),
            (onShelf.InternalCode, onShelf.BrandName, onShelf.CategoryName, onShelf.BaseUnitName, onShelf.Quantity, onShelf.ConditionName, onShelf.UnitCost,
                onShelf.ReceiptDate));
        var inReserved = balances.Single(b => b.BinKind == BinKind.Reserved);
        Assert.Equal((DocumentKind.CustomerOrder, reservation.Order.Header.Code, 1m), (inReserved.DocumentKind, inReserved.DocumentCode, inReserved.Quantity));

        await using var inventory = factory.Services.CreateAsyncScope();
        var quants = inventory.ServiceProvider.GetRequiredService<InventoryDbContext>().StockQuants;
        Assert.True(await quants.AnyAsync(q => q.ProductId == grease.Id && q.Quantity == 0, Ct), "The reversed opening leaves a zero balance row.");
    }

    [Fact]
    public async Task The_category_tree_lists_each_category_under_every_ancestor_and_itself()
    {
        var admin = await factory.SignedInAsAdministratorAsync();
        var root = await admin.PostAsync<CategorySummary>("/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Kök"), CatalogTestData.NewPrefix()));
        var child = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Alt"), CatalogTestData.NewPrefix(), root.Id));
        var grandchild = await admin.PostAsync<CategorySummary>(
            "/api/categories", new SaveCategoryRequest(CatalogTestData.NewName("Alt alt"), CatalogTestData.NewPrefix(), child.Id));

        await using var scope = factory.Services.CreateAsyncScope();
        var tree = scope.ServiceProvider.GetRequiredService<ReportingDbContext>().CategoryTree;

        Assert.Equal(
            new[] { root.Id, child.Id, grandchild.Id }.Order(),
            (await tree.Where(t => t.RootId == root.Id).Select(t => t.DescendantId).ToListAsync(Ct)).Order());
        Assert.Equal(
            new[] { child.Id, grandchild.Id }.Order(),
            (await tree.Where(t => t.RootId == child.Id).Select(t => t.DescendantId).ToListAsync(Ct)).Order());
    }

    /// <summary>
    /// The drift guard: every view of the schema compiles against the tables as all migrations leave them. A module that
    /// renames or drops a column a view reads breaks this test, not a report at run time.
    /// </summary>
    [Fact]
    public async Task Every_reporting_view_compiles_after_all_migrations()
    {
        using var client = factory.CreateClient();
        Assert.Equal(ReportingDbContext.Views.Count, await ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.views WHERE SCHEMA_NAME(schema_id) = 'reporting'"));

        foreach (var view in ReportingDbContext.Views)
        {
            Assert.Equal(0, await ReportingModuleTests.ScalarAsync(factory, $"SELECT COUNT(*) FROM (SELECT TOP 0 * FROM [reporting].[{view}]) AS v"));
        }

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        await db.Movements.Take(1).ToListAsync(Ct);
        await db.MovementLines.Take(1).ToListAsync(Ct);
        await db.Documents.Take(1).ToListAsync(Ct);
        await db.StockBalances.Take(1).ToListAsync(Ct);
        await db.CategoryTree.Take(1).ToListAsync(Ct);
        await db.PendingReceipts.Take(1).ToListAsync(Ct);
        await db.Allocations.Take(1).ToListAsync(Ct);
        await db.SaleLines.Take(1).ToListAsync(Ct);
        await db.Reservations.Take(1).ToListAsync(Ct);
        await db.Conditions.Take(1).ToListAsync(Ct);
        await db.Cards.Take(1).ToListAsync(Ct);
        await db.Categories.Take(1).ToListAsync(Ct);
    }

    [Fact]
    public async Task The_sales_report_views_go_with_their_migration_and_come_back()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var migrator = db.GetService<IMigrator>();
        Task<int> Count() => ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.views WHERE SCHEMA_NAME(schema_id) = 'reporting' AND name IN ('SaleLines', 'Reservations', 'Conditions')");

        var up = await Count();
        await migrator.MigrateAsync(db.Database.GetMigrations().Single(m => m.EndsWith("_AddTransferViews", StringComparison.Ordinal)), Ct);
        var down = await Count();
        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal((3, 0, 3), (up, down, await Count()));
    }

    [Fact]
    public async Task The_purchase_suggestion_views_go_with_their_migration_and_come_back()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var migrator = db.GetService<IMigrator>();
        Task<int> Count() => ReportingModuleTests.ScalarAsync(factory,
            "SELECT COUNT(*) FROM sys.views WHERE SCHEMA_NAME(schema_id) = 'reporting' AND name IN ('Cards', 'Categories')");

        var up = await Count();
        await migrator.MigrateAsync(db.Database.GetMigrations().Single(m => m.EndsWith("_ReadDerivedPrices", StringComparison.Ordinal)), Ct);
        var down = await Count();
        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal((2, 0, 2), (up, down, await Count()));
    }

    [Fact]
    public async Task The_sale_lines_view_reads_exactly_the_kinds_that_are_sales()
    {
        // The view keeps its own copy of SalePriceRules.Corrects (S23: Satış and Teslim).
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var definition = await scope.ServiceProvider.GetRequiredService<ReportingDbContext>().Database
            .SqlQueryRaw<string>("SELECT OBJECT_DEFINITION(OBJECT_ID('reporting.SaleLines')) AS [Value]")
            .SingleAsync(Ct);

        var kinds = Assert.Single(System.Text.RegularExpressions.Regex.Matches(definition, @"\[Kind\] IN \(([0-9, ]+)\)")).Groups[1].Value
            .Split(',').Select(k => int.Parse(k.Trim(), System.Globalization.CultureInfo.InvariantCulture)).Order();

        Assert.Equal(Enum.GetValues<MovementKind>().Where(SalePriceRules.Corrects).Select(k => (int)k).Order(), kinds);
    }

    [Fact]
    public async Task The_reservations_view_leaves_the_orders_out_and_the_conditions_view_names_the_default()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var bearing = await world.BearingAsync();
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        await world.ReceiveAsync(bearing.Id, "AA01", 5);
        var reservation = (await world.Admin.ReservedAsync(StockOperationTestData.Reservation(world, customer.Id, new OperationLine(bearing.Id, 1)))).Order.Header;
        var order = (await world.Admin.ReservedAsync(OrderTestData.Order(world, customer.Id, new OperationLine(bearing.Id, 1)))).Order.Header;

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var row = Assert.Single(await db.Reservations.Where(r => r.Id == reservation.Id || r.Id == order.Id).ToListAsync(Ct));
        var conditions = await db.Conditions.ToListAsync(Ct);

        Assert.Equal((reservation.Id, reservation.Code, DocumentKind.CustomerOrder, world.Branch.Id, customer.Id, reservation.ExpiresAt),
            (row.Id, row.Code, row.DocumentKind, row.BranchId, row.PartyId, (DateOnly?)row.ExpiresAt));
        Assert.Equal((world.Boxed, "Kutulu", true, false), conditions.Where(c => c.IsDefault).Select(c => (c.Id, c.Name, c.IsDefault, c.IsUnspecified)).Single());
        Assert.Equal(world.Unspecified, conditions.Single(c => c.IsUnspecified).Id);
        Assert.Equal(world.Conditions.Count, conditions.Count);
    }

    [Fact]
    public async Task The_views_migration_goes_down_and_up_again()
    {
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var migrator = db.GetService<IMigrator>();
        var all = db.Database.GetMigrations().ToList();

        await migrator.MigrateAsync(all.Single(m => m.EndsWith("_InitialReporting", StringComparison.Ordinal)), Ct);
        var afterDown = await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.views WHERE SCHEMA_NAME(schema_id) = 'reporting'");
        await migrator.MigrateAsync(cancellationToken: Ct);
        var afterUp = await ReportingModuleTests.ScalarAsync(factory, "SELECT COUNT(*) FROM sys.views WHERE SCHEMA_NAME(schema_id) = 'reporting'");

        Assert.Equal(0, afterDown);
        Assert.Equal(ReportingDbContext.Views.Count, afterUp);
    }

    [Fact]
    public async Task The_movement_lines_view_corrects_the_price_of_exactly_the_purchase_kinds_and_the_sales_to_a_customer()
    {
        // The view keeps its own copy of MovementTexts.PriceIsPurchase (K13, review T2-01 engine M-4) and of
        // SalePriceRules.Corrects (T2-04, K25): a new kind must reach the SQL too.
        using var client = factory.CreateClient();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var definition = await db.Database
            .SqlQueryRaw<string>("SELECT OBJECT_DEFINITION(OBJECT_ID('reporting.MovementLines')) AS [Value]")
            .SingleAsync(Ct);
        var purchase = Enum.GetValues<MovementKind>().Where(MovementTexts.PriceIsPurchase).Select(k => (int)k).Order().ToList();

        var sale = Enum.GetValues<MovementKind>().Where(SalePriceRules.Corrects).Select(k => (int)k).Order().ToList();

        var lists = System.Text.RegularExpressions.Regex.Matches(definition, @"m\.\[Kind\] IN \(([0-9, ]+)\)")
            .Select(list => list.Groups[1].Value.Split(',').Select(k => int.Parse(k.Trim(), System.Globalization.CultureInfo.InvariantCulture)).Order().ToList())
            .ToList();

        Assert.Equal(3, lists.Count(list => list.SequenceEqual(purchase)));
        Assert.Equal(2, lists.Count(list => list.SequenceEqual(sale))); // the price that stands and the rate written alone
        Assert.Equal(5, lists.Count);
        // The report shows a sale price on exactly these kinds and on an internal use, which has no correction.
        Assert.Equal(sale, Enum.GetValues<MovementKind>().Where(MovementTexts.PriceIsSale).Except([MovementKind.InternalUse]).Select(k => (int)k).Order());
    }

    [Fact]
    public async Task The_sale_price_view_goes_back_to_the_written_price_and_up_again()
    {
        var world = await StockWorld.CreateAsync(factory, true, "AA01");
        var product = await world.BearingAsync();
        await world.ReceiveAsync(product.Id, "AA01", 5);
        var sale = await world.SellAsync(product.Id, "AA01", 1, (await world.Admin.CreatePartyAsync(isSupplier: false)).Id, 20m);
        using var corrected = await world.Admin.PostAsJsonAsync(
            $"/api/stock/movements/{sale.MovementId}/sale-price/{product.Id}", new SetSalePriceRequest(0, 21), Ct);
        Assert.Equal(System.Net.HttpStatusCode.OK, corrected.StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<ReportingDbContext>();
        var migrator = db.GetService<IMigrator>();
        Task<decimal?> Price() => db.MovementLines.Where(l => l.MovementId == sale.MovementId).Select(l => l.UnitPrice).SingleAsync(Ct);

        var up = await Price();
        await migrator.MigrateAsync(db.Database.GetMigrations().Single(m => m.EndsWith("_AddCustomerOrderViews", StringComparison.Ordinal)), Ct);
        var down = await Price();
        await migrator.MigrateAsync(cancellationToken: Ct);

        Assert.Equal((21m, 20m, 21m), (up, down, await Price()));
    }

    [Fact]
    public async Task The_user_filter_of_the_movements_has_its_index()
    {
        using var client = factory.CreateClient();
        Assert.Equal(1, await ReportingModuleTests.ScalarAsync(factory,
            $"SELECT COUNT(*) FROM sys.indexes WHERE name = '{InventoryDbContext.MovementUserIndex}' AND has_filter = 1"));
    }
}
