using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using Otomasyon.Modules.Catalog.Contracts;
using Otomasyon.Modules.Catalog.Persistence;

namespace Otomasyon.IntegrationTests;

/// <summary>
/// Owner ruling S4: a unit says whether stock quantities in it may be fractional (metre, kg, litre) or whole (adet,
/// çift, takım). Every unit is whole unless marked, the ones that existed before the flag included (the owner marks
/// metre, kg and litre on Birimler): a whole unit wrongly marked fractional would let 2,5 adet into the ledger for good.
/// </summary>
public sealed class UnitFractionTests(OtomasyonApiFactory factory) : IClassFixture<OtomasyonApiFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_new_unit_is_whole_unless_marked_and_the_mark_can_change()
    {
        using var admin = await factory.SignedInAsAdministratorAsync();

        var whole = await admin.CreateUnitAsync();
        var metre = await admin.PostAsync<UnitSummary>("/api/units", new SaveUnitRequest(CatalogTestData.NewName("Metre"), "m", AllowsFraction: true));
        using var update = await admin.PutAsJsonAsync($"/api/units/{whole.Id}", new SaveUnitRequest(whole.Name, whole.Symbol, AllowsFraction: true), Ct);
        var listed = await admin.GetFromJsonAsync<List<UnitSummary>>("/api/units", Ct);

        Assert.False(whole.AllowsFraction);
        Assert.True(metre.AllowsFraction);
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);
        Assert.True(listed!.Single(u => u.Id == whole.Id).AllowsFraction);
        Assert.True(listed!.Single(u => u.Id == metre.Id).AllowsFraction);
    }

    [Fact]
    public async Task Units_that_existed_before_the_flag_are_whole_and_the_column_has_no_default()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<CatalogDbContext>();
        var migrator = db.GetService<IMigrator>();
        var migrations = db.Database.GetAppliedMigrations().ToList();
        var flagMigration = migrations.Single(m => m.EndsWith("_AddUnitAllowsFraction", StringComparison.Ordinal));
        var before = migrations[migrations.IndexOf(flagMigration) - 1];
        var id = Guid.CreateVersion7();

        await migrator.MigrateAsync(before, Ct);
        try
        {
            await db.Database.ExecuteSqlAsync(
                $"INSERT INTO catalog.Units (Id, CompanyId, Name, NameSearchKey, Symbol, CreatedAt) VALUES ({id}, {Guid.NewGuid()}, {"Eski birim"}, {"ESKI BIRIM"}, {"eb"}, SYSDATETIMEOFFSET())",
                Ct);
        }
        finally
        {
            await migrator.MigrateAsync(cancellationToken: Ct);
        }

        var allows = await db.Database.SqlQuery<bool>($"SELECT AllowsFraction AS Value FROM catalog.Units WHERE Id = {id}").SingleAsync(Ct);
        var defaults = await db.Database.SqlQuery<int>(
            $"SELECT COUNT(*) AS Value FROM sys.default_constraints WHERE parent_object_id = OBJECT_ID('catalog.Units') AND COL_NAME(parent_object_id, parent_column_id) = 'AllowsFraction'")
            .SingleAsync(Ct);
        Assert.False(allows);
        Assert.Equal(0, defaults);
    }
}
