using System.Net.Http.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Crm.Contracts;
using Otomasyon.Modules.Inventory.Contracts;
using Otomasyon.Modules.Inventory.Persistence;
using Otomasyon.Modules.Inventory.Retention;
using Otomasyon.Modules.Jobs.Contracts;
using Otomasyon.Modules.Organization.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// No scheduled job may ever delete a record of stock, sales, purchases or counts (T2-14, R13). Both tests take every job the
/// application registers, so a new one is held to them without a change here.
/// </summary>
public sealed class RetentionGuardTests(ClockApiFactory factory) : IClassFixture<ClockApiFactory>
{
    /// <summary>The records of the business. Never take a table off this list to make a job pass.</summary>
    private static readonly string[] Protected =
    [
        "inventory.StockMovements", "inventory.StockMovementLines", "inventory.StockQuants", "inventory.Batches", "inventory.BatchCostCorrections",
        "inventory.SalePriceCorrections", "inventory.DeliveryNotes",
        "inventory.Transfers", "inventory.TransferLines", "inventory.TransferDispatchSlips", "inventory.TransferSurpluses",
        "inventory.GoodsReceipts", "inventory.GoodsReceiptLines", "inventory.GoodsReceiptDiscrepancies",
        "inventory.CountSessions", "inventory.CountLines", "inventory.CountResults", "inventory.CountRounds", "inventory.CountRoundShelves",
        "inventory.CountTasks", "inventory.ShelfMisses",
        "inventory.Reservations", "inventory.CustomerOrderLines", "inventory.CustomerOrderEvents", "inventory.ProductAllocations",
        "inventory.PickLists", "inventory.PickListLines", "inventory.PickListPicks", "inventory.PutawayLists", "inventory.PutawayListLines",
        "catalog.Products", "parties.Parties", "crm.Contacts", "crm.Activities",
        "crm.Quotes", "crm.QuoteRevisions", "crm.QuoteLines", "crm.QuoteFiles", "crm.QuoteEvents", "crm.QuoteOrders", "crm.QuoteOrderLines", "org.GeneralRates",
    ];

    /// <summary>No record of stock, sales, purchases or counts: the catalog's lists, people and rights, places, the jobs themselves and the migrations.</summary>
    private static readonly string[] Others =
    [
        "catalog.AffixDefinitions", "catalog.AttributeDefinitions", "catalog.BaseCodeAliases", "catalog.BaseCodeRules", "catalog.BaseCodes",
        "catalog.BaseCodeValues", "catalog.BeltProfileEquivalences", "catalog.BeltProfiles", "catalog.BeltSpecs", "catalog.Brands",
        "catalog.Categories", "catalog.CategoryCounters", "catalog.EquivalenceClassRelations", "catalog.EquivalenceGroups",
        "catalog.EquivalenceOverrides", "catalog.EquivalenceReaches", "catalog.EquivalenceStates", "catalog.ProductAffixes",
        "catalog.ProductAltCode", "catalog.ProductBarcode", "catalog.ProductLocationLevel", "catalog.ProductUnitLink", "catalog.Units",
        "identity.AspNetRoleClaims", "identity.AspNetRoles", "identity.AspNetUserClaims", "identity.AspNetUserLogins", "identity.AspNetUserRoles",
        "identity.AspNetUsers", "identity.AspNetUserTokens", "identity.BranchAccess", "identity.DesktopSessions", "identity.Permissions",
        "identity.RegisteredDevices", "identity.RegisteredDeviceUsers", "identity.RolePermissions", "identity.UserFavorites", "identity.UserPermissions",
        "identity.WrongPasswordCounts",
        "inventory.Bins", "inventory.StockReasons", "inventory.StorageConditions", "org.Branches", "org.Companies", "org.CompanyLogos", "org.CompanyProfiles",
        "jobs.JobRuns", "jobs.JobSchedules",
        "crm.QuoteSettings",
        "crm.CustomerDiscounts", "crm.CustomerDiscountExceptions",
        "catalog.__EFMigrationsHistory", "crm.__EFMigrationsHistory", "identity.__EFMigrationsHistory", "inventory.__EFMigrationsHistory", "jobs.__EFMigrationsHistory",
        "org.__EFMigrationsHistory", "parties.__EFMigrationsHistory", "reporting.__EFMigrationsHistory",
    ];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string Key => StockOperationTestData.NewKey();

