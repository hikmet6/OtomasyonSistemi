using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Inventory.Contracts;

namespace Otomasyon.IntegrationTests;

/// <summary>The versions of the cards and definitions come to filled tables and go again without touching what the rows hold.</summary>
public sealed class RowVersionMigrationTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static readonly (string Context, string Migration, string[] Tables)[] Modules =
    [
        ("CatalogDbContext", "_CardRowVersions", ["catalog.Units", "catalog.Categories", "catalog.Brands", "catalog.BaseCodes"]),
        ("CatalogDbContext", "_EquivalenceRowVersions", ["catalog.EquivalenceOverrides", "catalog.BaseCodeAliases", "catalog.BaseCodeRules"]),
        ("PartiesDbContext", "_CardRowVersion", ["parties.Parties"]),
        ("OrganizationDbContext", "_BranchRowVersion", ["org.Branches"]),
        ("InventoryDbContext", "_DefinitionRowVersions", ["inventory.StorageConditions", "inventory.StockReasons", "inventory.Bins"]),
    ];

    /// <summary>Every module: a model that differs from its last migration would fail only on the server.</summary>
    [Fact]
    public async Task No_module_has_a_model_change_without_a_migration()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var contexts = Contexts();

        Assert.True(contexts.Count >= 5, string.Join(", ", contexts.Select(c => c.Name)));
        Assert.DoesNotContain(contexts, type => Of(scope, type).Database.HasPendingModelChanges());
    }

    [Fact]
    public async Task The_versions_come_to_filled_tables_and_go_again()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();
        var setup = await admin.CreateSetupAsync();
        await admin.PostAsync<BaseCodeSummary>("/api/base-codes", new SaveBaseCodeRequest("6204", setup.Category.Id));
        var (a, b) = (await admin.CreateProductAsync(setup.ProductRequest("6204")), await admin.CreateProductAsync(setup.ProductRequest("6205")));
        await admin.PostAsync<EquivalenceOverrideSummary>("/api/equivalence/overrides", new SaveEquivalenceOverrideRequest(a.Id, b.Id, EquivalenceOverrideKind.Equivalent));
        await admin.PostAsync<BaseCodeAliasSummary>("/api/equivalence/base-aliases", new SaveBaseCodeAliasRequest(setup.Category.Id, "6806", "61806", BaseCodeAliasKind.Full));
        await admin.PostAsync<BaseCodeRuleSummary>("/api/equivalence/base-rules", new SaveBaseCodeRuleRequest(setup.Category.Id, "68##", "618##"));
        await admin.CreatePartyAsync(isSupplier: true);
        var branch = await admin.CreateBranchAsync();
        await admin.PostAsync<BinInfo>($"/api/branches/{branch.Id}/bins", new CreateBinRequest("AA01"));
        await admin.PostAsync<BinInfo>($"/api/branches/{branch.Id}/bins", new CreateBinRequest("AA02"));

        await using var scope = factory.Services.CreateAsyncScope();
        foreach (var (name, migration, tables) in Modules)
        {
            var db = Of(scope, Contexts().Single(c => c.Name == name));
            var migrator = db.GetService<IMigrator>();
            var migrations = db.Database.GetMigrations().ToList();
            var own = migrations.FindIndex(m => m.EndsWith(migration, StringComparison.Ordinal));
            Dictionary<string, int> before = [];
            foreach (var table in tables)
            {
                before[table] = await CountAsync(db, table);
                Assert.True(before[table] > 0, table);
            }

            try
            {
                await migrator.MigrateAsync(migrations[own - 1], Ct);
                foreach (var table in tables)
                {
                    Assert.Equal((before[table], 0), (await CountAsync(db, table), await ColumnsAsync(db, table)));
                }
            }
            finally
            {
                await migrator.MigrateAsync(cancellationToken: Ct);
            }

            foreach (var table in tables)
            {
                Assert.Equal((before[table], 1), (await CountAsync(db, table), await ColumnsAsync(db, table)));

                // Every row has a version of its own.
                Assert.Equal(before[table], await NumberAsync(db, $"SELECT COUNT(DISTINCT RowVersion) AS Value FROM {table}"));
            }
        }
    }

    private static List<Type> Contexts() =>
    [
        .. AppDomain.CurrentDomain.GetAssemblies()
            .Where(a => a.GetName().Name is { } name && name.StartsWith("Otomasyon.Modules.", StringComparison.Ordinal) && !name.EndsWith("Tests", StringComparison.Ordinal))
            .SelectMany(a => a.GetTypes()).Where(t => !t.IsAbstract && t.IsSubclassOf(typeof(DbContext))),
    ];

    private static DbContext Of(AsyncServiceScope scope, Type context) => (DbContext)scope.ServiceProvider.GetRequiredService(context);

    private static Task<int> CountAsync(DbContext db, string table) =>
        NumberAsync(db, $"SELECT COUNT(*) AS Value FROM {table}");

    private static Task<int> ColumnsAsync(DbContext db, string table) =>
        NumberAsync(db, $"SELECT COUNT(*) AS Value FROM sys.columns WHERE object_id = OBJECT_ID('{table}') AND name = 'RowVersion'");

    private static Task<int> NumberAsync(DbContext db, string sql) => db.Database.SqlQueryRaw<int>(sql).SingleAsync(Ct);
}