    [Fact]
    public async Task Each_job_empties_exactly_the_tables_it_declares()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var jobs = scope.ServiceProvider.GetServices<IScheduledJob>().Select(job => job.Definition).ToList();
        var tables = (await CountsAsync()).Keys;
        // A deleted row reaches the child by any action but NO ACTION: it is deleted too, or loses its reference.
        var reaches = await RowsAsync(
            """
            SELECT OBJECT_SCHEMA_NAME(referenced_object_id) + '.' + OBJECT_NAME(referenced_object_id),
                   OBJECT_SCHEMA_NAME(parent_object_id) + '.' + OBJECT_NAME(parent_object_id)
            FROM sys.foreign_keys WHERE delete_referential_action <> 0
            """);
        var triggered = (await RowsAsync(
            "SELECT OBJECT_SCHEMA_NAME(parent_id) + '.' + OBJECT_NAME(parent_id), name FROM sys.triggers WHERE parent_class = 1")).Select(t => t.From).ToHashSet();

        HashSet<string> Closure(IEnumerable<string> from)
        {
            var reached = new HashSet<string>(from, StringComparer.Ordinal);
            while (reaches.Where(r => reached.Contains(r.From)).Aggregate(false, (grew, r) => reached.Add(r.To) || grew))
            {
            }

            return reached;
        }

        // The reading of the database itself: two steps of cascade, and the triggers of the ledger.
        Assert.Contains("inventory.DistributionListItems", Closure(["inventory.DistributionLists"]));
        Assert.Contains("inventory.StockMovements", triggered);
        Assert.Empty(Protected.Except(tables));

        Assert.NotEmpty(jobs);
        Assert.All(jobs, job =>
        {
            Assert.Empty(job.EmptiedTables.Except(tables));
            Assert.Equal(job.EmptiedTables.Order(StringComparer.Ordinal), Closure(job.EmptiedTables).Order(StringComparer.Ordinal));
            Assert.Empty(job.EmptiedTables.Intersect(Protected));
            Assert.Empty(job.EmptiedTables.Intersect(triggered));
        });
    }

    /// <summary>A new table is on neither list: whoever adds it decides here whether a job may ever empty it.</summary>
    [Fact]
    public async Task Every_table_is_classified()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        string[] classified = [.. Protected, .. Others, .. scope.ServiceProvider.GetServices<IScheduledJob>().SelectMany(job => job.Definition.EmptiedTables)];
        var tables = (await CountsAsync()).Keys;

        var unknown = tables.Except(classified).Order(StringComparer.Ordinal).ToList();
        Assert.True(unknown.Count == 0,
            $"Classify {string.Join(", ", unknown)}: a record of stock, sales, purchases or counts belongs in Protected, anything else in Others.");
        Assert.Empty(classified.Except(tables));
        Assert.Empty(Others.Intersect(classified.Except(Others)));
    }

    /// <summary>
    /// Old records of every protected kind, every job with its shortest period: only the tables a job declares lose rows, and the
    /// contents of the protected ones stay as they are.
    /// </summary>
    [Fact]
    public async Task No_job_touches_any_other_table()
    {
        var (world, open, closed) = await FillAsync();
        var start = await CountsAsync();
        Assert.All(Protected, table => Assert.True(start[table] > 0, $"{table} has no record: the test proves nothing about it."));
        var records = await ContentsAsync();

        // Every record is now older than any shortest period. Nothing is asked over HTTP from here on.
        factory.Clock.Offset = TimeSpan.FromDays(20 * 366);
        var deleted = new Dictionary<string, int>();
        await using var scope = factory.Services.CreateAsyncScope();
        foreach (var job in scope.ServiceProvider.GetServices<IScheduledJob>())
        {
            var before = await CountsAsync();
            await job.RunAsync(job.Definition.Setting?.Min, factory.Clock.GetUtcNow(), (total, _) =>
            {
                deleted[job.Definition.Key] = total;
                return Task.CompletedTask;
            }, Ct);
            var after = await CountsAsync();

            Assert.Empty(before.Keys.Union(after.Keys)
                .Where(table => before.GetValueOrDefault(table, -1) != after.GetValueOrDefault(table, -1))
                .Except(job.Definition.EmptiedTables));
        }

        Assert.All(scope.ServiceProvider.GetServices<IScheduledJob>().Select(job => job.Definition.Key), key => Assert.True(
            deleted.GetValueOrDefault(key) > 0, $"{key} deleted nothing: the test proves nothing about it; give it old records in FillAsync."));
        Assert.Equal(records, await ContentsAsync());
        Assert.Equal(1, deleted[ClosedDistributionListsJob.Key]);
        Assert.Equal(start["inventory.Notifications"], deleted[OldNotificationsJob.Key]);
        Assert.Equal([open], await world.InventoryAsync(db => db.DistributionLists.Select(l => l.Id).ToListAsync(Ct)));
        Assert.NotEqual(open, closed);
        Assert.Equal((1, 1), await world.InventoryAsync(async db => (await db.DistributionListOrders.CountAsync(Ct), await db.DistributionListLines.CountAsync(Ct))));
    }

    /// <summary>Every kind of record the way the application writes it: the world of the lists, the open list and the closed one.</summary>
    private async Task<(StockWorld World, Guid Open, Guid Closed)> FillAsync()
    {
        // Orders, transfers with slips, receipts with a discrepancy, counts and pick lists, each with its notification.
        NotificationCase? last = null;
        foreach (var name in NotificationCases.Names)
        {
            last = await NotificationCases.CreateAsync(factory, name);
            await last.FinishAsync();
        }

        var admin = last!.At.Admin;
        Assert.Equal(System.Net.HttpStatusCode.NoContent, await admin.ReadAllNotificationsAsync((await admin.NotificationSummaryAsync()).Newest));

        var world = await StockWorld.CreateAsync(factory, true, "A-01", "A-02", "A-03");
        await PricesAsync(world);
        await SurplusAsync();
        await CompanyCardAsync(world);
        using var rate = await admin.PostAsJsonAsync("/api/general-rates", new EnterGeneralRateRequest(Key, "USD", 41.2m), Ct);
        rate.EnsureSuccessStatusCode();
        await ShelvesAsync(world);

        var (_, first, _) = await world.PickedOrderAsync(2, 2);
        var (_, second, _) = await world.PickedOrderAsync(3, 3);
        var closed = (await world.DistributedAsync(first)).Header.Id;
        await world.DeliveredAsync(first);
        await world.ListClosedAsync(closed);
        return (world, (await world.DistributedAsync(second)).Header.Id, closed);
    }

    /// <summary>A sale and a batch whose written prices were changed afterwards.</summary>
    private static async Task PricesAsync(StockWorld world)
    {
        var product = (await world.BearingAsync()).Id;
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var received = await world.ReceiveAsync(product, "A-01", 10);
        var sale = await world.SellAsync(product, "A-01", 4, customer.Id, price: 25);
        using var price = await world.Admin.PostAsJsonAsync($"/api/stock/movements/{sale.MovementId}/sale-price/{product}", new SetSalePriceRequest(0, 30), Ct);
        using var cost = await world.Admin.PostAsJsonAsync($"/api/stock/batches/{received.Lines[0].BatchId}/cost", new SetBatchCostRequest(12), Ct);
        price.EnsureSuccessStatusCode();
        cost.EnsureSuccessStatusCode();
    }

    /// <summary>A contact person of a customer, a visit to them, and a quote with an order made of it.</summary>
    private static async Task CompanyCardAsync(StockWorld world)
    {
        var customer = await world.Admin.CreatePartyAsync(isSupplier: false);
        var person = await world.Admin.PostAsync<ContactInfo>($"/api/crm/parties/{customer.Id}/contacts", new SaveContactRequest("Ali Veli", IdempotencyKey: Key));
        await world.Admin.PostAsync<ActivityInfo>(
            $"/api/crm/parties/{customer.Id}/activities", new SaveActivityRequest(ActivityKind.Visit, DateTimeOffset.UtcNow, "Ziyaret", person.Id, IdempotencyKey: Key));
        using var discounts = await world.Admin.PutAsJsonAsync(
            $"/api/crm/parties/{customer.Id}/discounts", new SaveCustomerDiscountsRequest(10, [new((await world.Admin.CreateBrandAsync()).Id, null, 5)]), Ct);
        discounts.EnsureSuccessStatusCode();
        var quote = await world.Admin.SentAsync(await world.Admin.CreateQuoteAsync(QuoteTestData.Form(
            customer.Id, new SaveQuoteLine((await world.BearingAsync()).Id, "Rulman", 2, world.Piece.Id, "TRY", 20, NetPrice: 5))));
        using var ordered = await world.Admin.PostAsJsonAsync(
            QuoteTestData.Address(quote, "orders"), new OrderQuoteRequest(Key, quote.RowVersion, world.Branch.Id, [new(quote.Current.Lines[0].Id, 1)]), Ct);
        ordered.EnsureSuccessStatusCode();
    }

    /// <summary>A transfer taken over with goods nobody had written down.</summary>
    private async Task SurplusAsync()
    {
        var route = await TransferRoute.CreateAsync(factory);
        var product = (await route.Source.BearingAsync()).Id;
        route = route.For(await route.OpenedAsync(new TransferProduct(product, 4)));
        await route.PickedAsync(product, 4, receive: true);
        await route.Source.Admin.DispatchedAsync(route.Document.Id);
        await route.Source.Admin.TakenOverAsync(route.Document.Id);
        using var reported = await route.Source.Admin.ReportSurplusAsync(route.Document.Id, new ReportSurplusRequest(Key, product, 2));
        reported.EnsureSuccessStatusCode();
    }

    /// <summary>A putaway, a shelf marked empty with its count task, and a finished full count with an approved difference.</summary>
    private static async Task ShelvesAsync(StockWorld world)
    {
        var product = (await world.BearingAsync()).Id;
        await world.ReceiveIntoIncomingAsync(product, 5, world.Boxed);
        var putaway = await world.Admin.OpenedAsync(PutawayTestData.Open(world));
        await world.Admin.ShelvedAsync(putaway.Header.Id, putaway.Lines[0].Id, world.Bin("A-02").Id, 5);

        var list = await world.ListedAsync((product, 3));
        await world.Admin.MarkedMissingAsync(list.Header.Id, list.Lines[0], world.Bin("A-02").Id);

        var round = await world.RoundStartedAsync();
        await world.CountedAndApprovedAsync("A-03", CountTestData.Pile(product, 1, world.Boxed));
        await world.RoundClosedAsync(round.Header.Id);
    }

    /// <summary>Every table of the database with its number of rows.</summary>
    private async Task<Dictionary<string, int>> CountsAsync()
    {
        var tables = await RowsAsync("SELECT SCHEMA_NAME(schema_id), name FROM sys.tables");
        var counts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var (schema, name) in tables)
        {
            counts[$"{schema}.{name}"] = await ReportingModuleTests.ScalarAsync(factory, $"SELECT COUNT(*) FROM [{schema}].[{name}]");
        }

        return counts;
    }

    /// <summary>The rows and a checksum over all columns of the protected tables.</summary>
    private async Task<Dictionary<string, (int Rows, int Checksum)>> ContentsAsync() =>
        (await DatabaseSnapshot.TakeAsync(factory)).Where(table => Protected.Contains(table.Key)).ToDictionary(StringComparer.Ordinal);

    private async Task<List<(string From, string To)>> RowsAsync(string sql)
    {
        await using var connection = new SqlConnection(factory.Services.GetRequiredService<IConfiguration>().GetConnectionString("Otomasyon"));
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(Ct);
        var rows = new List<(string, string)>();
        while (await reader.ReadAsync(Ct))
        {
            rows.Add((reader.GetString(0), reader.GetString(1)));
        }

        return rows;
    }
}
